using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.Mesh.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Mesh.Presentation;

public interface IMeshOwnerEdgeBackend
{
    Task<MeshOwnerEdgeResponse> ForwardAsync(MeshOwnerEdgeRequest request, CancellationToken ct = default);
}

public sealed record MeshOwnerEdgeRequest(
    string BrainId,
    string PeerId,
    string Method,
    string RelativePath,
    string QueryString,
    string? ContentType,
    byte[] Body);

public sealed record MeshOwnerEdgeResponse(
    int StatusCode,
    string ContentType,
    byte[] Body,
    IReadOnlyDictionary<string, string>? Headers = null);

public sealed record MeshOwnerEdgeProbeDto(
    string BrainId,
    string PeerId,
    string Path,
    string Transport,
    DateTimeOffset AuthenticatedAtUtc);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(MeshOwnerEdgeProbeDto))]
internal sealed partial class MeshOwnerEdgeJsonContext : JsonSerializerContext;

public static class MeshOwnerEdgeEndpoints
{
    public const string EdgeSignatureHeaderName = "X-Mesh-Edge-Signature";
    public const string EdgeTimestampHeaderName = "X-Mesh-Edge-Timestamp";
    public const long DefaultMaxEdgeBodyBytes = 16L * 1024 * 1024;

    public static RouteGroupBuilder MapOwnerEdge(
        this IEndpointRouteBuilder endpoints,
        string prefix = MeshHttpEndpoints.DefaultPrefix,
        TimeProvider? clock = null,
        long maxBodyBytes = DefaultMaxEdgeBodyBytes)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBodyBytes);

        var time = clock ?? TimeProvider.System;
        var group = endpoints.MapGroup(prefix.TrimEnd('/')).AllowAnonymous();

        group.MapMethods(
            "/edge/{**path}",
            ["GET", "HEAD", "POST", "PUT", "PATCH", "DELETE"],
            async (string? path, HttpContext http, CapabilityGrantVerifier verifier, CancellationToken ct) =>
            {
                var normalizedPath = NormalizeEdgePath(path);
                if (normalizedPath is null)
                {
                    return Results.BadRequest("Invalid owner edge path.");
                }

                if (http.Request.ContentLength is { } contentLen && contentLen > maxBodyBytes)
                {
                    return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                }

                if (!TryAuthorizeOwnerEdge(http, verifier, normalizedPath, time, out var grant, out var denial))
                {
                    return denial!;
                }

                byte[] bodyBytes = [];
                if (!HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method))
                {
                    using var buffer = new MemoryStream();
                    var scratch = new byte[32 * 1024];
                    long total = 0;
                    int read;
                    while ((read = await http.Request.Body.ReadAsync(scratch, ct).ConfigureAwait(false)) > 0)
                    {
                        total += read;
                        if (total > maxBodyBytes)
                        {
                            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                        }

                        buffer.Write(scratch, 0, read);
                    }

                    bodyBytes = buffer.ToArray();
                }

                var backend = http.RequestServices.GetService<IMeshOwnerEdgeBackend>();
                if (backend is null)
                {
                    var probe = new MeshOwnerEdgeProbeDto(
                        BrainId: grant!.IssuerBrainId,
                        PeerId: grant.SubjectPeerId,
                        Path: normalizedPath,
                        Transport: "sovereign-mtls-7443",
                        AuthenticatedAtUtc: time.GetUtcNow());
                    return Results.Json(probe, MeshOwnerEdgeJsonContext.Default.MeshOwnerEdgeProbeDto);
                }

                var edgeResponse = await backend.ForwardAsync(
                    new MeshOwnerEdgeRequest(
                        BrainId: grant!.IssuerBrainId,
                        PeerId: grant.SubjectPeerId,
                        Method: http.Request.Method,
                        RelativePath: normalizedPath,
                        QueryString: http.Request.QueryString.Value ?? string.Empty,
                        ContentType: http.Request.ContentType,
                        Body: bodyBytes),
                    ct).ConfigureAwait(false);

                if (edgeResponse.Headers is not null)
                {
                    foreach (var (k, v) in edgeResponse.Headers)
                    {
                        http.Response.Headers[k] = v;
                    }
                }

                http.Response.StatusCode = edgeResponse.StatusCode;
                http.Response.ContentType = edgeResponse.ContentType;
                if (edgeResponse.Body.Length > 0)
                {
                    await http.Response.Body.WriteAsync(edgeResponse.Body, ct).ConfigureAwait(false);
                }

                return Results.Empty;
            });

        return group;
    }

    public static string SignEdgeRequest(
        ECDsa peerSigningKey,
        string method,
        string normalizedPath,
        long unixTimestampSeconds)
    {
        ArgumentNullException.ThrowIfNull(peerSigningKey);
        var canonical = Encoding.UTF8.GetBytes($"ic-owner-edge-v1|{method.ToUpperInvariant()}|{normalizedPath}|{unixTimestampSeconds}");
        var sig = peerSigningKey.SignData(canonical, HashAlgorithmName.SHA256);
        return Convert.ToBase64String(sig);
    }

    private static string? NormalizeEdgePath(string? rawPath)
    {
        var trimmed = (rawPath ?? string.Empty).Trim().TrimStart('/');
        if (trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.Contains('\\', StringComparison.Ordinal)
            || trimmed.Contains('\0', StringComparison.Ordinal))
        {
            return null;
        }

        return "/" + trimmed;
    }

    private static bool TryAuthorizeOwnerEdge(
        HttpContext http,
        CapabilityGrantVerifier verifier,
        string normalizedPath,
        TimeProvider clock,
        out PeerCapabilityGrant? grant,
        out IResult? denial)
    {
        var now = clock.GetUtcNow();
        var peerSpki = PinnedPeerCertificateTools.ExtractVerifiedP256Spki(http.Connection.ClientCertificate, now);
        if (peerSpki.Length == 0)
        {
            grant = null;
            denial = Results.StatusCode(StatusCodes.Status401Unauthorized);
            return false;
        }

        grant = MeshHttpEndpoints.DecodeGrantHeader(http.Request.Headers[MeshHttpEndpoints.GrantHeaderName].FirstOrDefault());
        var decision = verifier.Verify(grant, peerSpki, MeshScopes.OwnerEdgeTunnel, projectedStorageBytes: 0);
        if (!decision.Allowed)
        {
            denial = decision.Failure switch
            {
                CapabilityGrantFailure.RateLimited => Results.StatusCode(StatusCodes.Status429TooManyRequests),
                CapabilityGrantFailure.MalformedGrant => Results.StatusCode(StatusCodes.Status401Unauthorized),
                _ => Results.StatusCode(StatusCodes.Status403Forbidden),
            };
            return false;
        }

        var sigHeader = http.Request.Headers[EdgeSignatureHeaderName].FirstOrDefault();
        var tsHeader = http.Request.Headers[EdgeTimestampHeaderName].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(sigHeader) || !string.IsNullOrWhiteSpace(tsHeader))
        {
            if (!long.TryParse(tsHeader, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var unixSec)
                || Math.Abs(now.ToUnixTimeSeconds() - unixSec) > 300)
            {
                denial = Results.StatusCode(StatusCodes.Status401Unauthorized);
                return false;
            }

            try
            {
                var sigBytes = Convert.FromBase64String(sigHeader ?? string.Empty);
                var canonical = Encoding.UTF8.GetBytes($"ic-owner-edge-v1|{http.Request.Method.ToUpperInvariant()}|{normalizedPath}|{unixSec}");
                using var ecdsa = ECDsa.Create();
                ecdsa.ImportSubjectPublicKeyInfo(peerSpki, out _);
                if (!ecdsa.VerifyData(canonical, sigBytes, HashAlgorithmName.SHA256))
                {
                    denial = Results.StatusCode(StatusCodes.Status403Forbidden);
                    return false;
                }
            }
            catch (Exception ex) when (ex is FormatException or CryptographicException)
            {
                denial = Results.StatusCode(StatusCodes.Status401Unauthorized);
                return false;
            }
        }

        denial = null;
        return true;
    }
}
