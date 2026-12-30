using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Storage.Mesh;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

internal static class MeshSkillEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints, TimeProvider? clock, long maxShardBytes)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var time = clock ?? TimeProvider.System;
        var maxSkillBytes = Math.Clamp(maxShardBytes, 1L, SoftwareSkillPackage.MaxBundleBytes);
        var prefix = MeshGrantHeaders.DefaultPrefix.TrimEnd('/');
        var group = endpoints.MapGroup(prefix).AllowAnonymous();
        _ = group.MapMethods("/skills/{sha256}", ["HEAD"], (string sha256, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, CancellationToken ct)
            => HandleHeadAsync(sha256, http, store, verifier, time, ct));
        _ = group.MapGet("/skills/{sha256}", (string sha256, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, CancellationToken ct)
            => HandleGetAsync(sha256, http, store, verifier, time, ct));
        _ = group.MapPut("/skills/{sha256}", (string sha256, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, CancellationToken ct)
            => HandlePutAsync(sha256, prefix, maxSkillBytes, http, store, verifier, time, ct));
    }

    private static async Task<IResult> HandleHeadAsync(
        string sha256, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, TimeProvider time, CancellationToken ct)
    {
        if (!ShardCid.TryParse(sha256, out var skillCid)) { return Results.BadRequest("Invalid skill SHA-256."); }
        if (!TryAuthorize(http, verifier, MeshScopes.ShardRead, 0, time, out var grant, out var denial)) { return denial!; }
        return await store.HasShardAsync(grant!.IssuerBrainId, skillCid, ct).ConfigureAwait(false) ? Results.Ok() : Results.NotFound();
    }

    private static async Task<IResult> HandleGetAsync(
        string sha256, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, TimeProvider time, CancellationToken ct)
    {
        if (!ShardCid.TryParse(sha256, out var skillCid)) { return Results.BadRequest("Invalid skill SHA-256."); }
        if (!TryAuthorize(http, verifier, MeshScopes.ShardRead, 0, time, out var grant, out var denial)) { return denial!; }
        var bytes = await store.GetShardAsync(grant!.IssuerBrainId, skillCid, ct).ConfigureAwait(false);
        return bytes is null ? Results.NotFound() : Results.Bytes(bytes, "application/json");
    }

    private static async Task<IResult> HandlePutAsync(
        string sha256, string prefix, long maxSkillBytes, HttpContext http, IMeshShardStore store,
        CapabilityGrantVerifier verifier, TimeProvider time, CancellationToken ct)
    {
        if (!ShardCid.TryParse(sha256, out var skillCid)) { return Results.BadRequest("Invalid skill SHA-256."); }
        if (http.Request.ContentLength > maxSkillBytes) { return Results.StatusCode(StatusCodes.Status413PayloadTooLarge); }
        if (!TryAuthorize(http, verifier, MeshScopes.ShardReadWrite, 0, time, out var grant, out var denial)) { return denial!; }
        var readLimit = Math.Min(maxSkillBytes, grant!.MaxStorageBytes);
        var payload = await SkillBundleHttpValidator.ReadBoundedBodyAsync(http.Request.Body, readLimit, ct).ConfigureAwait(false);
        if (payload is null) { return Results.StatusCode(StatusCodes.Status413PayloadTooLarge); }
        if (ShardCid.Compute(payload) != skillCid) { return Results.BadRequest("Skill bundle SHA-256 does not match URL digest."); }
        var trustStore = http.RequestServices.GetService<ISkillSignerTrustStore>() ?? InMemorySkillSignerTrustStore.Empty;
        if (SkillBundleHttpValidator.DeserializeAndVerify(payload, trustStore).Error is { } error) { return error; }
        return await StoreValidatedSkillAsync(prefix, grant, skillCid, payload, store, ct).ConfigureAwait(false);
    }

    private static async Task<IResult> StoreValidatedSkillAsync(
        string prefix, PeerCapabilityGrant grant, ShardCid skillCid, byte[] payload, IMeshShardStore store, CancellationToken ct)
    {
        var currentUsed = await store.GetUsedBytesAsync(grant.IssuerBrainId, ct).ConfigureAwait(false);
        if (!await store.HasShardAsync(grant.IssuerBrainId, skillCid, ct).ConfigureAwait(false) && currentUsed + payload.Length > grant.MaxStorageBytes)
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        try
        {
            await store.PutShardAsync(grant.IssuerBrainId, skillCid, payload, grant.MaxStorageBytes, ct).ConfigureAwait(false);
            return Results.Created($"{prefix}/skills/{skillCid.Value}", null);
        }
        catch (MeshQuotaExceededException) { return Results.StatusCode(StatusCodes.Status413PayloadTooLarge); }
    }

    private static bool TryAuthorize(
        HttpContext http, CapabilityGrantVerifier verifier, string requiredScope, long projectedBytes,
        TimeProvider clock, out PeerCapabilityGrant? grant, out IResult? denial)
    {
        var peerSpki = PinnedPeerCertificateTools.ExtractVerifiedP256Spki(http.Connection.ClientCertificate, clock.GetUtcNow());
        if (peerSpki.Length == 0) { grant = null; denial = Results.StatusCode(StatusCodes.Status401Unauthorized); return false; }
        grant = MeshGrantHeaders.DecodeGrantHeader(http.Request.Headers[MeshGrantHeaders.GrantHeaderName].FirstOrDefault());
        var decision = verifier.Verify(grant, peerSpki, requiredScope, projectedBytes);
        if (decision.Allowed) { denial = null; return true; }
        denial = MapFailureResult(decision.Failure);
        return false;
    }

    private static IResult MapFailureResult(CapabilityGrantFailure failure) => failure switch
    {
        CapabilityGrantFailure.RateLimited => Results.StatusCode(StatusCodes.Status429TooManyRequests),
        CapabilityGrantFailure.StorageQuotaExceeded => Results.StatusCode(StatusCodes.Status413PayloadTooLarge),
        CapabilityGrantFailure.MalformedGrant => Results.StatusCode(StatusCodes.Status401Unauthorized),
        _ => Results.StatusCode(StatusCodes.Status403Forbidden),
    };
}
