using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.Json;

namespace IntoChat.Invocation;

internal static class BrainRelaySessionLoop
{
    private static readonly TimeSpan OversizedFrameCloseTimeout = TimeSpan.FromSeconds(2);

    public static async Task<WebSocketCloseStatus?> ProcessAsync(
        WebSocket socket,
        Uri httpStreamUri,
        BrainEnvelopeReceiver receiver,
        BrainRelayClientOptions options,
        TimeProvider timeProvider,
        Action onHealthyActivity,
        Action<string> reportDiagnostic,
        CancellationToken ct)
    {
        var maxFrameBytes = options.MaxInboundFrameBytes > 0 ? options.MaxInboundFrameBytes : 2 * 1024 * 1024;
        var receiveBuffer = new byte[16 * 1024];
        using var messageBuffer = new MemoryStream();
        while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open)
        {
            var (status, messageType, oversized) = await ReadFrameAsync(socket, receiveBuffer, messageBuffer, maxFrameBytes, ct).ConfigureAwait(false);
            if (status is not null) { return status; }
            if (oversized)
            {
                await CloseOversizedSocketAsync(socket, timeProvider, ct).ConfigureAwait(false);
                return WebSocketCloseStatus.MessageTooBig;
            }
            if (messageType != WebSocketMessageType.Text || messageBuffer.Length == 0) { continue; }
            await DispatchFrameAsync(socket, httpStreamUri, receiver, options, onHealthyActivity, reportDiagnostic, messageBuffer, ct).ConfigureAwait(false);
        }
        return socket.CloseStatus;
    }

    private static async Task<(WebSocketCloseStatus? CloseStatus, WebSocketMessageType MessageType, bool Oversized)> ReadFrameAsync(
        WebSocket socket, byte[] receiveBuffer, MemoryStream messageBuffer, int maxFrameBytes, CancellationToken ct)
    {
        messageBuffer.SetLength(0);
        WebSocketReceiveResult result;
        long totalBytes = 0;
        do
        {
            result = await socket.ReceiveAsync(receiveBuffer, ct).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return (await CompleteCloseAsync(socket, result, ct).ConfigureAwait(false), result.MessageType, false);
            }
            totalBytes += result.Count;
            if (totalBytes > maxFrameBytes) { return (null, result.MessageType, true); }
            if (result.Count > 0) { messageBuffer.Write(receiveBuffer, 0, result.Count); }
        }
        while (!result.EndOfMessage);
        return (null, result.MessageType, false);
    }

    private static async Task<WebSocketCloseStatus?> CompleteCloseAsync(WebSocket socket, WebSocketReceiveResult result, CancellationToken ct)
    {
        if (socket.State == WebSocketState.CloseReceived)
        {
            try { await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "Closed", ct).ConfigureAwait(false); }
            catch (WebSocketException error) { Trace.TraceWarning($"WebSocket peer terminated during close handshake ({error.WebSocketErrorCode})."); }
        }
        return result.CloseStatus ?? socket.CloseStatus;
    }

    private static async Task DispatchFrameAsync(
        WebSocket socket, Uri httpStreamUri, BrainEnvelopeReceiver receiver, BrainRelayClientOptions options,
        Action onHealthyActivity, Action<string> reportDiagnostic, MemoryStream messageBuffer, CancellationToken ct)
    {
        BrainStreamFrame? frame;
        try { frame = JsonSerializer.Deserialize(messageBuffer.GetBuffer().AsSpan(0, (int)messageBuffer.Length), BrainStreamJsonContext.Default.BrainStreamFrame); }
        catch (JsonException) { options.OnStreamDiagnostic?.Invoke("Ignored malformed JSON frame on brain relay stream."); return; }
        if (frame is null || string.IsNullOrWhiteSpace(frame.Type)) { return; }
        switch (frame.Type)
        {
            case BrainStreamFrameTypes.Deliver:
                onHealthyActivity();
                await HandleDeliverFrameAsync(socket, frame, receiver, reportDiagnostic, ct).ConfigureAwait(false);
                break;
            case BrainStreamFrameTypes.Ping:
                onHealthyActivity();
                await SendStreamFrameAsync(socket, new BrainStreamFrame(BrainStreamFrameTypes.Pong), ct).ConfigureAwait(false);
                break;
            case BrainStreamFrameTypes.AuthOk or BrainStreamFrameTypes.Pong or BrainStreamFrameTypes.Acked:
                onHealthyActivity();
                break;
            case BrainStreamFrameTypes.Error:
                await HandleErrorFrameAsync(socket, httpStreamUri, frame, options, ct).ConfigureAwait(false);
                break;
        }
    }

    private static async Task HandleErrorFrameAsync(WebSocket socket, Uri httpStreamUri, BrainStreamFrame frame, BrainRelayClientOptions options, CancellationToken ct)
    {
        options.OnStreamDiagnostic?.Invoke($"Relay stream error frame: {frame.Code ?? "unknown"}.");
        if (string.Equals(frame.Code, "auth_expiring", StringComparison.OrdinalIgnoreCase) && options.CreateAuthRefreshFrameAsync is not null)
        {
            var refreshFrame = await options.CreateAuthRefreshFrameAsync(httpStreamUri, ct).ConfigureAwait(false);
            if (refreshFrame is not null) { await SendStreamFrameAsync(socket, refreshFrame, ct).ConfigureAwait(false); }
        }
    }

    private static async Task HandleDeliverFrameAsync(
        WebSocket socket, BrainStreamFrame frame, BrainEnvelopeReceiver receiver, Action<string> reportDiagnostic, CancellationToken ct)
    {
        var incoming = frame.Envelope;
        if (incoming is null || string.IsNullOrEmpty(incoming.MessageId)) { return; }
        BrainEnvelope reply;
        try { reply = await receiver.DeliverAsync(incoming, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error) { reportDiagnostic($"Local envelope delivery failed ({error.GetType().Name}); skipping lease ack."); return; }
        var ackFrame = incoming.OneWay
            ? new BrainStreamFrame(BrainStreamFrameTypes.Ack, MessageId: incoming.MessageId, LeaseId: frame.LeaseId)
            : new BrainStreamFrame(BrainStreamFrameTypes.Reply, Envelope: reply, LeaseId: frame.LeaseId);
        await SendStreamFrameAsync(socket, ackFrame, ct).ConfigureAwait(false);
    }

    private static async Task SendStreamFrameAsync(WebSocket socket, BrainStreamFrame frame, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(frame, BrainStreamJsonContext.Default.BrainStreamFrame);
        await socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct).ConfigureAwait(false);
    }

    private static async Task CloseOversizedSocketAsync(WebSocket socket, TimeProvider timeProvider, CancellationToken ct)
    {
        if (socket.State != WebSocketState.Open) { socket.Abort(); return; }
        using var timeoutCts = new CancellationTokenSource(OversizedFrameCloseTimeout, timeProvider);
        using var closeCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        try
        {
            await socket.CloseOutputAsync(WebSocketCloseStatus.MessageTooBig, "Inbound frame exceeded client limit.", closeCts.Token).ConfigureAwait(false);
            if (timeoutCts.IsCancellationRequested && socket.State != WebSocketState.Aborted)
            {
                socket.Abort();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { socket.Abort(); throw; }
        catch (Exception error) { Trace.TraceWarning($"WebSocket oversized frame close failed ({error.GetType().Name}); aborting socket."); socket.Abort(); }
    }
}
