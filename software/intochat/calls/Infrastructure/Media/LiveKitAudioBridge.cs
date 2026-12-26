using IntoChat.Sdk.AI.Devices.Voice;
using LiveKit.Rtc;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Calls.Infrastructure.Media;

internal interface ICallAudioOutput
{
    Task PublishPcmAsync(byte[] pcm16, CancellationToken ct);
    void ClearQueue();
}

internal sealed class LiveKitAudioBridge : ICallAudioOutput, IDisposable
{
    internal const int DefaultQueueSizeMs = 200;
    internal static readonly TimeSpan DefaultBargeInDuration = TimeSpan.FromMilliseconds(110);
    private const int SpeechEnergyThreshold = 320;

    private readonly AudioSource _audioSource;
    private readonly LocalAudioTrack _localAudioTrack;
    private readonly int _outputSampleRate;
    private readonly ILogger _logger;

    private LiveKitAudioBridge(
        AudioSource audioSource,
        LocalAudioTrack localAudioTrack,
        int outputSampleRate,
        ILogger logger)
    {
        _audioSource = audioSource;
        _localAudioTrack = localAudioTrack;
        _outputSampleRate = outputSampleRate;
        _logger = logger;
    }

    public static async Task<LiveKitAudioBridge> CreateAndPublishAsync(
        Room room,
        string trackName,
        int outputSampleRate,
        TimeProvider clock,
        ILogger logger,
        int queueSizeMs = DefaultQueueSizeMs,
        CancellationToken ct = default)
    {
        _ = clock;
        var source = new AudioSource(outputSampleRate, numChannels: 1, queueSizeMs: queueSizeMs);
        var track = LocalAudioTrack.Create(trackName, source);
        try
        {
            if (room.LocalParticipant is { } localParticipant)
            {
                await localParticipant.PublishTrackAsync(track, new TrackPublishOptions(), ct).ConfigureAwait(false);
            }

            return new LiveKitAudioBridge(source, track, outputSampleRate, logger);
        }
        catch
        {
            track.Dispose();
            source.Dispose();
            throw;
        }
    }

    public async Task PublishPcmAsync(byte[] pcm16, CancellationToken ct)
    {
        if (pcm16.Length < 2) { return; }
        var frame = new AudioFrame(pcm16, _outputSampleRate, numChannels: 1, samplesPerChannel: pcm16.Length / 2);
        await _audioSource.CaptureFrameAsync(frame, ct).ConfigureAwait(false);
    }

    public void ClearQueue() => _audioSource.ClearQueue();

    public async Task PumpRemoteAudioAsync(
        RemoteAudioTrack track,
        int targetSampleRate,
        IRealtimeClientSession? session,
        CancellationToken ct,
        Func<byte[], Task>? onPcmFrameAsync = null,
        Func<bool>? shouldForwardToRealtime = null,
        IVoiceActivity? voiceActivity = null,
        Func<Task>? onBargeInAsync = null,
        TimeSpan? bargeInDuration = null)
    {
        var threshold = bargeInDuration ?? DefaultBargeInDuration;
        var bargeInTriggered = false;
        try
        {
            await using var stream = AudioStream.FromTrack(track, (uint)targetSampleRate, numChannels: 1);
            await foreach (var frameEvent in stream.WithCancellation(ct).ConfigureAwait(false))
            {
                var bytes = frameEvent.Frame.DataBytes;
                if (bytes.Length == 0) { continue; }
                await ProcessFrameAsync(bytes, session, onPcmFrameAsync, shouldForwardToRealtime, voiceActivity, onBargeInAsync, threshold, b => bargeInTriggered = b, bargeInTriggered, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { _logger.LogDebug("LiveKit audio stream pump cancelled."); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException or TimeoutException or System.Net.WebSockets.WebSocketException) { _logger.LogDebug(ex, "LiveKit audio stream pump ended."); }
    }

    private static async Task ProcessFrameAsync(
        byte[] bytes,
        IRealtimeClientSession? session,
        Func<byte[], Task>? onPcmFrameAsync,
        Func<bool>? shouldForwardToRealtime,
        IVoiceActivity? voiceActivity,
        Func<Task>? onBargeInAsync,
        TimeSpan threshold,
        Action<bool> setBargeIn,
        bool bargeInTriggered,
        CancellationToken ct)
    {
        if (voiceActivity is not null && onBargeInAsync is not null
            && CheckVadBargeIn(voiceActivity, bytes, threshold, ref bargeInTriggered))
        {
            setBargeIn(bargeInTriggered);
            await onBargeInAsync().ConfigureAwait(false);
        }
        else
        {
            setBargeIn(bargeInTriggered);
        }

        if (onPcmFrameAsync is not null) { await onPcmFrameAsync(bytes).ConfigureAwait(false); }
        if (session is not null && (shouldForwardToRealtime?.Invoke() ?? true))
        {
            await session.SendAsync(new InputAudioBufferAppendRealtimeClientMessage(new DataContent(bytes, "audio/pcm")), ct).ConfigureAwait(false);
        }
    }

    internal static bool CheckVadBargeIn(
        IVoiceActivity voiceActivity, ReadOnlySpan<byte> pcm16Le, TimeSpan threshold, ref bool bargeInTriggered)
    {
        var va = voiceActivity.Push(pcm16Le);
        if (va.Speaking && va.SpeakingFor >= threshold)
        {
            if (!bargeInTriggered) { bargeInTriggered = true; return true; }
            return false;
        }

        if (!va.Speaking) { bargeInTriggered = false; }
        return false;
    }

    internal static bool HasSpeechEnergy(ReadOnlySpan<byte> pcm16Le)
    {
        if (pcm16Le.Length < 4) { return false; }
        long sumAbs = 0;
        var sampleCount = 0;
        for (var i = 0; i + 1 < pcm16Le.Length; i += 4)
        {
            var sample = (short)(pcm16Le[i] | (pcm16Le[i + 1] << 8));
            sumAbs += sample == short.MinValue ? short.MaxValue : Math.Abs(sample);
            sampleCount++;
        }

        return sampleCount > 0 && (sumAbs / sampleCount) >= SpeechEnergyThreshold;
    }

    public void Dispose()
    {
        _localAudioTrack.Dispose();
        _audioSource.Dispose();
    }
}
