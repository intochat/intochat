using System.Net;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.OS.Host.Strategies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.SystemLifecycle.Presentation;

public static class SystemUpdateCacheEndpoints
{
    public const string RoutePrefix = "/mesh/v1/os-image/velopack";

    public static void Map(IEndpointRouteBuilder endpoints, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var time = clock ?? TimeProvider.System;
        var group = endpoints.MapGroup(RoutePrefix).AllowAnonymous();
        _ = group.MapGet("/{rid}/{asset}", (
            string rid,
            string asset,
            HttpContext http,
            SovereignHome home,
            CapabilityGrantVerifier? verifier = null) => ServeCachedAsset(rid, asset, http, home, verifier, time));
    }

    private static IResult ServeCachedAsset(
        string rid, string asset, HttpContext http, SovereignHome home, CapabilityGrantVerifier? verifier, TimeProvider time)
    {
        if (!IsLoopbackOrAuthorizedMeshPeer(http, verifier, time, out var denial)) { return denial!; }
        if (!IsSafePathSegment(rid) || !IsAllowedCachedAssetName(asset))
        {
            return Results.BadRequest("Invalid RID or Velopack cache asset name.");
        }

        var ridDir = Path.GetFullPath(Path.Combine(home.RootPath, "cache", "updates", "velopack", rid));
        var fullAssetPath = Path.GetFullPath(Path.Combine(ridDir, asset));
        if (!fullAssetPath.StartsWith(ridDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(fullAssetPath))
        {
            return Results.NotFound();
        }

        var contentType = asset.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? "application/json" : "application/octet-stream";
        return Results.File(fullAssetPath, contentType, enableRangeProcessing: true);
    }

    public static bool IsSafePathSegment(string? segment)
        => !string.IsNullOrWhiteSpace(segment)
            && segment.Length <= 64
            && segment.All(static ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_');

    public static bool IsAllowedCachedAssetName(string? asset)
    {
        if (string.IsNullOrWhiteSpace(asset) || asset.Length > 160
            || asset.Contains("..", StringComparison.Ordinal) || asset.IndexOfAny(['/', '\\', ':']) >= 0)
        {
            return false;
        }

        return asset.All(static ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.')
            && (asset.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                || asset.EndsWith(".nupkg", StringComparison.OrdinalIgnoreCase)
                || asset.EndsWith(".zst", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsLoopbackOrAuthorizedMeshPeer(
        HttpContext http,
        CapabilityGrantVerifier? verifier,
        TimeProvider clock,
        out IResult? denial)
    {
        var peerCert = http.Connection.ClientCertificate;
        if (peerCert is not null && verifier is not null)
        {
            return VerifyMeshPeerGrant(http, peerCert, verifier, clock, out denial);
        }

        var remoteIp = http.Connection.RemoteIpAddress;
        if (remoteIp is null || IPAddress.IsLoopback(remoteIp))
        {
            denial = null;
            return true;
        }

        denial = Results.StatusCode(StatusCodes.Status401Unauthorized);
        return false;
    }

    private static bool VerifyMeshPeerGrant(
        HttpContext http,
        System.Security.Cryptography.X509Certificates.X509Certificate2 peerCert,
        CapabilityGrantVerifier verifier,
        TimeProvider clock,
        out IResult? denial)
    {
        var peerSpki = PinnedPeerCertificateTools.ExtractVerifiedP256Spki(peerCert, clock.GetUtcNow());
        if (peerSpki.Length == 0)
        {
            denial = Results.StatusCode(StatusCodes.Status401Unauthorized);
            return false;
        }

        var grant = MeshHttpEndpoints.DecodeGrantHeader(http.Request.Headers[MeshHttpEndpoints.GrantHeaderName].FirstOrDefault());
        var decision = verifier.Verify(grant, peerSpki, MeshScopes.ShardRead, projectedStorageBytes: 0);
        denial = decision.Allowed ? null : Results.StatusCode(StatusCodes.Status403Forbidden);
        return decision.Allowed;
    }
}
