using IntoChat.Software.Calls.Infrastructure.Wire;
using IntoChat.Software.Calls.Infrastructure.Media;
using IntoChat.Software.Calls.Infrastructure.Voice;
using System.Threading.Channels;
using IntoChat.Software.Calls.Domain;
using IntoChat.Sdk.AI.Voice;
using LiveKit.Rtc;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Calls.Infrastructure;

internal sealed class LiveKitAudioEgressPipeline : ICallAudioOutput, ICallEventSink, IAsyncDisposable
{
    private const int OutboundChannelCapacity = 64;

    private readonly LiveKitAudioBridge _bridge;
    private readonly Room _room;
    private readonly string _eventTopic;
    private readonly ILogger _logger;
    private readonly Channel<(byte[] Pcm, long Generation)> _outbound;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _pumpTask;
    private long _generation;
    private int _turnEpoch;

    public LiveKitAudioEgressPipeline(LiveKitAudioBridge bridge, Room room, string eventTopic, ILogger logger)
    {
        _bridge = bridge;
        _room = room;
        _eventTopic = eventTopic;
        _logger = logger;
        _outbound = Channel.CreateBounded<(byte[], long)>(new BoundedChannelOptions(OutboundChannelCapacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
        });
        _pumpTask = Task.Run(PumpOutboundAsync);
    }

    public async Task PublishPcmAsync(byte[] pcm16, CancellationToken ct)
    {
        if (pcm16.Length < 2) { return; }
        var gen = Volatile.Read(ref _generation);
        await _outbound.Writer.WriteAsync((pcm16, gen), ct).ConfigureAwait(false);
    }

    public void ClearQueue()
    {
        Interlocked.Increment(ref _generation);
        while (_outbound.Reader.TryRead(out _)) { }
        _bridge.ClearQueue();
    }

    public Task PublishStateAsync(string state, CancellationToken ct)
    {
        var json = string.Equals(state, "speaking", StringComparison.Ordinal)
            ? CallDataChannelCodec.EncodeStateJson(state, Interlocked.Increment(ref _turnEpoch))
            : CallDataChannelCodec.EncodeStateJson(state);
        return PublishJsonAsync(json, ct);
    }

    public Task PublishToolAsync(string callId, string name, string status, string? label, CancellationToken ct)
        => PublishJsonAsync(CallDataChannelCodec.EncodeToolJson(callId, name, status, label), ct);

    public Task PublishErrorAsync(string message, CancellationToken ct)
        => PublishJsonAsync(CallDataChannelCodec.EncodeErrorJson(message), ct);

    public Task PublishCapabilitiesAsync(bool answer, bool captions, string? answerReason, CancellationToken ct)
        => PublishJsonAsync(CallDataChannelCodec.EncodeCapabilitiesJson(answer, captions, answerReason), ct);

    public static Task ForwardTalkEventAsync(ICallEventSink sink, TalkEvent talkEvent, CancellationToken ct)
        => talkEvent switch
        {
            TalkTool tool => sink.PublishToolAsync(tool.CallId, tool.Name, tool.Status, tool.Label, ct),
            TalkState state => sink.PublishStateAsync(state.State, ct),
            TalkError err => sink.PublishErrorAsync(err.Message, ct),
            _ => Task.CompletedTask,
        };

    public static void HandleControlPacket(
        DataReceivedEventArgs ev, string controlTopic, CallSession call, ConversationFloor floor,
        CascadedBrainResponder? cascaded, RealtimeVoiceTurnEngine? turnEngine, ICallAudioOutput? audioOutput,
        TalkToolDispatcher? tools, IRealtimeClientSession? realtimeSession, ICallEventSink eventSink, ILogger logger, CancellationToken ct)
    {
        if ((turnEngine is null && cascaded is null) || !string.Equals(ev.Topic, controlTopic, StringComparison.Ordinal)
            || !CallDataChannelCodec.TryDecodeControl(ev.Data, out var cmd))
        {
            return;
        }

        if (cmd.Kind == CallControlCommandKind.Interrupt)
        {
            cascaded?.Interrupt();
            _ = turnEngine is not null ? turnEngine.InterruptAndNotifyAsync(ct) : eventSink.PublishStateAsync("listening", ct);
            return;
        }

        if (cmd.Kind == CallControlCommandKind.PushToAsk)
        {
            HandlePushToAsk(cmd.Active, call, floor, cascaded, turnEngine, audioOutput, tools, realtimeSession, logger, ct);
        }
    }

    private static void HandlePushToAsk(
        bool active, CallSession call, ConversationFloor floor, CascadedBrainResponder? cascaded,
        RealtimeVoiceTurnEngine? turnEngine, ICallAudioOutput? audioOutput, TalkToolDispatcher? tools,
        IRealtimeClientSession? realtimeSession, ILogger logger, CancellationToken ct)
    {
        floor.Ask(active, out var interrupted);
        if (active)
        {
            cascaded?.Interrupt();
            audioOutput?.ClearQueue();
            tools?.CancelActive();
            if (turnEngine is not null && interrupted is not null) { _ = turnEngine.InterruptAndNotifyAsync(ct); }
        }
        else if (realtimeSession is not null && call.Audience is CallAudience.SoloOwner)
        {
            _ = VoiceRealtimeSessionCommands.SendCreateResponseSafeAsync(realtimeSession, logger, ct);
        }
    }

    private async Task PumpOutboundAsync()
    {
        try
        {
            await foreach (var (pcm, gen) in _outbound.Reader.ReadAllAsync(_cts.Token).ConfigureAwait(false))
            {
                if (gen != Volatile.Read(ref _generation)) { continue; }
                await _bridge.PublishPcmAsync(pcm, _cts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException or TimeoutException) { _logger.LogDebug(ex, "LiveKit outbound audio pump stopped."); }
    }

    private async Task PublishJsonAsync(string json, CancellationToken ct)
    {
        if (!_room.IsConnected || _room.LocalParticipant is not { } local) { return; }
        try
        {
            var bytes = CallDataChannelCodec.ToUtf8Bytes(json);
            await local.PublishDataAsync(bytes, new DataPublishOptions { Reliable = true, Topic = _eventTopic }).WaitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Failed to publish LiveKit call event DataPacket.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        _outbound.Writer.TryComplete();
        await _cts.CancelAsync().ConfigureAwait(false);
        try { await _pumpTask.ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        finally
        {
            _cts.Dispose();
            _bridge.Dispose();
        }
    }
}

internal sealed class RoomDataChannelEventSink(Room room, string eventTopic, ILogger logger) : ICallEventSink
{
    private int _turnEpoch;

    public Task PublishStateAsync(string state, CancellationToken ct)
    {
        var json = string.Equals(state, "speaking", StringComparison.Ordinal)
            ? CallDataChannelCodec.EncodeStateJson(state, Interlocked.Increment(ref _turnEpoch))
            : CallDataChannelCodec.EncodeStateJson(state);
        return PublishJsonAsync(json, ct);
    }

    public Task PublishToolAsync(string callId, string name, string status, string? label, CancellationToken ct)
        => PublishJsonAsync(CallDataChannelCodec.EncodeToolJson(callId, name, status, label), ct);

    public Task PublishErrorAsync(string message, CancellationToken ct)
        => PublishJsonAsync(CallDataChannelCodec.EncodeErrorJson(message), ct);

    public Task PublishCapabilitiesAsync(bool answer, bool captions, string? answerReason, CancellationToken ct)
        => PublishJsonAsync(CallDataChannelCodec.EncodeCapabilitiesJson(answer, captions, answerReason), ct);

    private async Task PublishJsonAsync(string json, CancellationToken ct)
    {
        if (!room.IsConnected || room.LocalParticipant is not { } local) { return; }
        try
        {
            var bytes = CallDataChannelCodec.ToUtf8Bytes(json);
            await local.PublishDataAsync(bytes, new DataPublishOptions { Reliable = true, Topic = eventTopic }).WaitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Failed to publish LiveKit call event DataPacket.");
        }
    }
}
