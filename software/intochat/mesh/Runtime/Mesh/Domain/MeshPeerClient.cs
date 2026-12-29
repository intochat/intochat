using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using IntoChat.Invocation;
using IntoChat.Sdk.Cloud.Mesh;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.Storage.Mesh;

namespace IntoChat.Software.Mesh.Runtime.Mesh.Domain;

internal sealed class MeshPeerClient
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
        if (response.StatusCode == HttpStatusCode.NotFound) { return false; }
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
        if (response.StatusCode == HttpStatusCode.NotFound) { return null; }
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
    }

    public async Task PutManifestAsync(Uri peerBaseUri, PeerCapabilityGrant grant, EncryptedBrainManifest manifest, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        using var client = _egress.Client(_egressClientName);
        using var request = CreateJsonRequest(HttpMethod.Put, BuildUri(peerBaseUri, $"/mesh/v1/manifests/{Uri.EscapeDataString(manifest.BrainId)}"), grant, manifest, MeshJsonContext.Default.EncryptedBrainManifest);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    public async Task<EncryptedBrainManifest?> GetManifestAsync(Uri peerBaseUri, PeerCapabilityGrant grant, string brainId, CancellationToken ct = default)
    {
        using var client = _egress.Client(_egressClientName);
        using var request = CreateRequest(HttpMethod.Get, BuildUri(peerBaseUri, $"/mesh/v1/manifests/{Uri.EscapeDataString(brainId)}"), grant);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) { return null; }
        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize(bytes, MeshJsonContext.Default.EncryptedBrainManifest);
    }

    public Task<BrainEnvelope> DeliverEnvelopeAsync(Uri peerBaseUri, PeerCapabilityGrant grant, BrainEnvelope envelope, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return PostJsonAsync(peerBaseUri, "/mesh/v1/envelopes", grant, envelope, BrainRelayJsonContext.Default.BrainEnvelope, BrainRelayJsonContext.Default.BrainEnvelope, "Mesh peer returned an empty BrainEnvelope.", ct);
    }

    private async Task<TRes> PostJsonAsync<TReq, TRes>(Uri peerBaseUri, string path, PeerCapabilityGrant grant, TReq payload, JsonTypeInfo<TReq> reqType, JsonTypeInfo<TRes> resType, string emptyError, CancellationToken ct)
    {
        using var client = _egress.Client(_egressClientName);
        using var request = CreateJsonRequest(HttpMethod.Post, BuildUri(peerBaseUri, path), grant, payload, reqType);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize(bytes, resType) ?? throw new InvalidOperationException(emptyError);
    }

    private static HttpRequestMessage CreateJsonRequest<T>(HttpMethod method, Uri uri, PeerCapabilityGrant grant, T payload, JsonTypeInfo<T> typeInfo)
    {
        var request = CreateRequest(method, uri, grant);
        request.Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(payload, typeInfo));
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return request;
    }

    private static HttpRequestMessage CreateRequest(HttpMethod method, Uri uri, PeerCapabilityGrant grant)
    {
        var request = new HttpRequestMessage(method, uri);
        request.Headers.TryAddWithoutValidation(MeshGrantHeaders.GrantHeaderName, MeshGrantHeaders.EncodeGrantHeader(grant));
        return request;
    }

    private static Uri BuildUri(Uri baseUri, string relativePath)
    {
        ArgumentNullException.ThrowIfNull(baseUri);
        return new Uri(baseUri.AbsoluteUri.TrimEnd('/') + relativePath, UriKind.Absolute);
    }
}
