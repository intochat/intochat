using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Runtime.Http.Mesh;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.Mesh.Presentation;

public sealed record MeshOwnerEdgeProbeDto(
    string BrainId,
    string PeerId,
    string Path,
    string Transport,
    DateTimeOffset AuthenticatedAtUtc);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(MeshOwnerEdgeProbeDto))]
internal sealed partial class MeshOwnerEdgeJsonContext : JsonSerializerContext;

public interface IMeshOwnerEdgeDispatcher
{
    Task<bool> TryDispatchAsync(HttpContext http, PeerCapabilityGrant grant, string normalizedPath, CancellationToken ct);
}

public static class MeshOwnerEdgeEndpoints
{
    public const string EdgeSignatureHeaderName = "X-Mesh-Edge-Signature";
    public const string EdgeTimestampHeaderName = "X-Mesh-Edge-Timestamp";
    public const string EdgeDispatchedItemKey = "IntoChat.Mesh.OwnerEdge.DispatchedGrant";
    public const long DefaultMaxEdgeBodyBytes = 16L * 1024 * 1024;

    public static bool TryAuthorizeRequest(
        HttpContext http,
        CapabilityGrantVerifier verifier,
        string normalizedPath,
        TimeProvider clock,
        out PeerCapabilityGrant? grant,
        out IResult? denial)
        => TryAuthorizeOwnerEdge(http, verifier, normalizedPath, clock, out grant, out denial);

    public static string? NormalizePath(string? rawPath) => NormalizeEdgePath(rawPath);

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
        _ = group.MapMethods(
            "/edge/{**path}",
            ["GET", "HEAD", "POST", "PUT", "PATCH", "DELETE"],
            (string? path, HttpContext http, CapabilityGrantVerifier verifier, CancellationToken ct)
                => HandleOwnerEdgeRequestAsync(path, http, verifier, time, maxBodyBytes, ct));
        return group;
    }

    private static async Task HandleOwnerEdgeRequestAsync(
        string? path, HttpContext http, CapabilityGrantVerifier verifier, TimeProvider time, long maxBodyBytes, CancellationToken ct)
    {
        var normalizedPath = NormalizeEdgePath(path);
        if (normalizedPath is null) { await Results.BadRequest("Invalid owner edge path.").ExecuteAsync(http).ConfigureAwait(false); return; }
        if (http.Request.ContentLength is { } len && len > maxBodyBytes) { http.Response.StatusCode = StatusCodes.Status413PayloadTooLarge; return; }
        if (!TryAuthorizeOwnerEdge(http, verifier, normalizedPath, time, out var grant, out var denial)) { await denial!.ExecuteAsync(http).ConfigureAwait(false); return; }

        var isExplicitProbe = string.Equals(normalizedPath, "/brains/status", StringComparison.OrdinalIgnoreCase)
            || http.Request.Query.ContainsKey("mesh_probe");
        if (!isExplicitProbe
            && http.RequestServices.GetService(typeof(IMeshOwnerEdgeDispatcher)) is IMeshOwnerEdgeDispatcher dispatcher
            && await dispatcher.TryDispatchAsync(http, grant!, normalizedPath, ct).ConfigureAwait(false))
        {
            return;
        }

        if (!await TryDrainBoundedBodyAsync(http, maxBodyBytes, ct).ConfigureAwait(false)) { http.Response.StatusCode = StatusCodes.Status413PayloadTooLarge; return; }

        var probe = new MeshOwnerEdgeProbeDto(grant!.IssuerBrainId, grant.SubjectPeerId, normalizedPath, "sovereign-mtls-7443", time.GetUtcNow());
        await Results.Json(probe, MeshOwnerEdgeJsonContext.Default.MeshOwnerEdgeProbeDto).ExecuteAsync(http).ConfigureAwait(false);
    }

    private static async Task<bool> TryDrainBoundedBodyAsync(HttpContext http, long maxBodyBytes, CancellationToken ct)
    {
        if (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method)) { return true; }
        var scratch = new byte[32 * 1024];
        long total = 0;
        int read;
        while ((read = await http.Request.Body.ReadAsync(scratch, ct).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > maxBodyBytes) { return false; }
        }

        return true;
    }

    public static string SignEdgeRequest(ECDsa peerSigningKey, string method, string normalizedPath, long unixTimestampSeconds)
    {
        ArgumentNullException.ThrowIfNull(peerSigningKey);
        var canonical = Encoding.UTF8.GetBytes($"ic-owner-edge-v1|{method.ToUpperInvariant()}|{normalizedPath}|{unixTimestampSeconds}");
        return Convert.ToBase64String(peerSigningKey.SignData(canonical, HashAlgorithmName.SHA256));
    }

    private static string? NormalizeEdgePath(string? rawPath)
    {
        var trimmed = (rawPath ?? string.Empty).Trim().TrimStart('/');
        return trimmed.Contains("..", StringComparison.Ordinal) || trimmed.Contains('\\', StringComparison.Ordinal) || trimmed.Contains('\0', StringComparison.Ordinal)
            ? null
            : "/" + trimmed;
    }

    private static bool TryAuthorizeOwnerEdge(
        HttpContext http, CapabilityGrantVerifier verifier, string normalizedPath, TimeProvider clock,
        out PeerCapabilityGrant? grant, out IResult? denial)
    {
        var now = clock.GetUtcNow();
        var peerSpki = PinnedPeerCertificateTools.ExtractVerifiedP256Spki(http.Connection.ClientCertificate, now);
        if (peerSpki.Length == 0) { grant = null; denial = Results.StatusCode(StatusCodes.Status401Unauthorized); return false; }

        grant = MeshHttpEndpoints.DecodeGrantHeader(http.Request.Headers[MeshHttpEndpoints.GrantHeaderName].FirstOrDefault());
        var decision = verifier.Verify(grant, peerSpki, MeshScopes.OwnerEdgeTunnel, projectedStorageBytes: 0);
        if (!decision.Allowed)
        {
            denial = MapDenialStatus(decision.Failure);
            return false;
        }

        return VerifyOptionalEdgeSignature(http, peerSpki, normalizedPath, now, out denial);
    }

    private static IResult MapDenialStatus(CapabilityGrantFailure failure) => failure switch
    {
        CapabilityGrantFailure.RateLimited => Results.StatusCode(StatusCodes.Status429TooManyRequests),
        CapabilityGrantFailure.MalformedGrant => Results.StatusCode(StatusCodes.Status401Unauthorized),
        _ => Results.StatusCode(StatusCodes.Status403Forbidden),
    };

    private static bool VerifyOptionalEdgeSignature(
        HttpContext http, byte[] peerSpki, string normalizedPath, DateTimeOffset now, out IResult? denial)
    {
        denial = null;
        var sigHeader = http.Request.Headers[EdgeSignatureHeaderName].FirstOrDefault();
        var tsHeader = http.Request.Headers[EdgeTimestampHeaderName].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(sigHeader) && string.IsNullOrWhiteSpace(tsHeader)) { return true; }

        if (!long.TryParse(tsHeader, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unixSec) || Math.Abs(now.ToUnixTimeSeconds() - unixSec) > 300)
        {
            denial = Results.StatusCode(StatusCodes.Status401Unauthorized);
            return false;
        }

        return VerifyEdgeSignatureBytes(peerSpki, http.Request.Method, normalizedPath, unixSec, sigHeader, out denial);
    }

    private static bool VerifyEdgeSignatureBytes(
        byte[] peerSpki, string method, string normalizedPath, long unixSec, string? sigHeader, out IResult? denial)
    {
        try
        {
            var sigBytes = Convert.FromBase64String(sigHeader ?? string.Empty);
            var canonical = Encoding.UTF8.GetBytes($"ic-owner-edge-v1|{method.ToUpperInvariant()}|{normalizedPath}|{unixSec}");
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(peerSpki, out _);
            var ok = ecdsa.VerifyData(canonical, sigBytes, HashAlgorithmName.SHA256);
            denial = ok ? null : Results.StatusCode(StatusCodes.Status403Forbidden);
            return ok;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            denial = Results.StatusCode(StatusCodes.Status401Unauthorized);
            return false;
        }
    }
}
