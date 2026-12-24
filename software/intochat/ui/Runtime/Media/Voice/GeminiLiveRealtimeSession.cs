using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.AI.Voice;

internal sealed partial class GeminiLiveRealtimeSession : IRealtimeClientSession, IInterruptibleRealtimeSession
{
    private const int MaxServerFrameBytes = 4 * 1024 * 1024;
    private const int OutputChannelCapacity = 256;

    private readonly WebSocket _socket;
    private readonly string _modelId;
    private readonly RealtimeSessionOptions? _options;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly Channel<RealtimeServerMessage> _output = Channel.CreateBounded<RealtimeServerMessage>(
        new BoundedChannelOptions(OutputChannelCapacity) { SingleReader = true, SingleWriter = false, FullMode = BoundedChannelFullMode.Wait });
    private readonly ConcurrentDictionary<string, string> _callNames = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _sessionCts = new();
    private readonly Task _receiveTask;
    private readonly ILogger? _logger;
    private int _disposed;
    private long _turnCounter;

    internal GeminiLiveRealtimeSession(WebSocket socket, string modelId, RealtimeSessionOptions? options, ILogger? logger = null)
    {
        _socket = socket;
        _modelId = modelId;
        _options = options;
        _logger = logger;
        _receiveTask = Task.Run(ReceiveLoopAsync);
    }

    public RealtimeSessionOptions? Options => _options;

    internal Task SendSetupAsync(CancellationToken ct)
        => SendJsonAsync(GeminiLiveWireProtocol.BuildSetupJson(_modelId, _options), ct);

    public async Task SendAsync(RealtimeClientMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (Volatile.Read(ref _disposed) != 0) { return; }

        switch (message)
        {
            case InputAudioBufferAppendRealtimeClientMessage append when !append.Content.Data.IsEmpty:
                var rate = _options?.InputAudioFormat?.SampleRate ?? GeminiLiveRealtimeClient.InputSampleRate;
                await SendJsonAsync(GeminiLiveWireProtocol.BuildRealtimeAudioJson(Convert.ToBase64String(append.Content.Data.Span), rate), cancellationToken).ConfigureAwait(false);
                return;

            case CreateConversationItemRealtimeClientMessage item when item.Item?.Contents is { Count: > 0 }:
                await SendConversationItemAsync(item.Item.Contents, cancellationToken).ConfigureAwait(false);
                return;

            case RealtimeClientMessage { RawRepresentation: OpenAI.Realtime.RealtimeClientCommandResponseCancel }:
                await InterruptAndTruncateAsync(null, 0, cancellationToken).ConfigureAwait(false);
                return;
        }
    }

    private async Task SendConversationItemAsync(IList<AIContent> contents, CancellationToken ct)
    {
        foreach (var media in contents.OfType<DataContent>())
        {
            if (!media.Data.IsEmpty && !string.IsNullOrWhiteSpace(media.MediaType) && media.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                await SendJsonAsync(GeminiLiveWireProtocol.BuildRealtimeMediaJson(Convert.ToBase64String(media.Data.Span), media.MediaType), ct).ConfigureAwait(false);
            }
        }

        var textPrompt = string.Join(" ", contents.OfType<TextContent>().Select(static c => c.Text?.Trim()).Where(static t => !string.IsNullOrWhiteSpace(t)));
        if (!string.IsNullOrWhiteSpace(textPrompt))
        {
            await SendJsonAsync(GeminiLiveWireProtocol.BuildClientTextTurnJson(textPrompt), ct).ConfigureAwait(false);
        }

        var results = contents.OfType<FunctionResultContent>().ToArray();
        if (results.Length > 0)
        {
            await SendJsonAsync(GeminiLiveWireProtocol.BuildToolResponseJson(results, _callNames), ct).ConfigureAwait(false);
        }
    }

    public async Task InterruptAndTruncateAsync(string? interruptedItemId, int playedAudioMs, CancellationToken ct)
    {
        _ = interruptedItemId;
        _ = playedAudioMs;
        if (Volatile.Read(ref _disposed) != 0) { return; }

        try { await SendJsonAsync(GeminiLiveWireProtocol.BuildInterruptJson(), ct).ConfigureAwait(false); }
        catch (Exception error) when (error is WebSocketException or ObjectDisposedException or OperationCanceledException)
        {
            if (_logger is not null) { WarnInterruptSend(_logger, error); }
        }

        _output.Writer.TryWrite(new RealtimeServerMessage { Type = VoiceRealtimeMessageTypes.Interrupted });
    }

    public async IAsyncEnumerable<RealtimeServerMessage> GetStreamingResponseAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var message in _output.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            yield return message;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) { return; }
        await _sessionCts.CancelAsync().ConfigureAwait(false);
        await CloseSocketSafeAsync().ConfigureAwait(false);
        try { await _receiveTask.ConfigureAwait(false); }
        catch (OperationCanceledException ex) { _ = ex; }

        _output.Writer.TryComplete();
        _socket.Dispose();
        _sendLock.Dispose();
        _sessionCts.Dispose();
    }

    private async Task CloseSocketSafeAsync()
    {
        try
        {
            if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using var closeCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Session ended.", closeCts.Token).ConfigureAwait(false);
            }
        }
        catch (Exception error) when (error is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
            if (_logger is not null) { WarnClosingSocket(_logger, error); }
        }
    }

    private async Task SendJsonAsync(string json, CancellationToken ct)
    {
        if (_socket.State != WebSocketState.Open) { return; }
        var bytes = Encoding.UTF8.GetBytes(json);
        await _sendLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_socket.State == WebSocketState.Open) { await _socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct).ConfigureAwait(false); }
        }
        finally { _sendLock.Release(); }
    }

    private async Task ReceiveLoopAsync()
    {
        var buffer = new byte[32 * 1024];
        try
        {
            while (!_sessionCts.IsCancellationRequested && _socket.State == WebSocketState.Open)
            {
                var frame = await ReadServerFrameAsync(buffer).ConfigureAwait(false);
                if (frame is null) { return; }
                if (frame.Length > 0) { GeminiLiveWireProtocol.ParseServerFrame(frame, _callNames, ref _turnCounter, _output.Writer); }
            }
        }
        catch (OperationCanceledException) { return; }
        catch (Exception error) when (error is WebSocketException or IOException or InvalidDataException or InvalidOperationException or System.Text.Json.JsonException or ObjectDisposedException)
        {
            if (_logger is not null) { WarnReceivingFrame(_logger, error); }
            _output.Writer.TryWrite(new ErrorRealtimeServerMessage { Type = RealtimeServerMessageType.Error, Error = new ErrorContent(error.Message) });
        }
        finally { _output.Writer.TryComplete(); }
    }

    private async Task<byte[]?> ReadServerFrameAsync(byte[] buffer)
    {
        using var ms = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await _socket.ReceiveAsync(buffer, _sessionCts.Token).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close) { return null; }
            if (ms.Length + result.Count > MaxServerFrameBytes) { throw new InvalidDataException("Gemini Live frame exceeded maximum allowed size."); }
            ms.Write(buffer, 0, result.Count);
        }
        while (!result.EndOfMessage);
        return ms.ToArray();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "sending upstream interrupt frame to Gemini Live")]
    private static partial void WarnInterruptSend(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "closing Gemini Live WebSocket")]
    private static partial void WarnClosingSocket(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "receiving Gemini Live server frame")]
    private static partial void WarnReceivingFrame(ILogger logger, Exception exception);
}
