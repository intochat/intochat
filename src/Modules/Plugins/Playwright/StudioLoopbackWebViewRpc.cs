using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.Microsoft.Playwright;

public static partial class StudioLoopbackWebViewRpc
{
    private static readonly ConcurrentDictionary<string, ConcurrentDictionary<string, LoopbackSession>> Sessions = new(StringComparer.OrdinalIgnoreCase);

    private static string SessionKey(string brainId, string studioId)
        => $"{brainId.Trim()}:{studioId.Trim().ToLowerInvariant()}";

    public static bool HasActiveSession(string brainId, string studioId)
    {
        if (string.IsNullOrWhiteSpace(brainId) || string.IsNullOrWhiteSpace(studioId)) { return false; }
        return Sessions.TryGetValue(SessionKey(brainId, studioId), out var group)
            && group.Values.Any(static s => s.IsOpen);
    }

    public static async Task RegisterWebSocketSessionAsync(
        string brainId,
        string studioId,
        string windowId,
        WebSocket socket,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(studioId);
        ArgumentNullException.ThrowIfNull(socket);
        var normalizedWindow = string.IsNullOrWhiteSpace(windowId) ? Guid.NewGuid().ToString("N") : windowId.Trim();
        var key = SessionKey(brainId, studioId);
        var group = Sessions.GetOrAdd(key, static _ => new(StringComparer.OrdinalIgnoreCase));
        var session = new LoopbackSession(socket);
        group[normalizedWindow] = session;
        try
        {
            await session.PumpReceiveLoopAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            if (group.TryRemove(normalizedWindow, out var removed))
            {
                removed.AbortPending();
            }
        }
    }

    public static async Task<string> InvokeAsync(
        string brainId,
        string studioId,
        string tool,
        string? target,
        string paramsJson,
        TimeSpan timeout,
        TimeProvider timeProvider,
        CancellationToken ct)
    {
        var session = ResolveSession(brainId, studioId)
            ?? throw new InvalidOperationException("page not rendering: open the app's window");
        var requestId = Guid.NewGuid().ToString("N");
        var payload = BuildRequestJson(requestId, tool, target, paramsJson);
        return await session.InvokeAsync(requestId, payload, timeout, timeProvider, ct).ConfigureAwait(false);
    }

    private static LoopbackSession? ResolveSession(string brainId, string studioId)
    {
        if (!Sessions.TryGetValue(SessionKey(brainId, studioId), out var group)) { return null; }
        return group.Values.LastOrDefault(static s => s.IsOpen);
    }

    private static string BuildRequestJson(string requestId, string tool, string? target, string paramsJson)
    {
        using var paramsDoc = JsonDocument.Parse(string.IsNullOrWhiteSpace(paramsJson) ? "{}" : paramsJson);
        var request = new LoopbackRpcRequest(requestId, tool, target ?? string.Empty, paramsDoc.RootElement.Clone());
        return JsonSerializer.Serialize(request, StudioLoopbackRpcJsonContext.Default.LoopbackRpcRequest);
    }

    private sealed class LoopbackSession(WebSocket socket)
    {
        private readonly ConcurrentDictionary<string, TaskCompletionSource<string>> _pending = new(StringComparer.Ordinal);
        private readonly SemaphoreSlim _sendLock = new(1, 1);

        public bool IsOpen => socket.State == WebSocketState.Open;

        public async Task<string> InvokeAsync(
            string requestId,
            string payloadJson,
            TimeSpan timeout,
            TimeProvider timeProvider,
            CancellationToken ct)
        {
            var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[requestId] = tcs;
            try
            {
                await SendAsync(payloadJson, ct).ConfigureAwait(false);
                using var timeoutCts = new CancellationTokenSource(timeout, timeProvider);
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
                using var reg = linked.Token.Register(static state =>
                {
                    var (source, outerCt) = ((TaskCompletionSource<string>, CancellationToken))state!;
                    if (outerCt.IsCancellationRequested) { source.TrySetCanceled(outerCt); }
                    else { source.TrySetException(new TimeoutException("page not rendering: open the app's window")); }
                }, (tcs, ct));
                return await tcs.Task.ConfigureAwait(false);
            }
            finally
            {
                _pending.TryRemove(requestId, out _);
            }
        }

        public async Task PumpReceiveLoopAsync(CancellationToken ct)
        {
            var buffer = new byte[16 * 1024];
            using var ms = new MemoryStream();
            while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                var result = await socket.ReceiveAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close) { break; }
                ms.Write(buffer, 0, result.Count);
                if (!result.EndOfMessage) { continue; }
                HandleMessage(Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
                ms.SetLength(0);
            }
        }

        public void AbortPending()
        {
            foreach (var entry in _pending)
            {
                if (_pending.TryRemove(entry.Key, out var tcs))
                {
                    tcs.TrySetException(new InvalidOperationException("page not rendering: WebView disconnected"));
                }
            }
        }

        private async Task SendAsync(string json, CancellationToken ct)
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            await _sendLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await socket.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, endOfMessage: true, ct).ConfigureAwait(false);
            }
            finally
            {
                _sendLock.Release();
            }
        }

        private void HandleMessage(string json)
        {
            LoopbackRpcResponse? response;
            try { response = JsonSerializer.Deserialize(json, StudioLoopbackRpcJsonContext.Default.LoopbackRpcResponse); }
            catch (JsonException) { return; }
            if (response is null || string.IsNullOrWhiteSpace(response.RequestId) || !_pending.TryRemove(response.RequestId, out var tcs)) { return; }
            if (!response.Ok) { tcs.TrySetException(new InvalidOperationException(response.Error ?? "Studio WebView RPC failed.")); }
            else { tcs.TrySetResult(string.IsNullOrWhiteSpace(response.ResultJson) ? "{}" : response.ResultJson); }
        }
    }
}

internal sealed record LoopbackRpcRequest(
    [property: JsonPropertyName("requestId")] string RequestId,
    [property: JsonPropertyName("tool")] string Tool,
    [property: JsonPropertyName("target")] string Target,
    [property: JsonPropertyName("params")] JsonElement Params);

internal sealed record LoopbackRpcResponse(
    [property: JsonPropertyName("requestId")] string RequestId,
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("resultJson")] string? ResultJson = null,
    [property: JsonPropertyName("error")] string? Error = null);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(LoopbackRpcRequest))]
[JsonSerializable(typeof(LoopbackRpcResponse))]
internal sealed partial class StudioLoopbackRpcJsonContext : JsonSerializerContext;
