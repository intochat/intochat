using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;

namespace IntoChat.OS.Modules.Devices.Link;

internal sealed partial class CloudBrainRelayClient(
    HttpClient http,
    CloudClient cloud,
    DeviceCredentials credentials,
    IServiceAssertionSigner? signer = null,
    TimeProvider? clock = null,
    TimeSpan? streamIdleTimeout = null) : ICloudBrainRelayClient, IRemoteSynapseTunnel
{
    internal const string ComputeDispatchPurpose = "circle-compute-dispatch";
    internal const int MaxStreamBytes = 16 * 1024 * 1024;
    internal const int MaxStreamLineBytes = 4 * 1024 * 1024;
    internal static readonly TimeSpan DefaultStreamIdleTimeout = TimeSpan.FromSeconds(120);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly TimeSpan _streamIdleTimeout = streamIdleTimeout is { } idle && idle > TimeSpan.Zero
        ? (idle <= DefaultStreamIdleTimeout ? idle : DefaultStreamIdleTimeout)
        : DefaultStreamIdleTimeout;

    public async ValueTask<bool> IsConfiguredAsync(CancellationToken ct = default)
        => await credentials.Read(ct).ConfigureAwait(false) is not null
            || signer is { IsConfigured: true, ServiceUri: not null };

    public async Task<BrainDevicesResponse> BrainModelsAsync(string brain, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brain);
        using var response = await SendRelayAsync(brain, HttpMethod.Get, DeviceRoutes.Catalog + "?brain=" + Uri.EscapeDataString(brain), null, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await ReadJsonAsync(response, DeviceWireJson.Default.BrainDevicesResponse, ct).ConfigureAwait(false)
            ?? throw new InvalidDataException("Cloud returned an empty device models response.");
    }

    public async Task<HttpResponseMessage> BrainChatAsync(BrainChatRequest chat, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(chat);
        ArgumentException.ThrowIfNullOrWhiteSpace(chat.Brain);
        return await SendRelayAsync(chat.Brain, HttpMethod.Post, DeviceRoutes.Chat, SerializeJson(chat, DeviceWireJson.Default.BrainChatRequest), ct, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
    }

    public async Task<BrainComputeNodesResponse?> BrainComputeNodesAsync(string brain, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brain);
        using var response = await SendRelayAsync(brain, HttpMethod.Get, DeviceRoutes.ComputeNodes + "?brain=" + Uri.EscapeDataString(brain), null, ct).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.NotImplemented) { return null; }
        response.EnsureSuccessStatusCode();
        return await ReadJsonAsync(response, DeviceWireJson.Default.BrainComputeNodesResponse, ct).ConfigureAwait(false);
    }

    public async Task<RemoteSynapseResult> Call(BrainId brain, RemoteSynapseCall call, TimeSpan? reachWithin, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brain.Value);
        ArgumentNullException.ThrowIfNull(call);
        if (call.Streaming) { throw new ArgumentException("A streaming call is dispatched with Stream.", nameof(call)); }

        using var answered = await DispatchWithReachAsync(brain, call, reachWithin, ct).ConfigureAwait(false);
        var body = await ReadBoundedBodyAsync(answered, ct).ConfigureAwait(false);
        if (body is null) { return new RemoteSynapseResult(call.CallId, Ok: false, PayloadJson: null, SizeLimitError(call, "response")); }

        return (string.IsNullOrWhiteSpace(body) ? null : JsonSerializer.Deserialize(body, DeviceWireJson.Default.RemoteSynapseResult))
            ?? throw new InvalidDataException("Cloud returned an empty tunnel result.");
    }

    private async Task<HttpResponseMessage> DispatchWithReachAsync(BrainId brain, RemoteSynapseCall call, TimeSpan? reachWithin, CancellationToken ct)
    {
        using var reach = reachWithin is { } within ? new CancellationTokenSource(within, _clock) : null;
        using var reachCt = CancellationTokenSource.CreateLinkedTokenSource(ct, reach?.Token ?? CancellationToken.None);
        return await DispatchAsync(brain, call, reachCt.Token).ConfigureAwait(false);
    }

    public async IAsyncEnumerable<RemoteSynapseChunk> Stream(
        BrainId brain,
        RemoteSynapseCall call,
        [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brain.Value);
        ArgumentNullException.ThrowIfNull(call);
        if (!call.Streaming) { throw new ArgumentException("A unary call is dispatched with Call.", nameof(call)); }

        using var response = await DispatchAsync(brain, call, ct).ConfigureAwait(false);
        if (!string.Equals(response.Content.Headers.ContentType?.MediaType, "application/x-ndjson", StringComparison.OrdinalIgnoreCase))
        {
            yield return await ReadSingleRefusalChunkAsync(response, call, ct).ConfigureAwait(false);
            yield break;
        }

        await foreach (var chunk in ReadStreamChunksAsync(response, call, ct).ConfigureAwait(false))
        {
            yield return chunk;
        }
    }

    private async Task<HttpResponseMessage> SendRelayAsync(
        string brainId,
        HttpMethod method,
        string route,
        byte[]? bodyBytes,
        CancellationToken ct,
        HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead)
    {
        if (await credentials.Read(ct).ConfigureAwait(false) is not null)
        {
            Func<HttpContent>? createContent = bodyBytes is not null ? () => CreateJsonContent(bodyBytes) : null;
            return await cloud.SendSignedAsync(method, route, createContent, ct, completion).ConfigureAwait(false);
        }

        if (signer is not { IsConfigured: true, ServiceUri: { } baseUri }) { throw new DeviceUnavailableException("relay-unconfigured"); }

        using var request = new HttpRequestMessage(method, CloudRelayRequestSigner.Combine(baseUri, route))
        {
            Content = bodyBytes is not null ? CreateJsonContent(bodyBytes) : null,
        };
        CloudRelayRequestSigner.TrySignWithServiceAssertion(request, signer, brainId, ComputeDispatchPurpose, bodyBytes ?? []);
        return await http.SendAsync(request, completion, ct).ConfigureAwait(false);
    }

    private static bool IsUnavailableStatus(HttpStatusCode statusCode)
        => statusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.Gone or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;

    private static ByteArrayContent CreateJsonContent(byte[] bodyBytes)
    {
        var content = new ByteArrayContent(bodyBytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        return content;
    }

    private static byte[] SerializeJson<T>(T value, JsonTypeInfo<T> typeInfo)
        => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, typeInfo));

    private static async Task<T?> ReadJsonAsync<T>(HttpResponseMessage response, JsonTypeInfo<T> typeInfo, CancellationToken ct)
    {
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(text) ? default : JsonSerializer.Deserialize(text, typeInfo);
    }
}
