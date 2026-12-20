using System.Text.Json;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Invocation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalBrain.Runtime.Http.Mesh;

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
        group.MapPost("/compute/execute", (HttpContext http, CapabilityGrantVerifier verifier, CancellationToken ct) => PostComputeExecuteAsync(http, verifier, time, ct));
        group.MapPost("/compute/stream", (HttpContext http, CapabilityGrantVerifier verifier, CancellationToken ct) => PostComputeStreamAsync(http, verifier, time, ct));
        group.MapPost("/attestation/quote", (HttpContext http, CapabilityGrantVerifier verifier, CancellationToken ct) => PostAttestationQuoteAsync(http, verifier, time, ct));
        return group;
    }

    public static string EncodeGrantHeader(PeerCapabilityGrant grant) => MeshEndpointFilters.EncodeGrantHeader(grant);
    public static PeerCapabilityGrant? DecodeGrantHeader(string? encoded) => MeshEndpointFilters.DecodeGrantHeader(encoded);

    private static async Task<IResult> HeadShardAsync(string cid, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, TimeProvider time, CancellationToken ct)
    {
        if (!ShardCid.TryParse(cid, out var shardCid)) { return Results.BadRequest("Invalid ShardCid."); }
        if (!MeshEndpointFilters.TryAuthorize(http, verifier, MeshScopes.ShardRead, 0, time, out var grant, out var denial)) { return denial!; }
        return await store.HasShardAsync(grant!.IssuerBrainId, shardCid, ct).ConfigureAwait(false) ? Results.Ok() : Results.NotFound();
    }

    private static async Task<IResult> GetShardAsync(string cid, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, TimeProvider time, CancellationToken ct)
    {
        if (!ShardCid.TryParse(cid, out var shardCid)) { return Results.BadRequest("Invalid ShardCid."); }
        if (!MeshEndpointFilters.TryAuthorize(http, verifier, MeshScopes.ShardRead, 0, time, out var grant, out var denial)) { return denial!; }
        var bytes = await store.GetShardAsync(grant!.IssuerBrainId, shardCid, ct).ConfigureAwait(false);
        return bytes is null ? Results.NotFound() : Results.Bytes(bytes, "application/octet-stream");
    }

    private static async Task<IResult> PutShardAsync(string cid, string prefix, long maxShardBytes, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, TimeProvider time, CancellationToken ct)
    {
        if (!ShardCid.TryParse(cid, out var shardCid)) { return Results.BadRequest("Invalid ShardCid."); }
        if (http.Request.ContentLength is { } contentLen && contentLen > maxShardBytes) { return Results.StatusCode(StatusCodes.Status413PayloadTooLarge); }
        if (!MeshEndpointFilters.TryAuthorize(http, verifier, MeshScopes.ShardReadWrite, 0, time, out var grant, out var denial)) { return denial!; }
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
        if (!MeshEndpointFilters.TryAuthorize(http, verifier, MeshScopes.ShardReadWrite, 0, time, out var grant, out var denial)) { return denial!; }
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
    }

    private static async Task<IResult> GetManifestAsync(string brainId, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, TimeProvider time, CancellationToken ct)
    {
        if (!BrainId.IsValid(brainId)) { return Results.BadRequest("Invalid BrainId."); }
        if (!MeshEndpointFilters.TryAuthorize(http, verifier, MeshScopes.ShardRead, 0, time, out var grant, out var denial)) { return denial!; }
        if (!string.Equals(grant!.IssuerBrainId, brainId, StringComparison.Ordinal)) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
        var manifest = await store.GetManifestAsync(grant.IssuerBrainId, brainId, ct).ConfigureAwait(false);
        return manifest is null ? Results.NotFound() : Results.Json(manifest, MeshJsonContext.Default.EncryptedBrainManifest);
    }

    private static async Task<IResult> PostEnvelopeAsync(HttpContext http, CapabilityGrantVerifier verifier, TimeProvider time, CancellationToken ct)
    {
        if (!MeshEndpointFilters.TryAuthorize(http, verifier, MeshScopes.EnvelopeRelay, 0, time, out _, out var denial)) { return denial!; }
        if (http.RequestServices.GetService<IBrainEnvelopeReceiver>() is not { } receiver) { return Results.StatusCode(StatusCodes.Status501NotImplemented); }
        var (envelope, err) = await MeshEndpointFilters.ReadJsonAsync(http.Request, RuntimeJsonContext.Default.BrainEnvelope, "Malformed BrainEnvelope.", ct).ConfigureAwait(false);
        if (err is not null) { return err; }
        var response = await receiver.DeliverAsync(envelope!, ct).ConfigureAwait(false);
        return Results.Json(response, RuntimeJsonContext.Default.BrainEnvelope);
    }

    private static async Task<IResult> PostComputeExecuteAsync(HttpContext http, CapabilityGrantVerifier verifier, TimeProvider time, CancellationToken ct)
    {
        var (request, err) = await MeshEndpointFilters.ReadJsonAsync(http.Request, MeshJsonContext.Default.MeshComputeRequest, "Malformed MeshComputeRequest JSON.", ct).ConfigureAwait(false);
        if (err is not null) { return err; }
        if (request!.Scope != MeshScopes.ComputeEmbed && request.Scope != MeshScopes.ComputeLlm) { return Results.BadRequest("Invalid MeshComputeRequest or unsupported compute scope."); }
        if (!MeshEndpointFilters.TryAuthorize(http, verifier, request.Scope, 0, time, out _, out var denial)) { return denial!; }
        if (http.RequestServices.GetService<IMeshComputeExecutor>() is not { } executor) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
        try { return Results.Json(await executor.ExecuteAsync(request, ct).ConfigureAwait(false), MeshJsonContext.Default.MeshComputeResponse); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { http.Response.Headers.RetryAfter = "2"; return Results.StatusCode(StatusCodes.Status503ServiceUnavailable); }
    }

    private static async Task PostComputeStreamAsync(HttpContext http, CapabilityGrantVerifier verifier, TimeProvider time, CancellationToken ct)
    {
        var (request, err) = await MeshEndpointFilters.ReadJsonAsync(http.Request, MeshJsonContext.Default.MeshComputeRequest, "Malformed MeshComputeRequest JSON.", ct).ConfigureAwait(false);
        if (err is not null || request!.Scope != MeshScopes.ComputeLlm) { http.Response.StatusCode = StatusCodes.Status400BadRequest; return; }
        if (!MeshEndpointFilters.TryAuthorize(http, verifier, request.Scope, 0, time, out _, out var denial)) { await denial!.ExecuteAsync(http).ConfigureAwait(false); return; }
        var streaming = http.RequestServices.GetService<IStreamingMeshComputeExecutor>();
        var unary = http.RequestServices.GetService<IMeshComputeExecutor>();
        if (streaming is null && unary is null) { http.Response.StatusCode = StatusCodes.Status403Forbidden; return; }
        http.Response.StatusCode = StatusCodes.Status200OK;
        http.Response.ContentType = "application/x-ndjson";
        http.Response.Headers.CacheControl = "no-store";
        await WriteComputeStreamAsync(http.Response.Body, request, streaming, unary, ct).ConfigureAwait(false);
    }

    private static async Task WriteComputeStreamAsync(Stream body, MeshComputeRequest request, IStreamingMeshComputeExecutor? streaming, IMeshComputeExecutor? unary, CancellationToken ct)
    {
        if (streaming is not null)
        {
            await foreach (var delta in streaming.StreamAsync(request, ct).ConfigureAwait(false)) { await WriteNdjsonLineAsync(body, delta, ct).ConfigureAwait(false); }
            return;
        }
        try
        {
            var result = await unary!.ExecuteAsync(request, ct).ConfigureAwait(false);
            var delta = new MeshComputeStreamDelta(request.RequestId, result.OutputText, Done: true, PromptTokens: result.PromptTokens, CompletionTokens: result.CompletionTokens ?? result.TokensUsed);
            await WriteNdjsonLineAsync(body, delta, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            await WriteNdjsonLineAsync(body, new MeshComputeStreamDelta(request.RequestId, null, Done: true, PreemptedByOwner: true), ct).ConfigureAwait(false);
        }
    }

    private static async Task WriteNdjsonLineAsync(Stream body, MeshComputeStreamDelta delta, CancellationToken ct)
    {
        await body.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(delta, MeshJsonContext.Default.MeshComputeStreamDelta), ct).ConfigureAwait(false);
        await body.WriteAsync("\n"u8.ToArray(), ct).ConfigureAwait(false);
        await body.FlushAsync(ct).ConfigureAwait(false);
    }

    private static async Task<IResult> PostAttestationQuoteAsync(HttpContext http, CapabilityGrantVerifier verifier, TimeProvider time, CancellationToken ct)
    {
        if (!MeshEndpointFilters.TryAuthorize(http, verifier, MeshScopes.ComputeLlm, 0, time, out _, out var denial)
            && !MeshEndpointFilters.TryAuthorize(http, verifier, MeshScopes.ShardReadWrite, 0, time, out _, out denial)) { return denial!; }
        if (http.RequestServices.GetService<IMeshQuoteCollector>() is not { } collector) { return Results.StatusCode(StatusCodes.Status501NotImplemented); }
        var (challenge, err) = await MeshEndpointFilters.ReadJsonAsync(http.Request, MeshJsonContext.Default.ConfidentialAttestationChallenge, "Malformed ConfidentialAttestationChallenge JSON.", ct).ConfigureAwait(false);
        if (err is not null) { return err; }
        if (challenge!.Nonce32 is not { Length: 32 }) { return Results.BadRequest("Attestation challenge requires a 32-byte Nonce32."); }
        return Results.Json(await collector.CollectQuoteAsync(challenge, ct).ConfigureAwait(false), MeshJsonContext.Default.ConfidentialEnclaveQuoteBundle);
    }
}
