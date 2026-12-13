using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Invocation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalBrain.Runtime.Http.Mesh;

/// <summary>
/// Kestrel dual-port listener isolation (Gate 2): binds the Owner UI strictly on <see cref="IPAddress.Loopback"/>
/// while binding the dedicated Mesh mTLS listener on <c>:7443</c> with mandatory pinned NIST P-256 client certificates.
/// </summary>
public static class MeshKestrelExtensions
{
    public const int DefaultMeshPort = 7443;

    public static KestrelServerOptions ConfigureMeshMtlsEndpoint(
        this KestrelServerOptions kestrel,
        int meshPort,
        Func<X509Certificate2> serverCertificateSelector,
        PinnedPeerCertificateValidator clientCertificateValidator,
        IPAddress? meshBindAddress = null,
        bool tls13Only = true)
    {
        ArgumentNullException.ThrowIfNull(kestrel);
        ArgumentNullException.ThrowIfNull(serverCertificateSelector);
        ArgumentNullException.ThrowIfNull(clientCertificateValidator);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(meshPort, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(meshPort, 65535);

        kestrel.Listen(meshBindAddress ?? IPAddress.Loopback, meshPort, listenOptions =>
        {
            listenOptions.Protocols = HttpProtocols.Http1AndHttp2;
            listenOptions.UseHttps(new HttpsConnectionAdapterOptions
            {
                ServerCertificateSelector = (_, _) => serverCertificateSelector(),
                SslProtocols = tls13Only ? SslProtocols.Tls13 : (SslProtocols.Tls13 | SslProtocols.Tls12),
                ClientCertificateMode = ClientCertificateMode.RequireCertificate,
                CheckCertificateRevocation = false,
                ClientCertificateValidation = (certificate, _, _) => clientCertificateValidator.Validate(certificate),
            });
        });

        return kestrel;
    }

    public static KestrelServerOptions ConfigureIsolatedMeshEndpoints(
        this KestrelServerOptions kestrel,
        int ownerLoopbackPort,
        int meshPort,
        X509Certificate2 meshServerCertificate,
        PinnedPeerCertificateValidator clientCertificateValidator,
        IPAddress? meshBindAddress = null,
        bool tls13Only = true)
    {
        ArgumentNullException.ThrowIfNull(kestrel);
        ArgumentNullException.ThrowIfNull(meshServerCertificate);
        ArgumentNullException.ThrowIfNull(clientCertificateValidator);
        if (!meshServerCertificate.HasPrivateKey)
        {
            throw new ArgumentException("Mesh server certificate must carry a private key.", nameof(meshServerCertificate));
        }

        if (ownerLoopbackPort > 0 && ownerLoopbackPort == meshPort)
        {
            throw new ArgumentException("Owner loopback port and Mesh mTLS port must be distinct.", nameof(meshPort));
        }

        if (ownerLoopbackPort >= 0)
        {
            kestrel.Listen(IPAddress.Loopback, ownerLoopbackPort);
        }

        return kestrel.ConfigureMeshMtlsEndpoint(
            meshPort,
            () => meshServerCertificate,
            clientCertificateValidator,
            meshBindAddress,
            tls13Only);
    }
}

/// <summary>
/// Zero-trust HTTP surface for Mesh shard storage, signed manifest sync, sealed envelope relay, and opt-in compute.
/// Every request requires both a verified mTLS client certificate and a matching P-256 <see cref="PeerCapabilityGrant"/>.
/// </summary>
public static class MeshHttpEndpoints
{
    public const string DefaultPrefix = "/mesh/v1";
    public const string GrantHeaderName = "X-Mesh-Grant";
    public const long DefaultMaxShardBytes = 64L * 1024 * 1024;

    /// <summary>
    /// Enforces port-level surface isolation: requests arriving on <paramref name="meshPort"/> can ONLY reach
    /// <paramref name="meshPrefix"/> (all Owner UI / API routes return 404 before authentication or routing),
    /// and when <paramref name="requireDedicatedMeshPort"/> is true, <paramref name="meshPrefix"/> is unreachable from the Owner port.
    /// </summary>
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

            if (isMeshPort && !isMeshPath)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            if (!isMeshPort && isMeshPath && requireDedicatedMeshPort)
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
        var group = endpoints.MapGroup(prefix.TrimEnd('/')).AllowAnonymous();

        group.MapMethods("/shards/{cid}", ["HEAD"], async (string cid, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, CancellationToken ct) =>
        {
            if (!ShardCid.TryParse(cid, out var shardCid))
            {
                return Results.BadRequest("Invalid ShardCid.");
            }

            if (!TryAuthorize(http, verifier, MeshScopes.ShardRead, projectedBytes: 0, time, out var grant, out var denial))
            {
                return denial!;
            }

            var exists = await store.HasShardAsync(grant!.IssuerBrainId, shardCid, ct).ConfigureAwait(false);
            return exists ? Results.Ok() : Results.NotFound();
        });

        group.MapGet("/shards/{cid}", async (string cid, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, CancellationToken ct) =>
        {
            if (!ShardCid.TryParse(cid, out var shardCid))
            {
                return Results.BadRequest("Invalid ShardCid.");
            }

            if (!TryAuthorize(http, verifier, MeshScopes.ShardRead, projectedBytes: 0, time, out var grant, out var denial))
            {
                return denial!;
            }

            var bytes = await store.GetShardAsync(grant!.IssuerBrainId, shardCid, ct).ConfigureAwait(false);
            return bytes is null ? Results.NotFound() : Results.Bytes(bytes, "application/octet-stream");
        });

        group.MapPut("/shards/{cid}", async (string cid, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, CancellationToken ct) =>
        {
            if (!ShardCid.TryParse(cid, out var shardCid))
            {
                return Results.BadRequest("Invalid ShardCid.");
            }

            if (http.Request.ContentLength is { } contentLen && contentLen > maxShardBytes)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }

            // Verify capability signature, mTLS binding, expiry, rate window, and scope BEFORE buffering body bytes.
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
                if (totalRead > maxShardBytes || totalRead > grant!.MaxStorageBytes)
                {
                    return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                }

                buffer.Write(scratch, 0, read);
            }

            var ciphertext = buffer.ToArray();
            if (ShardCid.Compute(ciphertext) != shardCid)
            {
                return Results.BadRequest("Shard payload SHA-256 does not match URL ShardCid.");
            }

            var currentUsed = await store.GetUsedBytesAsync(grant!.IssuerBrainId, ct).ConfigureAwait(false);
            if (!await store.HasShardAsync(grant.IssuerBrainId, shardCid, ct).ConfigureAwait(false)
                && currentUsed + ciphertext.Length > grant.MaxStorageBytes)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }

            try
            {
                await store.PutShardAsync(grant.IssuerBrainId, shardCid, ciphertext, grant.MaxStorageBytes, ct).ConfigureAwait(false);
                return Results.Created($"{prefix.TrimEnd('/')}/shards/{shardCid.Value}", null);
            }
            catch (MeshQuotaExceededException)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }
        });

        group.MapPut("/manifests/{brainId}", async (string brainId, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, CancellationToken ct) =>
        {
            if (!BrainId.IsValid(brainId))
            {
                return Results.BadRequest("Invalid BrainId.");
            }

            if (!TryAuthorize(http, verifier, MeshScopes.ShardReadWrite, projectedBytes: 0, time, out var grant, out var denial))
            {
                return denial!;
            }

            if (!string.Equals(grant!.IssuerBrainId, brainId, StringComparison.Ordinal))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            EncryptedBrainManifest? manifest;
            try
            {
                manifest = await JsonSerializer.DeserializeAsync(
                    http.Request.Body,
                    MeshJsonContext.Default.EncryptedBrainManifest,
                    ct).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return Results.BadRequest("Malformed EncryptedBrainManifest JSON.");
            }
            if (manifest is null
                || !string.Equals(manifest.BrainId, brainId, StringComparison.Ordinal)
                || !ZeroKnowledgeShardSealer.VerifyManifest(manifest, grant.IssuerPublicKeySpki))
            {
                return Results.BadRequest("Manifest failed signature or owner key verification.");
            }

            try
            {
                await store.PutManifestAsync(grant.IssuerBrainId, manifest, ct).ConfigureAwait(false);
                return Results.Ok(manifest);
            }
            catch (MeshManifestSequenceConflictException)
            {
                return Results.Conflict("Manifest sequence must be strictly monotonic.");
            }
        });

        group.MapGet("/manifests/{brainId}", async (string brainId, HttpContext http, IMeshShardStore store, CapabilityGrantVerifier verifier, CancellationToken ct) =>
        {
            if (!BrainId.IsValid(brainId))
            {
                return Results.BadRequest("Invalid BrainId.");
            }

            if (!TryAuthorize(http, verifier, MeshScopes.ShardRead, projectedBytes: 0, time, out var grant, out var denial))
            {
                return denial!;
            }

            if (!string.Equals(grant!.IssuerBrainId, brainId, StringComparison.Ordinal))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var manifest = await store.GetManifestAsync(grant.IssuerBrainId, brainId, ct).ConfigureAwait(false);
            return manifest is null
                ? Results.NotFound()
                : Results.Json(manifest, MeshJsonContext.Default.EncryptedBrainManifest);
        });

        group.MapPost("/envelopes", async (HttpContext http, CapabilityGrantVerifier verifier, CancellationToken ct) =>
        {
            if (!TryAuthorize(http, verifier, MeshScopes.EnvelopeRelay, projectedBytes: 0, time, out _, out var denial))
            {
                return denial!;
            }

            var receiver = http.RequestServices.GetService<BrainEnvelopeReceiver>();
            if (receiver is null)
            {
                return Results.StatusCode(StatusCodes.Status501NotImplemented);
            }

            BrainEnvelope? envelope;
            try
            {
                envelope = await JsonSerializer.DeserializeAsync(
                    http.Request.Body,
                    RuntimeJsonContext.Default.BrainEnvelope,
                    ct).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return Results.BadRequest("Malformed BrainEnvelope.");
            }
            if (envelope is null)
            {
                return Results.BadRequest("Malformed BrainEnvelope.");
            }

            var response = await receiver.DeliverAsync(envelope, ct).ConfigureAwait(false);
            return Results.Json(response, RuntimeJsonContext.Default.BrainEnvelope);
        });

        group.MapPost("/compute/execute", async (HttpContext http, CapabilityGrantVerifier verifier, CancellationToken ct) =>
        {
            MeshComputeRequest? request;
            try
            {
                request = await JsonSerializer.DeserializeAsync(
                    http.Request.Body,
                    MeshJsonContext.Default.MeshComputeRequest,
                    ct).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return Results.BadRequest("Malformed MeshComputeRequest JSON.");
            }
            if (request is null
                || (request.Scope != MeshScopes.ComputeEmbed && request.Scope != MeshScopes.ComputeLlm))
            {
                return Results.BadRequest("Invalid MeshComputeRequest or unsupported compute scope.");
            }

            if (!TryAuthorize(http, verifier, request.Scope, projectedBytes: 0, time, out _, out var denial))
            {
                return denial!;
            }

            var executor = http.RequestServices.GetService<IMeshComputeExecutor>();
            if (executor is null)
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            try
            {
                var result = await executor.ExecuteAsync(request, ct).ConfigureAwait(false);
                return Results.Json(result, MeshJsonContext.Default.MeshComputeResponse);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                http.Response.Headers.RetryAfter = "2";
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
        });

        group.MapPost("/compute/stream", async (HttpContext http, CapabilityGrantVerifier verifier, CancellationToken ct) =>
        {
            MeshComputeRequest? request;
            try
            {
                request = await JsonSerializer.DeserializeAsync(
                    http.Request.Body,
                    MeshJsonContext.Default.MeshComputeRequest,
                    ct).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                http.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            if (request is null || request.Scope != MeshScopes.ComputeLlm)
            {
                http.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            if (!TryAuthorize(http, verifier, request.Scope, projectedBytes: 0, time, out _, out var denial))
            {
                await denial!.ExecuteAsync(http).ConfigureAwait(false);
                return;
            }

            var streamingExecutor = http.RequestServices.GetService<IStreamingMeshComputeExecutor>();
            var unaryExecutor = http.RequestServices.GetService<IMeshComputeExecutor>();
            if (streamingExecutor is null && unaryExecutor is null)
            {
                http.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            http.Response.StatusCode = StatusCodes.Status200OK;
            http.Response.ContentType = "application/x-ndjson";
            http.Response.Headers.CacheControl = "no-store";

            var newline = "\n"u8.ToArray();
            if (streamingExecutor is not null)
            {
                await foreach (var delta in streamingExecutor.StreamAsync(request, ct).ConfigureAwait(false))
                {
                    var line = JsonSerializer.SerializeToUtf8Bytes(delta, MeshJsonContext.Default.MeshComputeStreamDelta);
                    await http.Response.Body.WriteAsync(line, ct).ConfigureAwait(false);
                    await http.Response.Body.WriteAsync(newline, ct).ConfigureAwait(false);
                    await http.Response.Body.FlushAsync(ct).ConfigureAwait(false);
                }

                return;
            }

            try
            {
                var unary = await unaryExecutor!.ExecuteAsync(request, ct).ConfigureAwait(false);
                var delta = new MeshComputeStreamDelta(request.RequestId, unary.OutputText, Done: true, PromptTokens: unary.PromptTokens, CompletionTokens: unary.CompletionTokens ?? unary.TokensUsed);
                var line = JsonSerializer.SerializeToUtf8Bytes(delta, MeshJsonContext.Default.MeshComputeStreamDelta);
                await http.Response.Body.WriteAsync(line, ct).ConfigureAwait(false);
                await http.Response.Body.WriteAsync(newline, ct).ConfigureAwait(false);
                await http.Response.Body.FlushAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                var preempted = new MeshComputeStreamDelta(request.RequestId, null, Done: true, PreemptedByOwner: true);
                var line = JsonSerializer.SerializeToUtf8Bytes(preempted, MeshJsonContext.Default.MeshComputeStreamDelta);
                await http.Response.Body.WriteAsync(line, ct).ConfigureAwait(false);
                await http.Response.Body.WriteAsync(newline, ct).ConfigureAwait(false);
                await http.Response.Body.FlushAsync(ct).ConfigureAwait(false);
            }
        });

        group.MapPost("/attestation/quote", async (HttpContext http, CapabilityGrantVerifier verifier, CancellationToken ct) =>
        {
            if (!TryAuthorize(http, verifier, MeshScopes.ComputeLlm, projectedBytes: 0, time, out _, out var denial)
                && !TryAuthorize(http, verifier, MeshScopes.ShardReadWrite, projectedBytes: 0, time, out _, out denial))
            {
                return denial!;
            }

            var provider = http.RequestServices.GetService<IMeshAttestationProvider>();
            if (provider is null)
            {
                return Results.StatusCode(StatusCodes.Status501NotImplemented);
            }

            ConfidentialAttestationChallenge? challenge;
            try
            {
                challenge = await JsonSerializer.DeserializeAsync(
                    http.Request.Body,
                    MeshJsonContext.Default.ConfidentialAttestationChallenge,
                    ct).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return Results.BadRequest("Malformed ConfidentialAttestationChallenge JSON.");
            }

            if (challenge?.Nonce32 is not { Length: 32 })
            {
                return Results.BadRequest("Attestation challenge requires a 32-byte Nonce32.");
            }

            var quote = await provider.CollectQuoteAsync(challenge, ct).ConfigureAwait(false);
            return Results.Json(quote, MeshJsonContext.Default.ConfidentialEnclaveQuoteBundle);
        });

        return group;
    }

    public static string EncodeGrantHeader(PeerCapabilityGrant grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        var json = JsonSerializer.SerializeToUtf8Bytes(grant, MeshJsonContext.Default.PeerCapabilityGrant);
        return Convert.ToBase64String(json).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static PeerCapabilityGrant? DecodeGrantHeader(string? encoded)
    {
        if (string.IsNullOrWhiteSpace(encoded))
        {
            return null;
        }

        try
        {
            var padded = encoded.Trim().Replace('-', '+').Replace('_', '/');
            var mod = padded.Length % 4;
            if (mod == 2) { padded += "=="; }
            else if (mod == 3) { padded += "="; }
            else if (mod == 1) { return null; }

            var json = Convert.FromBase64String(padded);
            return JsonSerializer.Deserialize(json, MeshJsonContext.Default.PeerCapabilityGrant);
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return null;
        }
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

        var headerValue = http.Request.Headers[GrantHeaderName].FirstOrDefault();
        grant = DecodeGrantHeader(headerValue);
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

/// <summary>
/// Typed outbound Mesh client built exclusively over <see cref="IEgress"/> (zero raw <c>HttpClient</c> allocations).
/// </summary>
public sealed class MeshPeerClient
{
    public const string DefaultEgressName = "digitalbrain.mesh.peer";

    private readonly IEgress _egress;
    private readonly string _egressClientName;

    public MeshPeerClient(IEgress egress, string egressClientName = DefaultEgressName)
    {
        ArgumentNullException.ThrowIfNull(egress);
        ArgumentException.ThrowIfNullOrWhiteSpace(egressClientName);
        _egress = egress;
        _egressClientName = egressClientName;
    }

    public async Task<bool> HasShardAsync(Uri peerBaseUri, PeerCapabilityGrant grant, ShardCid cid, CancellationToken ct = default)
    {
        using var client = _egress.Client(_egressClientName);
        using var request = CreateRequest(HttpMethod.Head, BuildUri(peerBaseUri, $"/mesh/v1/shards/{cid.Value}"), grant);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }

        response.EnsureSuccessStatusCode();
        return true;
    }

    public async Task PutShardAsync(Uri peerBaseUri, PeerCapabilityGrant grant, ShardCid cid, ReadOnlyMemory<byte> ciphertext, CancellationToken ct = default)
    {
        using var client = _egress.Client(_egressClientName);
        using var request = CreateRequest(HttpMethod.Put, BuildUri(peerBaseUri, $"/mesh/v1/shards/{cid.Value}"), grant);
        request.Content = new ReadOnlyMemoryContent(ciphertext);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    public async Task<byte[]?> GetShardAsync(Uri peerBaseUri, PeerCapabilityGrant grant, ShardCid cid, CancellationToken ct = default)
    {
        using var client = _egress.Client(_egressClientName);
        using var request = CreateRequest(HttpMethod.Get, BuildUri(peerBaseUri, $"/mesh/v1/shards/{cid.Value}"), grant);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
    }

    public async Task PutManifestAsync(Uri peerBaseUri, PeerCapabilityGrant grant, EncryptedBrainManifest manifest, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        using var client = _egress.Client(_egressClientName);
        using var request = CreateRequest(HttpMethod.Put, BuildUri(peerBaseUri, $"/mesh/v1/manifests/{Uri.EscapeDataString(manifest.BrainId)}"), grant);
        var json = JsonSerializer.SerializeToUtf8Bytes(manifest, MeshJsonContext.Default.EncryptedBrainManifest);
        request.Content = new ByteArrayContent(json);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    public async Task<EncryptedBrainManifest?> GetManifestAsync(Uri peerBaseUri, PeerCapabilityGrant grant, string brainId, CancellationToken ct = default)
    {
        using var client = _egress.Client(_egressClientName);
        using var request = CreateRequest(HttpMethod.Get, BuildUri(peerBaseUri, $"/mesh/v1/manifests/{Uri.EscapeDataString(brainId)}"), grant);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize(bytes, MeshJsonContext.Default.EncryptedBrainManifest);
    }

    public async Task<BrainEnvelope> DeliverEnvelopeAsync(Uri peerBaseUri, PeerCapabilityGrant grant, BrainEnvelope envelope, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        using var client = _egress.Client(_egressClientName);
        using var request = CreateRequest(HttpMethod.Post, BuildUri(peerBaseUri, "/mesh/v1/envelopes"), grant);
        var json = JsonSerializer.SerializeToUtf8Bytes(envelope, RuntimeJsonContext.Default.BrainEnvelope);
        request.Content = new ByteArrayContent(json);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize(bytes, RuntimeJsonContext.Default.BrainEnvelope)
            ?? throw new InvalidOperationException("Mesh peer returned an empty BrainEnvelope.");
    }

    public async Task<ConfidentialEnclaveQuoteBundle> GetAttestationQuoteAsync(
        Uri peerBaseUri,
        PeerCapabilityGrant grant,
        ConfidentialAttestationChallenge challenge,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(challenge);
        if (challenge.Nonce32 is not { Length: 32 })
        {
            throw new ArgumentException("Attestation challenge Nonce32 must be 32 bytes.", nameof(challenge));
        }

        using var client = _egress.Client(_egressClientName);
        using var request = CreateRequest(HttpMethod.Post, BuildUri(peerBaseUri, "/mesh/v1/attestation/quote"), grant);
        var json = JsonSerializer.SerializeToUtf8Bytes(challenge, MeshJsonContext.Default.ConfidentialAttestationChallenge);
        request.Content = new ByteArrayContent(json);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize(bytes, MeshJsonContext.Default.ConfidentialEnclaveQuoteBundle)
            ?? throw new InvalidOperationException("Mesh enclave peer returned an empty attestation quote.");
    }

    public async Task<MeshComputeResponse> ExecuteComputeAsync(Uri peerBaseUri, PeerCapabilityGrant grant, MeshComputeRequest computeRequest, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(computeRequest);
        using var client = _egress.Client(_egressClientName);
        using var request = CreateRequest(HttpMethod.Post, BuildUri(peerBaseUri, "/mesh/v1/compute/execute"), grant);
        var json = JsonSerializer.SerializeToUtf8Bytes(computeRequest, MeshJsonContext.Default.MeshComputeRequest);
        request.Content = new ByteArrayContent(json);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize(bytes, MeshJsonContext.Default.MeshComputeResponse)
            ?? throw new InvalidOperationException("Mesh compute peer returned an empty response.");
    }

    public async IAsyncEnumerable<MeshComputeStreamDelta> StreamComputeAsync(
        Uri peerBaseUri,
        PeerCapabilityGrant grant,
        MeshComputeRequest computeRequest,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(computeRequest);
        using var client = _egress.Client(_egressClientName);
        using var request = CreateRequest(HttpMethod.Post, BuildUri(peerBaseUri, "/mesh/v1/compute/stream"), grant);
        var json = JsonSerializer.SerializeToUtf8Bytes(computeRequest, MeshJsonContext.Default.MeshComputeRequest);
        request.Content = new ByteArrayContent(json);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var delta = JsonSerializer.Deserialize(line, MeshJsonContext.Default.MeshComputeStreamDelta);
            if (delta is not null)
            {
                yield return delta;
                if (delta.Done)
                {
                    yield break;
                }
            }
        }
    }

    private static HttpRequestMessage CreateRequest(HttpMethod method, Uri uri, PeerCapabilityGrant grant)
    {
        var request = new HttpRequestMessage(method, uri);
        request.Headers.TryAddWithoutValidation(MeshHttpEndpoints.GrantHeaderName, MeshHttpEndpoints.EncodeGrantHeader(grant));
        return request;
    }

    private static Uri BuildUri(Uri baseUri, string relativePath)
    {
        ArgumentNullException.ThrowIfNull(baseUri);
        var root = baseUri.AbsoluteUri.TrimEnd('/');
        return new Uri(root + relativePath, UriKind.Absolute);
    }
}
