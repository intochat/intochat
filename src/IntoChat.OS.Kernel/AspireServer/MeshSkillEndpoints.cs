using System.Text.Json;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.OS.Modules.Apps;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.OS.Kernel.AspireServer;

/// <summary>
/// Maps zero-trust mTLS + capability-grant-verified <c>/mesh/v1/skills/{sha256}</c> endpoints on <c>:7443</c>
/// for content-addressed <c>.intochatskill</c> bundle exchange (&lt;= 20 MiB).
/// </summary>
internal static class MeshSkillEndpoints
{
    public static void Map(
        IEndpointRouteBuilder endpoints,
        TimeProvider? clock,
        long maxShardBytes)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var time = clock ?? TimeProvider.System;
        var maxSkillBytes = Math.Clamp(maxShardBytes, 1L, SkillBundle.MaxBundleBytes);
        var prefix = MeshHttpEndpoints.DefaultPrefix.TrimEnd('/');
        var group = endpoints.MapGroup(prefix).AllowAnonymous();

        group.MapMethods("/skills/{sha256}", ["HEAD"], async (string sha256, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, CancellationToken ct) =>
        {
            if (!ShardCid.TryParse(sha256, out var skillCid))
            {
                return Results.BadRequest("Invalid skill SHA-256.");
            }

            if (!TryAuthorize(http, verifier, MeshScopes.ShardRead, projectedBytes: 0, time, out var grant, out var denial))
            {
                return denial!;
            }

            var exists = await store.HasShardAsync(grant!.IssuerBrainId, skillCid, ct).ConfigureAwait(false);
            return exists ? Results.Ok() : Results.NotFound();
        });

        group.MapGet("/skills/{sha256}", async (string sha256, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, CancellationToken ct) =>
        {
            if (!ShardCid.TryParse(sha256, out var skillCid))
            {
                return Results.BadRequest("Invalid skill SHA-256.");
            }

            if (!TryAuthorize(http, verifier, MeshScopes.ShardRead, projectedBytes: 0, time, out var grant, out var denial))
            {
                return denial!;
            }

            var bytes = await store.GetShardAsync(grant!.IssuerBrainId, skillCid, ct).ConfigureAwait(false);
            return bytes is null ? Results.NotFound() : Results.Bytes(bytes, "application/json");
        });

        group.MapPut("/skills/{sha256}", async (string sha256, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, CancellationToken ct) =>
        {
            if (!ShardCid.TryParse(sha256, out var skillCid))
            {
                return Results.BadRequest("Invalid skill SHA-256.");
            }

            if (http.Request.ContentLength is { } contentLen && contentLen > maxSkillBytes)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }

            if (!TryAuthorize(http, verifier, MeshScopes.ShardReadWrite, projectedBytes: 0, time, out var grant, out var denial))
            {
                return denial!;
            }

            using var buffer = new MemoryStream();
            var scratch = new byte[64 * 1024];
            long totalRead = 0;
            int read;
            while ((read = await http.Request.Body.ReadAsync(scratch, ct).ConfigureAwait(false)) > 0)
            {
                totalRead += read;
                if (totalRead > maxSkillBytes || totalRead > grant!.MaxStorageBytes)
                {
                    return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                }

                buffer.Write(scratch, 0, read);
            }

            var payload = buffer.ToArray();
            if (ShardCid.Compute(payload) != skillCid)
            {
                return Results.BadRequest("Skill bundle SHA-256 does not match URL digest.");
            }

            SkillBundle? bundle;
            try
            {
                bundle = JsonSerializer.Deserialize(payload, MarketplaceContractsJson.Default.SkillBundle);
            }
            catch (JsonException)
            {
                return Results.BadRequest("Malformed SkillBundle JSON.");
            }

            if (bundle is null || bundle.Manifest is null)
            {
                return Results.BadRequest("SkillBundle or Manifest is missing.");
            }

            var expectedDigest = SkillBundle.ComputeDigest(
                bundle.Manifest,
                bundle.CompiledHeads,
                bundle.WeightBlobs,
                bundle.Expertise,
                bundle.Scripts,
                bundle.FeatureFiles,
                bundle.OwnerRules);
            if (string.IsNullOrWhiteSpace(bundle.Sha256)
                || !string.Equals(bundle.Sha256, expectedDigest, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(bundle.Manifest.Sha256, expectedDigest, StringComparison.OrdinalIgnoreCase))
            {
                return Results.BadRequest("SkillBundle content digest verification failed.");
            }

            if (!SkillBundleSigning.VerifyBundleSignature(bundle, out var sigError))
            {
                return Results.BadRequest(sigError ?? "SkillBundle Ed25519 signature verification failed.");
            }

            var scan = BundlePrivacyAndSafetyScanner.Scan(
                bundle,
                compiledPeBlobs: null,
                requireSigned: true,
                requireFeatureFiles: false);
            if (!scan.Passed)
            {
                return Results.BadRequest($"SkillBundle failed safety scan: {string.Join("; ", scan.Findings)}");
            }

            var currentUsed = await store.GetUsedBytesAsync(grant!.IssuerBrainId, ct).ConfigureAwait(false);
            if (!await store.HasShardAsync(grant.IssuerBrainId, skillCid, ct).ConfigureAwait(false)
                && currentUsed + payload.Length > grant.MaxStorageBytes)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }

            try
            {
                await store.PutShardAsync(grant.IssuerBrainId, skillCid, payload, grant.MaxStorageBytes, ct).ConfigureAwait(false);
                return Results.Created($"{prefix}/skills/{skillCid.Value}", null);
            }
            catch (MeshQuotaExceededException)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }
        });
    }

    private static bool TryAuthorize(
        HttpContext http,
        CapabilityGrantVerifier verifier,
        string requiredScope,
        long projectedBytes,
        TimeProvider clock,
        out PeerCapabilityGrant? grant,
        out IResult? denial)
    {
        var peerCert = http.Connection.ClientCertificate;
        var peerSpki = PinnedPeerCertificateTools.ExtractVerifiedP256Spki(peerCert, clock.GetUtcNow());
        if (peerSpki.Length == 0)
        {
            grant = null;
            denial = Results.StatusCode(StatusCodes.Status401Unauthorized);
            return false;
        }

        var headerValue = http.Request.Headers[MeshHttpEndpoints.GrantHeaderName].FirstOrDefault();
        grant = MeshHttpEndpoints.DecodeGrantHeader(headerValue);
        var decision = verifier.Verify(grant, peerSpki, requiredScope, projectedBytes);
        if (decision.Allowed)
        {
            denial = null;
            return true;
        }

        denial = decision.Failure switch
        {
            CapabilityGrantFailure.RateLimited => Results.StatusCode(StatusCodes.Status429TooManyRequests),
            CapabilityGrantFailure.StorageQuotaExceeded => Results.StatusCode(StatusCodes.Status413PayloadTooLarge),
            CapabilityGrantFailure.MalformedGrant => Results.StatusCode(StatusCodes.Status401Unauthorized),
            _ => Results.StatusCode(StatusCodes.Status403Forbidden),
        };
        return false;
    }
}
