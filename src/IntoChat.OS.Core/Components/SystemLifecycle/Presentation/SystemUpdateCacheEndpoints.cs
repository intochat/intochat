using System.Net;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.OS.Host.Strategies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.SystemLifecycle.Presentation;

/// <summary>
/// Read-only LAN/Mesh peer cache endpoints exposing verified Velopack delta feeds and OS release artifacts
/// stored under <c>{home}/cache/updates/velopack/{rid}/</c> over <c>/mesh/v1/os-image/velopack/{rid}/{asset}</c>.
/// </summary>
public static class SystemUpdateCacheEndpoints
{
    public const string RoutePrefix = "/mesh/v1/os-image/velopack";

    public static void Map(IEndpointRouteBuilder endpoints, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var time = clock ?? TimeProvider.System;
        var group = endpoints.MapGroup(RoutePrefix).AllowAnonymous();

        group.MapGet("/{rid}/{asset}", (
            string rid,
            string asset,
            HttpContext http,
            SovereignHome home,
            CapabilityGrantVerifier? verifier = null) =>
        {
            if (!IsLoopbackOrAuthorizedMeshPeer(http, verifier, time, out var denial))
            {
                return denial!;
            }

            if (!IsSafePathSegment(rid) || !IsAllowedCachedAssetName(asset))
            {
                return Results.BadRequest("Invalid RID or Velopack cache asset name.");
            }

            var cacheRoot = Path.GetFullPath(Path.Combine(home.RootPath, "cache", "updates", "velopack"));
            var ridDir = Path.GetFullPath(Path.Combine(cacheRoot, rid));
            var fullAssetPath = Path.GetFullPath(Path.Combine(ridDir, asset));

            if (!fullAssetPath.StartsWith(ridDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || !File.Exists(fullAssetPath))
            {
                return Results.NotFound();
            }

            var contentType = asset.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                ? "application/json"
                : "application/octet-stream";

            return Results.File(fullAssetPath, contentType, enableRangeProcessing: true);
        });
    }

    public static bool IsSafePathSegment(string? segment)
    {
        if (string.IsNullOrWhiteSpace(segment) || segment.Length > 64)
        {
            return false;
        }

        foreach (var ch in segment)
        {
            var valid = char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_';
            if (!valid)
            {
                return false;
            }
        }

        return true;
    }

    public static bool IsAllowedCachedAssetName(string? asset)
    {
        if (string.IsNullOrWhiteSpace(asset) || asset.Length > 160)
        {
            return false;
        }

        if (asset.Contains("..", StringComparison.Ordinal)
            || asset.IndexOfAny(['/', '\\', ':']) >= 0)
        {
            return false;
        }

        foreach (var ch in asset)
        {
            var valid = char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.';
            if (!valid)
            {
                return false;
            }
        }

        return asset.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            || asset.EndsWith(".nupkg", StringComparison.OrdinalIgnoreCase)
            || asset.EndsWith(".zst", StringComparison.OrdinalIgnoreCase);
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
            var peerSpki = PinnedPeerCertificateTools.ExtractVerifiedP256Spki(peerCert, clock.GetUtcNow());
            if (peerSpki.Length == 0)
            {
                denial = Results.StatusCode(StatusCodes.Status401Unauthorized);
                return false;
            }

            var grant = MeshHttpEndpoints.DecodeGrantHeader(http.Request.Headers[MeshHttpEndpoints.GrantHeaderName].FirstOrDefault());
            var decision = verifier.Verify(grant, peerSpki, MeshScopes.ShardRead, projectedStorageBytes: 0);
            if (!decision.Allowed)
            {
                denial = Results.StatusCode(StatusCodes.Status403Forbidden);
                return false;
            }

            denial = null;
            return true;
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
}
