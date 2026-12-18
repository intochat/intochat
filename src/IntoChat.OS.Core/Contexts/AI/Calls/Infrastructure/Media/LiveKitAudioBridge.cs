using IntoChat.OS.Modules.Devices.Voice;
using LiveKit.Rtc;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

/// <summary>
/// Outbound audio sink seam so <see cref="RealtimeVoiceTurnEngine"/> stays decoupled from LiveKit.Rtc.
/// </summary>
internal interface ICallAudioOutput
{
    Task PublishPcmAsync(byte[] pcm16, CancellationToken ct);
    void ClearQueue();
}

/// <summary>
/// Manages LiveKit media I/O for the in-process assistant participant:
/// - Outbound buffered <see cref="AudioSource"/> (queueSizeMs &gt; 0 so arbitrary AI PCM chunks are paced into 10ms WebRTC frames).
/// - Inbound remote audio/video track pumps into <see cref="IRealtimeClientSession"/>.
/// </summary>
internal sealed class LiveKitAudioBridge : ICallAudioOutput, IDisposable
{
    /// <summary>
    /// LiveKit buffered queue duration in milliseconds.
    /// Kept tight (200ms vs prior 1,000ms) so barge-in cuts buffered PCM almost immediately while still pacing bursty AI chunks into 10ms WebRTC frames.
    /// </summary>
    internal const int DefaultQueueSizeMs = 200;
    internal static readonly TimeSpan DefaultBargeInDuration = TimeSpan.FromMilliseconds(110);
    private static readonly TimeSpan VideoSampleInterval = TimeSpan.FromSeconds(1);

    private const int SpeechEnergyThreshold = 320;
    private readonly AudioSource _audioSource;
    private readonly LocalAudioTrack _localAudioTrack;
    private readonly int _outputSampleRate;
    private readonly TimeProvider _clock;
    private readonly ILogger _logger;

    private LiveKitAudioBridge(
        AudioSource audioSource,
        LocalAudioTrack localAudioTrack,
        int outputSampleRate,
        TimeProvider clock,
        ILogger logger)
    {
        _audioSource = audioSource;
        _localAudioTrack = localAudioTrack;
        _outputSampleRate = outputSampleRate;
        _clock = clock;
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
        var source = new AudioSource(outputSampleRate, numChannels: 1, queueSizeMs: queueSizeMs);
        var track = LocalAudioTrack.Create(trackName, source);
        try
        {
            if (room.LocalParticipant is { } localParticipant)
            {
                await localParticipant.PublishTrackAsync(track, new TrackPublishOptions(), ct).ConfigureAwait(false);
            }

            return new LiveKitAudioBridge(source, track, outputSampleRate, clock, logger);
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
        if (pcm16.Length < 2)
        {
            return;
        }

        var samplesPerChannel = pcm16.Length / 2;
        var frame = new AudioFrame(pcm16, _outputSampleRate, numChannels: 1, samplesPerChannel: samplesPerChannel);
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

                if (voiceActivity is not null && onBargeInAsync is not null)
                {
                    if (CheckVadBargeIn(voiceActivity, bytes, threshold, ref bargeInTriggered))
                    {
                        await onBargeInAsync().ConfigureAwait(false);
                    }
                }

                if (onPcmFrameAsync is not null)
                {
                    await onPcmFrameAsync(bytes).ConfigureAwait(false);
                }

                if (session is not null && (shouldForwardToRealtime?.Invoke() ?? true))
                {
                    await session.SendAsync(
                        new InputAudioBufferAppendRealtimeClientMessage(new DataContent(bytes, "audio/pcm")),
                        ct).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogDebug("LiveKit audio stream pump cancelled.");
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "LiveKit audio stream pump ended.");
        }
    }

    internal static bool CheckVadBargeIn(
        IVoiceActivity voiceActivity,
        ReadOnlySpan<byte> pcm16Le,
        TimeSpan threshold,
        ref bool bargeInTriggered)
    {
        var va = voiceActivity.Push(pcm16Le);
        if (va.Speaking && va.SpeakingFor >= threshold)
        {
            if (!bargeInTriggered)
            {
                bargeInTriggered = true;
                return true;
            }

            return false;
        }

        if (!va.Speaking)
        {
            bargeInTriggered = false;
        }

        return false;
    }

    internal static bool HasSpeechEnergy(ReadOnlySpan<byte> pcm16Le)
    {
        if (pcm16Le.Length < 4) { return false; }
        long sumAbs = 0;
        var sampleCount = 0;
        for (var i = 0; i + 1 < pcm16Le.Length; i += 4)
        {
            short sample = (short)(pcm16Le[i] | (pcm16Le[i + 1] << 8));
            sumAbs += sample == short.MinValue ? short.MaxValue : Math.Abs(sample);
            sampleCount++;
        }
        return sampleCount > 0 && (sumAbs / sampleCount) >= SpeechEnergyThreshold;
    }

    public async Task PumpRemoteVideoAsync(
        RemoteVideoTrack track,
        IVideoFrameEncoder encoder,
        IRealtimeClientSession session,
        CancellationToken ct)
    {
        var lastSentAt = long.MinValue;
        try
        {
            await using var stream = VideoStream.FromTrack(track, format: LiveKit.Proto.VideoBufferType.Rgba, capacity: 2);
            await foreach (var frameEvent in stream.WithCancellation(ct).ConfigureAwait(false))
            {
                var now = _clock.GetTimestamp();
                if (lastSentAt != long.MinValue && _clock.GetElapsedTime(lastSentAt) < VideoSampleInterval)
                {
                    continue;
                }

                var frame = frameEvent.Frame;
                var jpeg = encoder.EncodeRgbaToJpeg(frame.Data, frame.Width, frame.Height);
                if (jpeg is not { Length: > 0 })
                {
                    continue;
                }

                lastSentAt = now;
                await session.SendAsync(
                    new CreateConversationItemRealtimeClientMessage(
                        new RealtimeConversationItem([new DataContent(jpeg, "image/jpeg")])),
                    ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogDebug("LiveKit video stream pump cancelled.");
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "LiveKit video stream pump ended.");
        }
    }

    public void Dispose()
    {
        _localAudioTrack.Dispose();
        _audioSource.Dispose();
    }
}
