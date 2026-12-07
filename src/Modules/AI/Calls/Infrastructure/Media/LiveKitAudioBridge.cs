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
    private const double LocalBargeInRmsThreshold = 0.025;
    private const int MinBargeInConsecutiveFrames = 4; // ~80ms sustained human speech triggers instant server queue clear
    private static readonly TimeSpan VideoSampleInterval = TimeSpan.FromSeconds(1);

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
        IRealtimeClientSession session,
        CancellationToken ct,
        Func<bool>? isAssistantSpeaking = null,
        Func<Task>? onLocalBargeInAsync = null)
    {
        var speechStreak = 0;
        try
        {
            await using var stream = AudioStream.FromTrack(track, (uint)targetSampleRate, numChannels: 1);
            await foreach (var frameEvent in stream.WithCancellation(ct).ConfigureAwait(false))
            {
                var bytes = frameEvent.Frame.DataBytes;
                if (bytes.Length == 0) { continue; }

                // Fast in-process server barge-in (<80ms, zero cloud RTT wait):
                if (isAssistantSpeaking?.Invoke() == true && onLocalBargeInAsync is not null)
                {
                    if (IntoChat.OS.Modules.AI.Voice.EnergyVoiceActivityDetector.ComputeRms(bytes) >= LocalBargeInRmsThreshold)
                    {
                        if (++speechStreak >= MinBargeInConsecutiveFrames)
                        {
                            speechStreak = 0;
                            await onLocalBargeInAsync().ConfigureAwait(false);
                        }
                    }
                    else
                    {
                        speechStreak = 0;
                    }
                }
                else
                {
                    speechStreak = 0;
                }

                await session.SendAsync(
                    new InputAudioBufferAppendRealtimeClientMessage(new DataContent(bytes, "audio/pcm")),
                    ct).ConfigureAwait(false);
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
