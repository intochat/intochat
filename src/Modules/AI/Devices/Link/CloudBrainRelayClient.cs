using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;

namespace IntoChat.OS.Modules.Devices.Link;

internal sealed class CloudBrainRelayClient(
    HttpClient http,
    CloudClient cloud,
    DeviceCredentials credentials,
    IServiceAssertionSigner? signer = null,
    TimeProvider? clock = null,
    TimeSpan? streamIdleTimeout = null) : ICloudBrainRelayClient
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

    // A request/response lane's budget covers reaching the PC (the relay answers once the PC has); a streaming lane's
    // budget covers the whole exchange, with an idle timeout per read and size caps on the body.
    public async Task<TResponse?> DispatchAsync<TRequest, TResponse>(
        ComputeLane<TRequest, TResponse> lane,
        string brain,
        string machineId,
        TRequest request,
        TimeSpan availabilityTimeout,
        CancellationToken ct = default)
        where TRequest : class
        where TResponse : class
    {
        ArgumentNullException.ThrowIfNull(lane);
        ArgumentException.ThrowIfNullOrWhiteSpace(brain);
        ArgumentException.ThrowIfNullOrWhiteSpace(machineId);
        ArgumentNullException.ThrowIfNull(request);

        using var budgetCts = new CancellationTokenSource(lane.Timeout(request, availabilityTimeout), _clock);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, budgetCts.Token);
        var budgetCt = linkedCts.Token;

        try
        {
            using var response = await SendRelayAsync(
                brain,
                HttpMethod.Post,
                lane.Route,
                lane.Dispatch(brain, machineId, request),
                budgetCt,
                HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);

            if (IsUnavailableStatus(response.StatusCode))
            {
                return null;
            }

            response.EnsureSuccessStatusCode();
            if (lane.Stream is not { } stream)
            {
                return await ReadJsonAsync(response, lane.ResponseJson, ct).ConfigureAwait(false);
            }

            var mediaType = response.Content.Headers.ContentType?.MediaType;
            return string.Equals(mediaType, "application/x-ndjson", StringComparison.OrdinalIgnoreCase)
                ? await ReadBoundedStreamAsync(response, lane, stream, request, machineId, budgetCt).ConfigureAwait(false)
                : await ReadBoundedJsonAsync(response, lane, stream, request, machineId, budgetCt).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private async Task<TResponse?> ReadBoundedStreamAsync<TRequest, TResponse>(
        HttpResponseMessage response,
        ComputeLane<TRequest, TResponse> lane,
        ComputeLaneStream<TRequest, TResponse> laneStream,
        TRequest request,
        string machineId,
        CancellationToken budgetCt)
        where TRequest : class
        where TResponse : class
    {
        await using var stream = await response.Content.ReadAsStreamAsync(budgetCt).ConfigureAwait(false);
        var buffer = new byte[8192];
        using var lineBuffer = new MemoryStream(capacity: 4096);
        long totalBytesRead = 0;
        TResponse? terminal = null;
        string? lastError = null;
        var lineLimitError = $"stream-line-limit-exceeded: Connected PC {lane.Name} NDJSON line exceeded 4 MiB cap.";

        async Task ProcessLineAsync()
        {
            var line = Encoding.UTF8.GetString(lineBuffer.GetBuffer(), 0, (int)lineBuffer.Length).Trim();
            lineBuffer.SetLength(0);
            if (string.IsNullOrWhiteSpace(line))
            {
                return;
            }

            var frame = await laneStream.Decode(line).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(frame.Error))
            {
                lastError = frame.Error;
            }

            if (frame.Result is not null)
            {
                terminal = frame.Result;
            }
        }

        while (true)
        {
            var bytesRead = await ReadWithinIdleAsync(stream, buffer, budgetCt).ConfigureAwait(false);
            if (bytesRead == 0)
            {
                break;
            }

            totalBytesRead += bytesRead;
            if (totalBytesRead > MaxStreamBytes)
            {
                return laneStream.Failure(request, machineId, $"stream-size-limit-exceeded: Connected PC {lane.Name} stream exceeded 16 MiB cap.");
            }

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
                    return laneStream.Failure(request, machineId, lineLimitError);
                }

                lineBuffer.Write(buffer, segmentStart, chunkLen);
                await ProcessLineAsync().ConfigureAwait(false);
                segmentStart = i + 1;
            }

            var remaining = bytesRead - segmentStart;
            if (lineBuffer.Length + remaining > MaxStreamLineBytes)
            {
                return laneStream.Failure(request, machineId, lineLimitError);
            }

            lineBuffer.Write(buffer, segmentStart, remaining);
        }

        await ProcessLineAsync().ConfigureAwait(false);
        return terminal ?? laneStream.Failure(
            request,
            machineId,
            lastError ?? $"Connected PC {lane.Name} stream ended without a terminal result.");
    }

    private async Task<TResponse?> ReadBoundedJsonAsync<TRequest, TResponse>(
        HttpResponseMessage response,
        ComputeLane<TRequest, TResponse> lane,
        ComputeLaneStream<TRequest, TResponse> laneStream,
        TRequest request,
        string machineId,
        CancellationToken budgetCt)
        where TRequest : class
        where TResponse : class
    {
        await using var stream = await response.Content.ReadAsStreamAsync(budgetCt).ConfigureAwait(false);
        using var body = new MemoryStream();
        var buffer = new byte[8192];

        while (true)
        {
            var bytesRead = await ReadWithinIdleAsync(stream, buffer, budgetCt).ConfigureAwait(false);
            if (bytesRead == 0)
            {
                break;
            }

            if (body.Length + bytesRead > MaxStreamBytes)
            {
                return laneStream.Failure(request, machineId, $"stream-size-limit-exceeded: Connected PC {lane.Name} response exceeded 16 MiB cap.");
            }

            body.Write(buffer, 0, bytesRead);
        }

        var text = Encoding.UTF8.GetString(body.GetBuffer(), 0, (int)body.Length);
        return string.IsNullOrWhiteSpace(text) ? null : JsonSerializer.Deserialize(text, lane.ResponseJson);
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
