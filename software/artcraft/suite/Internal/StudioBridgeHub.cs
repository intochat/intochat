using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArtCraft.Software.Suite.Contracts;

namespace ArtCraft.Software.Suite.Internal;

internal sealed record ArtCraftLeasedSaveResponse(
    bool Ok,
    string Id,
    string StudioId,
    string FilePath,
    long BytesWritten,
    long Revision,
    string? RollbackCid);

internal sealed record ArtCraftLeaseErrorResponse(
    string Error,
    string Folder,
    string Message);

internal sealed record ArtCraftLeaseFolderRequest(
    string? Brain,
    string? Folder);

internal sealed record ArtCraftLeaseFolderResponse(
    bool Ok,
    string Folder);

internal sealed record ArtCraftLfsPullRequest(
    string? Brain,
    string? Path);

internal sealed record ArtCraftLfsPullResponse(
    bool Ok,
    string Path,
    string Message);

internal sealed record StudioBridgeOutbound(
    string? RpcId,
    string Action,
    string? Method = null,
    JsonElement? Params = null,
    string? SaveAsPath = null,
    string? Path = null);

internal sealed record StudioBridgeInbound(
    string? RpcId,
    bool Ok,
    JsonElement? Result = null,
    string? Error = null);

internal sealed record GitHubReleaseAssetDto(
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("browser_download_url")] string? BrowserDownloadUrl,
    [property: JsonPropertyName("size")] long? Size = null);

internal sealed record GitHubReleaseDto(
    [property: JsonPropertyName("tag_name")] string? TagName,
    [property: JsonPropertyName("assets")] GitHubReleaseAssetDto[]? Assets = null);

internal sealed record ArtCraftProvisionStatusResponse(
    string StudioId,
    bool Installed,
    string? Version,
    bool IsDownloading,
    double Progress,
    string State,
    string? Message = null,
    string? Error = null);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(ArtCraftLeasedSaveResponse))]
[JsonSerializable(typeof(ArtCraftLeaseErrorResponse))]
[JsonSerializable(typeof(ArtCraftLeaseFolderRequest))]
[JsonSerializable(typeof(ArtCraftLeaseFolderResponse))]
[JsonSerializable(typeof(ArtCraftLfsPullRequest))]
[JsonSerializable(typeof(ArtCraftLfsPullResponse))]
[JsonSerializable(typeof(StudioBridgeOutbound))]
[JsonSerializable(typeof(StudioBridgeInbound))]
[JsonSerializable(typeof(GitHubReleaseDto))]
[JsonSerializable(typeof(GitHubReleaseAssetDto))]
[JsonSerializable(typeof(ArtCraftProvisionStatusResponse))]
internal sealed partial class ArtCraftBridgeJsonContext : JsonSerializerContext;

internal sealed class StudioBridgeHub
{
    private sealed class StudioSession(WebSocket socket) : IDisposable
    {
        public WebSocket Socket { get; } = socket;
        public SemaphoreSlim SendGate { get; } = new(1, 1);
        public ConcurrentDictionary<string, TaskCompletionSource<StudioBridgeInbound>> Pending { get; } = new(StringComparer.Ordinal);

        public void CancelAllPending(string reason)
        {
            foreach (var (rpcId, tcs) in Pending)
            {
                if (Pending.TryRemove(rpcId, out _))
                {
                    tcs.TrySetResult(new StudioBridgeInbound(rpcId, false, Error: reason));
                }
            }
        }

        public void Dispose() => SendGate.Dispose();
    }

    private readonly ConcurrentDictionary<string, StudioSession> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, TaskCompletionSource<bool>>> _readyWaiters = new(StringComparer.OrdinalIgnoreCase);

    internal int PendingReadyWaiterCount(BrainId brain, string studioId)
        => _readyWaiters.TryGetValue(SessionKey(brain, studioId), out var waiters) ? waiters.Count : 0;

    private static string SessionKey(BrainId brain, string studioId)
        => $"{brain.Value}:{studioId.Trim().ToLowerInvariant()}";

    public bool HasActiveSession(BrainId brain, string studioId)
        => _sessions.TryGetValue(SessionKey(brain, studioId), out var s)
            && s.Socket.State == WebSocketState.Open;

    public async Task<bool> WaitForReadyAsync(BrainId brain, string studioId, TimeSpan timeout, CancellationToken ct)
    {
        if (HasActiveSession(brain, studioId))
        {
            return true;
        }

        var key = SessionKey(brain, studioId);
        var waiterId = Guid.NewGuid();
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiters = _readyWaiters.GetOrAdd(key, static _ => new ConcurrentDictionary<Guid, TaskCompletionSource<bool>>());
        waiters[waiterId] = tcs;

        try
        {
            if (HasActiveSession(brain, studioId))
            {
                return true;
            }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            using var reg = cts.Token.Register(static state => ((TaskCompletionSource<bool>)state!).TrySetResult(false), tcs);
            return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            if (_readyWaiters.TryGetValue(key, out var current))
            {
                current.TryRemove(waiterId, out _);
            }
        }
    }

    public async Task AcceptWebSocketAsync(BrainId brain, string studioId, WebSocket socket, CancellationToken ct)
    {
        var key = SessionKey(brain, studioId);
        var session = new StudioSession(socket);
        if (_sessions.TryGetValue(key, out var previous))
        {
            previous.CancelAllPending("Studio session replaced.");
        }

        _sessions[key] = session;
        if (_readyWaiters.TryRemove(key, out var waiters))
        {
            foreach (var (_, waiter) in waiters)
            {
                waiter.TrySetResult(true);
            }
        }

        try
        {
            var buffer = new byte[64 * 1024];
            using var ms = new MemoryStream();
            while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                ms.SetLength(0);
                WebSocketReceiveResult result;
                do
                {
                    result = await socket.ReceiveAsync(buffer, ct).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        return;
                    }

                    if (result.Count > 0)
                    {
                        ms.Write(buffer, 0, result.Count);
                    }
                }
                while (!result.EndOfMessage);

                if (result.MessageType != WebSocketMessageType.Text || ms.Length == 0)
                {
                    continue;
                }

                try
                {
                    var inbound = JsonSerializer.Deserialize(ms.ToArray(), ArtCraftBridgeJsonContext.Default.StudioBridgeInbound);
                    if (inbound is { RpcId.Length: > 0 } && session.Pending.TryRemove(inbound.RpcId, out var tcs))
                    {
                        tcs.TrySetResult(inbound);
                    }
                }
                catch (JsonException)
                {
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (WebSocketException)
        {
        }
        finally
        {
            session.CancelAllPending("Studio WebSocket disconnected.");
            _sessions.TryRemove(new KeyValuePair<string, StudioSession>(key, session));
            session.Dispose();
        }
    }

    public async Task<string> InvokeRequestAsync(
        BrainId brain,
        string studioId,
        string method,
        string paramsJson,
        TimeSpan timeout,
        CancellationToken ct)
    {
        var session = RequireSession(brain, studioId);
        var rpcId = Guid.NewGuid().ToString("N");
        JsonElement? parsedParams = null;
        if (!string.IsNullOrWhiteSpace(paramsJson))
        {
            using var doc = JsonDocument.Parse(paramsJson);
            parsedParams = doc.RootElement.Clone();
        }

        var response = await SendRpcAsync(
            session,
            new StudioBridgeOutbound(rpcId, "request", Method: method, Params: parsedParams),
            timeout,
            ct).ConfigureAwait(false);

        if (!response.Ok)
        {
            throw new InvalidOperationException(response.Error ?? $"Studio '{studioId}' rejected '{method}'.");
        }

        return response.Result is { } el ? el.GetRawText() : "{}";
    }

    public async Task<StudioSaveResult> SaveActiveDocumentAsync(
        BrainId brain,
        string studioId,
        string? saveAsPath,
        TimeSpan timeout,
        CancellationToken ct)
    {
        var session = RequireSession(brain, studioId);
        var rpcId = Guid.NewGuid().ToString("N");
        var response = await SendRpcAsync(
            session,
            new StudioBridgeOutbound(rpcId, "save", SaveAsPath: string.IsNullOrWhiteSpace(saveAsPath) ? null : saveAsPath.Trim()),
            timeout,
            ct).ConfigureAwait(false);

        if (!response.Ok)
        {
            throw new InvalidOperationException(response.Error ?? $"Studio '{studioId}' failed to save.");
        }

        if (response.Result is { ValueKind: JsonValueKind.Object } el)
        {
            var filePath = el.TryGetProperty("filePath", out var fp) ? fp.GetString() ?? string.Empty : (saveAsPath ?? string.Empty);
            var bytesWritten = el.TryGetProperty("bytesWritten", out var bw) && bw.TryGetInt64(out var b) ? b : 0;
            var revision = el.TryGetProperty("revision", out var rv) && rv.TryGetInt64(out var r) ? r : 0;
            var rollbackCid = el.TryGetProperty("rollbackCid", out var rc) ? rc.GetString() : null;
            var saveId = el.TryGetProperty("id", out var sid) ? sid.GetString() : null;
            return new StudioSaveResult(true, studioId, filePath, bytesWritten, rollbackCid, revision, saveId);
        }

        return new StudioSaveResult(true, studioId, saveAsPath ?? string.Empty, 0, null, 0);
    }

    public async Task NotifyReloadAsync(BrainId brain, string studioId, string? path, CancellationToken ct)
    {
        if (!_sessions.TryGetValue(SessionKey(brain, studioId), out var session) || session.Socket.State != WebSocketState.Open)
        {
            return;
        }

        try
        {
            var payload = JsonSerializer.SerializeToUtf8Bytes(
                new StudioBridgeOutbound(null, "reload", Path: path),
                ArtCraftBridgeJsonContext.Default.StudioBridgeOutbound);
            await session.SendGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (session.Socket.State == WebSocketState.Open)
                {
                    await session.Socket.SendAsync(payload, WebSocketMessageType.Text, endOfMessage: true, ct).ConfigureAwait(false);
                }
            }
            finally
            {
                session.SendGate.Release();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }
    }

    private StudioSession RequireSession(BrainId brain, string studioId)
    {
        if (_sessions.TryGetValue(SessionKey(brain, studioId), out var session) && session.Socket.State == WebSocketState.Open)
        {
            return session;
        }

        throw new InvalidOperationException($"Studio '{studioId}' does not have an active live window session. Open it first with window_open.");
    }

    private static async Task<StudioBridgeInbound> SendRpcAsync(
        StudioSession session,
        StudioBridgeOutbound message,
        TimeSpan timeout,
        CancellationToken ct)
    {
        var rpcId = message.RpcId!;
        var tcs = new TaskCompletionSource<StudioBridgeInbound>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Pending[rpcId] = tcs;

        try
        {
            var payload = JsonSerializer.SerializeToUtf8Bytes(message, ArtCraftBridgeJsonContext.Default.StudioBridgeOutbound);
            await session.SendGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await session.Socket.SendAsync(payload, WebSocketMessageType.Text, endOfMessage: true, ct).ConfigureAwait(false);
            }
            finally
            {
                session.SendGate.Release();
            }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            using var reg = cts.Token.Register(static state =>
            {
                var (pending, id, source) = ((ConcurrentDictionary<string, TaskCompletionSource<StudioBridgeInbound>>, string, TaskCompletionSource<StudioBridgeInbound>))state!;
                if (pending.TryRemove(id, out _))
                {
                    source.TrySetException(new TimeoutException($"Timed out waiting for studio bridge RPC '{id}'."));
                }
            }, (session.Pending, rpcId, tcs));

            return await tcs.Task.ConfigureAwait(false);
        }
        catch
        {
            session.Pending.TryRemove(rpcId, out _);
            throw;
        }
    }
}
