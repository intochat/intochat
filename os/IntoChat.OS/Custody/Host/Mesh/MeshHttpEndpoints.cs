using System.Security.Cryptography;
using IntoChat.Capabilities.Mesh;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Storage.Mesh;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Host.Mesh;

public static class MeshHttpEndpoints
{
    public const string DefaultPrefix = "/mesh/v1";
    public const string GrantHeaderName = MeshEndpointFilters.GrantHeaderName;
    public const long DefaultMaxShardBytes = 64L * 1024 * 1024;

    public static IApplicationBuilder UseMeshPortIsolation(
        this IApplicationBuilder app,
        int meshPort,
        string meshPrefix = DefaultPrefix,
        bool requireDedicatedMeshPort = true)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentException.ThrowIfNullOrWhiteSpace(meshPrefix);
        var normalizedPrefix = meshPrefix.TrimEnd('/');
        return app.Use(async (context, next) =>
        {
            var isMeshPort = context.Connection.LocalPort == meshPort;
            var isMeshPath = context.Request.Path.StartsWithSegments(normalizedPrefix, StringComparison.Ordinal);
            if ((isMeshPort && !isMeshPath) || (!isMeshPort && isMeshPath && requireDedicatedMeshPort))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            await next(context).ConfigureAwait(false);
        });
    }

    public static RouteGroupBuilder MapBrainMesh(
        this IEndpointRouteBuilder endpoints,
        string prefix = DefaultPrefix,
        TimeProvider? clock = null,
        long maxShardBytes = DefaultMaxShardBytes)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxShardBytes);

        var time = clock ?? TimeProvider.System;
        var cleanPrefix = prefix.TrimEnd('/');
        var group = endpoints.MapGroup(cleanPrefix).AllowAnonymous();

        group.MapMethods("/shards/{cid}", ["HEAD"], (string cid, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, CancellationToken ct) => HeadShardAsync(cid, http, store, verifier, time, ct));
        group.MapGet("/shards/{cid}", (string cid, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, CancellationToken ct) => GetShardAsync(cid, http, store, verifier, time, ct));
        group.MapPut("/shards/{cid}", (string cid, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, CancellationToken ct) => PutShardAsync(cid, cleanPrefix, maxShardBytes, http, store, verifier, time, ct));
        group.MapPut("/manifests/{brainId}", (string brainId, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, CancellationToken ct) => PutManifestAsync(brainId, http, store, verifier, time, ct));
        group.MapGet("/manifests/{brainId}", (string brainId, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, CancellationToken ct) => GetManifestAsync(brainId, http, store, verifier, time, ct));
        group.MapPost("/envelopes", (HttpContext http, CapabilityGrantVerifier verifier, CancellationToken ct) => PostEnvelopeAsync(http, verifier, time, ct));
        return group;
    }

    public static string EncodeGrantHeader(PeerCapabilityGrant grant) => MeshEndpointFilters.EncodeGrantHeader(grant);
    public static PeerCapabilityGrant? DecodeGrantHeader(string? encoded) => MeshEndpointFilters.DecodeGrantHeader(encoded);

    private static async Task<IResult> HeadShardAsync(string cid, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, TimeProvider time, CancellationToken ct)
    {
        if (!ShardCid.TryParse(cid, out var shardCid)) { return Results.BadRequest("Invalid ShardCid."); }
        var (grant, denial) = await MeshEndpointFilters.TryAuthorizeAsync(http, verifier, MeshScopes.ShardRead, 0, time, ct).ConfigureAwait(false);
        if (denial is not null) { return denial; }
        return await store.HasShardAsync(grant!.IssuerBrainId, shardCid, ct).ConfigureAwait(false) ? Results.Ok() : Results.NotFound();
    }

    private static async Task<IResult> GetShardAsync(string cid, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, TimeProvider time, CancellationToken ct)
    {
        if (!ShardCid.TryParse(cid, out var shardCid)) { return Results.BadRequest("Invalid ShardCid."); }
        var (grant, denial) = await MeshEndpointFilters.TryAuthorizeAsync(http, verifier, MeshScopes.ShardRead, 0, time, ct).ConfigureAwait(false);
        if (denial is not null) { return denial; }
        var bytes = await store.GetShardAsync(grant!.IssuerBrainId, shardCid, ct).ConfigureAwait(false);
        return bytes is null ? Results.NotFound() : Results.Bytes(bytes, "application/octet-stream");
    }

    private static async Task<IResult> PutShardAsync(string cid, string prefix, long maxShardBytes, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, TimeProvider time, CancellationToken ct)
    {
        if (!ShardCid.TryParse(cid, out var shardCid)) { return Results.BadRequest("Invalid ShardCid."); }
        if (http.Request.ContentLength is { } contentLen && contentLen > maxShardBytes) { return Results.StatusCode(StatusCodes.Status413PayloadTooLarge); }
        var (grant, denial) = await MeshEndpointFilters.TryAuthorizeAsync(http, verifier, MeshScopes.ShardReadWrite, 0, time, ct).ConfigureAwait(false);
        if (denial is not null) { return denial; }
        var (ciphertext, tooLarge) = await ReadShardBodyAsync(http.Request.Body, Math.Min(maxShardBytes, grant!.MaxStorageBytes), ct).ConfigureAwait(false);
        if (tooLarge) { return Results.StatusCode(StatusCodes.Status413PayloadTooLarge); }
        if (ShardCid.Compute(ciphertext) != shardCid) { return Results.BadRequest("Shard payload SHA-256 does not match URL ShardCid."); }
        var currentUsed = await store.GetUsedBytesAsync(grant.IssuerBrainId, ct).ConfigureAwait(false);
        if (!await store.HasShardAsync(grant.IssuerBrainId, shardCid, ct).ConfigureAwait(false) && currentUsed + ciphertext.Length > grant.MaxStorageBytes)
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }
        try
        {
            await store.PutShardAsync(grant.IssuerBrainId, shardCid, ciphertext, grant.MaxStorageBytes, ct).ConfigureAwait(false);
            return Results.Created($"{prefix}/shards/{shardCid.Value}", null);
        }
        catch (MeshQuotaExceededException) { return Results.StatusCode(StatusCodes.Status413PayloadTooLarge); }
    }

    private static async Task<(byte[] Bytes, bool TooLarge)> ReadShardBodyAsync(Stream body, long limit, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var scratch = new byte[64 * 1024];
        long totalRead = 0;
        int read;
        while ((read = await body.ReadAsync(scratch, ct).ConfigureAwait(false)) > 0)
        {
            totalRead += read;
            if (totalRead > limit) { return ([], true); }
            buffer.Write(scratch, 0, read);
        }
        return (buffer.ToArray(), false);
    }

    private static async Task<IResult> PutManifestAsync(string brainId, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, TimeProvider time, CancellationToken ct)
    {
        if (!BrainId.IsValid(brainId)) { return Results.BadRequest("Invalid BrainId."); }
        var (grant, denial) = await MeshEndpointFilters.TryAuthorizeAsync(http, verifier, MeshScopes.ShardReadWrite, 0, time, ct).ConfigureAwait(false);
        if (denial is not null) { return denial; }
        if (!string.Equals(grant!.IssuerBrainId, brainId, StringComparison.Ordinal)) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
        var (manifest, err) = await MeshEndpointFilters.ReadJsonAsync(http.Request, MeshJsonContext.Default.EncryptedBrainManifest, "Malformed EncryptedBrainManifest JSON.", ct).ConfigureAwait(false);
        if (err is not null) { return err; }
        if (!string.Equals(manifest!.BrainId, brainId, StringComparison.Ordinal) || !ZeroKnowledgeShardSealer.VerifyManifest(manifest, grant.IssuerPublicKeySpki))
        {
            return Results.BadRequest("Manifest failed signature or owner key verification.");
        }
        try
        {
            await store.PutManifestAsync(grant.IssuerBrainId, manifest, ct).ConfigureAwait(false);
            return Results.Ok(manifest);
        }
        catch (MeshManifestSequenceConflictException) { return Results.Conflict("Manifest sequence must be strictly monotonic."); }
        catch (CryptographicException) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
    }

    private static async Task<IResult> GetManifestAsync(string brainId, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, TimeProvider time, CancellationToken ct)
    {
        if (!BrainId.IsValid(brainId)) { return Results.BadRequest("Invalid BrainId."); }
        var (grant, denial) = await MeshEndpointFilters.TryAuthorizeAsync(http, verifier, MeshScopes.ShardRead, 0, time, ct).ConfigureAwait(false);
        if (denial is not null) { return denial; }
        if (!string.Equals(grant!.IssuerBrainId, brainId, StringComparison.Ordinal)) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
        var manifest = await store.GetManifestAsync(grant.IssuerBrainId, brainId, ct).ConfigureAwait(false);
        return manifest is null ? Results.NotFound() : Results.Json(manifest, MeshJsonContext.Default.EncryptedBrainManifest);
    }

    private static async Task<IResult> PostEnvelopeAsync(HttpContext http, CapabilityGrantVerifier verifier, TimeProvider time, CancellationToken ct)
    {
        var (_, denial) = await MeshEndpointFilters.TryAuthorizeAsync(http, verifier, MeshScopes.EnvelopeRelay, 0, time, ct).ConfigureAwait(false);
        if (denial is not null) { return denial; }
        if (http.RequestServices.GetService<IBrainEnvelopeReceiver>() is not { } receiver) { return Results.StatusCode(StatusCodes.Status501NotImplemented); }
        var (envelope, err) = await MeshEndpointFilters.ReadJsonAsync(http.Request, BrainRelayJsonContext.Default.BrainEnvelope, "Malformed BrainEnvelope.", ct).ConfigureAwait(false);
        if (err is not null) { return err; }
        var response = await receiver.DeliverAsync(envelope!, ct).ConfigureAwait(false);
        return Results.Json(response, BrainRelayJsonContext.Default.BrainEnvelope);
    }
}
