using System.Net.WebSockets;
using IntoChat.Modules.AI.Media;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.AI.Voice;

internal abstract partial class RealtimeWebSocketSessionBase(
    TalkWebSocketTransport transport,
    TimeProvider clock,
    ILogger logger)
{
    private static readonly TimeSpan SilenceTimeout = TimeSpan.FromMinutes(2);

    protected TalkWebSocketTransport Transport => transport;
    protected TimeProvider Clock => clock;
    protected ILogger Logger => logger;

    protected async Task RunClientReceiveLoopAsync(
        Func<byte[], CancellationToken, Task> onBinaryAsync,
        Func<CancellationToken, Task> onInterruptAsync,
        CancellationTokenSource pumpCts)
    {
        try
        {
            await PumpFramesAsync(onBinaryAsync, onInterruptAsync, pumpCts).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException error) { WarnReadingFrame(logger, error); }
        catch (InvalidDataException error) { WarnOversizedFrame(logger, error); }
        finally
        {
            await pumpCts.CancelAsync().ConfigureAwait(false);
        }
    }

    private async Task PumpFramesAsync(
        Func<byte[], CancellationToken, Task> onBinaryAsync,
        Func<CancellationToken, Task> onInterruptAsync,
        CancellationTokenSource pumpCts)
    {
        var buffer = new byte[16 * 1024];
        var lastAudioTimestamp = clock.GetTimestamp();
        while (!pumpCts.IsCancellationRequested && transport.IsOpen)
        {
            var remainingSilence = SilenceTimeout - clock.GetElapsedTime(Volatile.Read(ref lastAudioTimestamp));
            if (remainingSilence <= TimeSpan.Zero) { break; }

            using var silenceCts = CancellationTokenSource.CreateLinkedTokenSource(pumpCts.Token);
            silenceCts.CancelAfter(remainingSilence);
            var (messageType, payload) = await transport.ReceiveFrameAsync(buffer, silenceCts.Token).ConfigureAwait(false);
            if (messageType == WebSocketMessageType.Close) { break; }

            var keepGoing = await DispatchFrameAsync(
                messageType, payload, () => Volatile.Write(ref lastAudioTimestamp, clock.GetTimestamp()),
                onBinaryAsync, onInterruptAsync, pumpCts.Token).ConfigureAwait(false);
            if (!keepGoing) { break; }
        }
    }

    private static async Task<bool> DispatchFrameAsync(
        WebSocketMessageType messageType,
        byte[] payload,
        Action markAudio,
        Func<byte[], CancellationToken, Task> onBinaryAsync,
        Func<CancellationToken, Task> onInterruptAsync,
        CancellationToken ct)
    {
        if (messageType == WebSocketMessageType.Binary)
        {
            if (payload.Length == 0) { return true; }
            markAudio();
            await onBinaryAsync(payload, ct).ConfigureAwait(false);
            return true;
        }

        if (messageType != WebSocketMessageType.Text || payload.Length == 0) { return true; }

        TalkEvent? ev;
        try { ev = JsonSerializer.Deserialize(payload, PluginsMediaJsonContext.Default.TalkEvent); }
        catch (JsonException) { return true; }

        if (ev is TalkEnd) { return false; }
        if (ev is TalkInterrupt) { await onInterruptAsync(ct).ConfigureAwait(false); }
        return true;
    }

    protected Task CloseTransportSafelyAsync()
        => transport.CloseSafelyAsync(WebSocketCloseStatus.NormalClosure, "Session ended.");

    [LoggerMessage(Level = LogLevel.Warning, Message = "reading client WebSocket frame")]
    private static partial void WarnReadingFrame(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "rejecting oversized client frame")]
    private static partial void WarnOversizedFrame(ILogger logger, Exception exception);
}
