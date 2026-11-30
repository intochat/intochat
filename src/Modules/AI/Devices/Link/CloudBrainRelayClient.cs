using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;

namespace IntoChat.OS.Modules.Devices.Link;

internal sealed class CloudBrainRelayClient(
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
        using var response = await SendRelayAsync(
            brain,
            HttpMethod.Get,
            DeviceRoutes.Catalog + "?brain=" + Uri.EscapeDataString(brain),
            bodyBytes: null,
            ct).ConfigureAwait(false);

        response.EnsureSuccessStatusCode();
        return await ReadJsonAsync(response, DeviceWireJson.Default.BrainDevicesResponse, ct).ConfigureAwait(false)
            ?? throw new InvalidDataException("Cloud returned an empty device models response.");
    }

    public async Task<HttpResponseMessage> BrainChatAsync(BrainChatRequest chat, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(chat);
        ArgumentException.ThrowIfNullOrWhiteSpace(chat.Brain);
        var bodyBytes = SerializeJson(chat, DeviceWireJson.Default.BrainChatRequest);
        return await SendRelayAsync(
            chat.Brain,
            HttpMethod.Post,
            DeviceRoutes.Chat,
            bodyBytes,
            ct,
            HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
    }

    public async Task<BrainComputeNodesResponse?> BrainComputeNodesAsync(string brain, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brain);
        using var response = await SendRelayAsync(
            brain,
            HttpMethod.Get,
            DeviceRoutes.ComputeNodes + "?brain=" + Uri.EscapeDataString(brain),
            bodyBytes: null,
            ct).ConfigureAwait(false);

        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.NotImplemented)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await ReadJsonAsync(response, DeviceWireJson.Default.BrainComputeNodesResponse, ct).ConfigureAwait(false);
    }

    // The caller's token bounds the exchange and reachWithin the wait for the relay's headers (the PC claimed the call);
    // each read also has an idle timeout and the body has size caps.
    public async Task<RemoteSynapseResult> Call(BrainId brain, RemoteSynapseCall call, TimeSpan? reachWithin, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brain.Value);
        ArgumentNullException.ThrowIfNull(call);
        if (call.Streaming)
        {
            throw new ArgumentException("A streaming call is dispatched with Stream.", nameof(call));
        }

        HttpResponseMessage response;
        using (var reach = reachWithin is { } within ? new CancellationTokenSource(within, _clock) : null)
        using (var reachCt = CancellationTokenSource.CreateLinkedTokenSource(ct, reach?.Token ?? CancellationToken.None))
        {
            response = await DispatchAsync(brain, call, reachCt.Token).ConfigureAwait(false);
        }

        using var answered = response;
        var body = await ReadBoundedBodyAsync(answered, ct).ConfigureAwait(false);
        if (body is null)
        {
            return new RemoteSynapseResult(call.CallId, Ok: false, PayloadJson: null, SizeLimitError(call, "response"));
        }

        return (string.IsNullOrWhiteSpace(body) ? null : JsonSerializer.Deserialize(body, DeviceWireJson.Default.RemoteSynapseResult))
            ?? throw new InvalidDataException("Cloud returned an empty tunnel result.");
    }

    public async IAsyncEnumerable<RemoteSynapseChunk> Stream(
        BrainId brain,
        RemoteSynapseCall call,
        [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brain.Value);
        ArgumentNullException.ThrowIfNull(call);
        if (!call.Streaming)
        {
            throw new ArgumentException("A unary call is dispatched with Call.", nameof(call));
        }

        using var response = await DispatchAsync(brain, call, ct).ConfigureAwait(false);
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (!string.Equals(mediaType, "application/x-ndjson", StringComparison.OrdinalIgnoreCase))
        {
            // The relay answered the stream with one result (a refusal or timeout before the PC streamed).
            var body = await ReadBoundedBodyAsync(response, ct).ConfigureAwait(false);
            var result = string.IsNullOrWhiteSpace(body)
                ? null
                : JsonSerializer.Deserialize(body, DeviceWireJson.Default.RemoteSynapseResult);
            var error = body is null
                ? SizeLimitError(call, "response")
                : result is { Ok: true } ? result.Error : result?.Error ?? "relay-refused";
            yield return new RemoteSynapseChunk(call.CallId, Seq: 0, result?.PayloadJson, Done: true, error);
            yield break;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var buffer = new byte[8192];
        using var lineBuffer = new MemoryStream(capacity: 4096);
        var lines = new List<string>();
        long totalBytesRead = 0;
        long seq = 0;

        while (true)
        {
            var bytesRead = await ReadWithinIdleAsync(stream, buffer, ct).ConfigureAwait(false);
            totalBytesRead += bytesRead;
            var limitError = totalBytesRead > MaxStreamBytes
                ? SizeLimitError(call, "stream")
                : SplitLines(buffer, bytesRead, lineBuffer, lines, call);

            if (bytesRead == 0 && lineBuffer.Length > 0)
            {
                lines.Add(Encoding.UTF8.GetString(lineBuffer.GetBuffer(), 0, (int)lineBuffer.Length));
                lineBuffer.SetLength(0);
            }

            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                var chunk = JsonSerializer.Deserialize(line.Trim(), DeviceWireJson.Default.RemoteSynapseChunk)
                    ?? throw new InvalidDataException("Cloud returned an empty tunnel chunk.");
                seq = chunk.Seq;
                yield return chunk;
                if (chunk.Done)
                {
                    yield break;
                }
            }

            lines.Clear();
            if (limitError is not null)
            {
                yield return new RemoteSynapseChunk(call.CallId, seq + 1, PayloadJson: null, Done: true, limitError);
                yield break;
            }

            if (bytesRead == 0)
            {
                yield break;
            }
        }
    }

    // Splits one read into complete lines; answers the cap error when a line outgrows MaxStreamLineBytes.
    private static string? SplitLines(byte[] buffer, int bytesRead, MemoryStream lineBuffer, List<string> lines, RemoteSynapseCall call)
    {
        var lineLimitError = $"stream-line-limit-exceeded: Connected PC {call.Capability} NDJSON line exceeded 4 MiB cap.";
        var segmentStart = 0;
        for (var i = 0; i < bytesRead; i++)
        {
            if (buffer[i] != (byte)'\n')
            {
                continue;
            }

            var chunkLen = i - segmentStart;
            if (lineBuffer.Length + chunkLen > MaxStreamLineBytes)
            {
                return lineLimitError;
            }

            lineBuffer.Write(buffer, segmentStart, chunkLen);
            lines.Add(Encoding.UTF8.GetString(lineBuffer.GetBuffer(), 0, (int)lineBuffer.Length));
            lineBuffer.SetLength(0);
            segmentStart = i + 1;
        }

        var remaining = bytesRead - segmentStart;
        if (lineBuffer.Length + remaining > MaxStreamLineBytes)
        {
            return lineLimitError;
        }

        lineBuffer.Write(buffer, segmentStart, remaining);
        return null;
    }

    private static string SizeLimitError(RemoteSynapseCall call, string what)
        => $"stream-size-limit-exceeded: Connected PC {call.Capability} {what} exceeded 16 MiB cap.";

    private async Task<HttpResponseMessage> DispatchAsync(BrainId brain, RemoteSynapseCall call, CancellationToken ct)
    {
        var response = await SendRelayAsync(
            brain.Value,
            HttpMethod.Post,
            DeviceRoutes.TunnelDispatch,
            SerializeJson(call, DeviceWireJson.Default.RemoteSynapseCall),
            ct,
            HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);

        if (IsUnavailableStatus(response.StatusCode))
        {
            var status = (int)response.StatusCode;
            response.Dispose();
            throw new DeviceUnavailableException($"relay-{status}");
        }

        if (!response.IsSuccessStatusCode)
        {
            using (response)
            {
                response.EnsureSuccessStatusCode();
            }
        }

        return response;
    }

    // Null when the body outgrew MaxStreamBytes.
    private async Task<string?> ReadBoundedBodyAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var body = new MemoryStream();
        var buffer = new byte[8192];

        while (true)
        {
            var bytesRead = await ReadWithinIdleAsync(stream, buffer, ct).ConfigureAwait(false);
            if (bytesRead == 0)
            {
                break;
            }

            if (body.Length + bytesRead > MaxStreamBytes)
            {
                return null;
            }

            body.Write(buffer, 0, bytesRead);
        }

        return Encoding.UTF8.GetString(body.GetBuffer(), 0, (int)body.Length);
    }

    private async Task<int> ReadWithinIdleAsync(Stream stream, byte[] buffer, CancellationToken budgetCt)
    {
        using var idleTimeoutCts = new CancellationTokenSource(_streamIdleTimeout, _clock);
        using var readCts = CancellationTokenSource.CreateLinkedTokenSource(budgetCt, idleTimeoutCts.Token);
        return await stream.ReadAsync(buffer.AsMemory(), readCts.Token).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> SendRelayAsync(
        string brainId,
        HttpMethod method,
        string route,
        byte[]? bodyBytes,
        CancellationToken ct,
        HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead)
    {
        // Single-machine device link takes precedence over hosted service-assertion auth.
        if (await credentials.Read(ct).ConfigureAwait(false) is not null)
        {
            Func<HttpContent>? createContent = bodyBytes is not null
                ? () => CreateJsonContent(bodyBytes)
                : null;
            return await cloud.SendSignedAsync(method, route, createContent, ct, completion).ConfigureAwait(false);
        }

        if (signer is not { IsConfigured: true, ServiceUri: { } baseUri })
        {
            throw new DeviceUnavailableException("relay-unconfigured");
        }

        var url = CloudRelayRequestSigner.Combine(baseUri, route);
        using var request = new HttpRequestMessage(method, url)
        {
            Content = bodyBytes is not null ? CreateJsonContent(bodyBytes) : null,
        };
        CloudRelayRequestSigner.TrySignWithServiceAssertion(
            request,
            signer,
            brainId,
            ComputeDispatchPurpose,
            bodyBytes ?? []);

        return await http.SendAsync(request, completion, ct).ConfigureAwait(false);
    }

    private static bool IsUnavailableStatus(HttpStatusCode statusCode)
        => statusCode is HttpStatusCode.Forbidden
            or HttpStatusCode.NotFound
            or HttpStatusCode.Gone
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout;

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
