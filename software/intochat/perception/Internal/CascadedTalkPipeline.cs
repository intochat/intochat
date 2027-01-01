using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Devices.Voice;
using IntoChat.Sdk.AI.Voice;
using IntoChat.Telemetry;
using Microsoft.Extensions.AI;

namespace IntoChat.Software.Perception.Internal;

internal sealed class OwnerVoicePreemptionTracker : IOwnerVoicePreemptionHook
{
    private readonly ConcurrentDictionary<string, int> _activeSessions = new(StringComparer.Ordinal);

    public int ActiveCount => _activeSessions.Count;

    public IDisposable BeginSession(string sessionId)
    {
        var key = string.IsNullOrWhiteSpace(sessionId) ? "default" : sessionId.Trim();
        _activeSessions.AddOrUpdate(key, 1, static (_, c) => c + 1);
        return new SessionLease(this, key);
    }

    public void RenewSession(string sessionId)
    {
        var key = string.IsNullOrWhiteSpace(sessionId) ? "default" : sessionId.Trim();
        _activeSessions.TryAdd(key, 1);
    }

    private void EndSession(string key) => _activeSessions.TryRemove(key, out _);

    private sealed class SessionLease(OwnerVoicePreemptionTracker owner, string key) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                owner.EndSession(key);
            }
        }
    }
}

/// <summary>
/// Full-duplex cascaded voice pipeline (<c>Silero VAD -&gt; Moonshine/Parakeet STT -&gt; Sentence-Streamed LLM -&gt; Kokoro TTS</c>)
/// with instant &lt;50 ms barge-in cancellation via <see cref="CancellationTokenSource"/>.
/// </summary>
internal sealed class CascadedTalkPipeline(
    SileroVadDetector vad,
    ISpeechToTextClient stt,
    KokoroSherpaTtsProvider tts,
    IOwnerVoicePreemptionHook preemptionHook)
{
    private readonly Lock _gate = new();
    private CancellationTokenSource? _activeTtsCts;
    private bool _isSpeaking;
    private bool _isCapturingNewUtterance;

    public bool IsSpeaking { get { lock (_gate) { return _isSpeaking; } } }
    public bool IsCapturingNewUtterance { get { lock (_gate) { return _isCapturingNewUtterance; } } }

    public VoiceSessionHandle OpenSession(VoiceSessionConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        preemptionHook.RenewSession(config.SessionId);
        return new VoiceSessionHandle(config.SessionId, "cascaded-local", Ready: vad.Ready);
    }

    public async Task<int> StreamSpeakSentencesAsync(
        IAsyncEnumerable<string> textDeltas,
        Func<AudioChunk, CancellationToken, ValueTask> onAudioChunk,
        TtsOptions? ttsOptions = null,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var recordedFirstAudio = false;
        var chunksEmitted = 0;

        using var turnCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lock (_gate)
        {
            _activeTtsCts = turnCts;
            _isSpeaking = true;
            _isCapturingNewUtterance = false;
        }

        try
        {
            var sentenceBuffer = new StringBuilder();
            await foreach (var delta in textDeltas.WithCancellation(turnCts.Token))
            {
                if (string.IsNullOrEmpty(delta))
                {
                    continue;
                }

                sentenceBuffer.Append(delta);
                foreach (var sentence in DrainCompleteSentences(sentenceBuffer))
                {
                    await foreach (var chunk in tts.StreamPcm16Async(sentence, ttsOptions, turnCts.Token))
                    {
                        if (!recordedFirstAudio)
                        {
                            recordedFirstAudio = true;
                            IntoChatTelemetry.VoiceEosToFirstAudioMs.Record(sw.Elapsed.TotalMilliseconds);
                        }

                        await onAudioChunk(chunk, turnCts.Token);
                        chunksEmitted++;
                    }
                }
            }

            var remaining = sentenceBuffer.ToString().Trim();
            if (remaining.Length > 0)
            {
                await foreach (var chunk in tts.StreamPcm16Async(remaining, ttsOptions, turnCts.Token))
                {
                    if (!recordedFirstAudio)
                    {
                        recordedFirstAudio = true;
                        IntoChatTelemetry.VoiceEosToFirstAudioMs.Record(sw.Elapsed.TotalMilliseconds);
                    }

                    await onAudioChunk(chunk, turnCts.Token);
                    chunksEmitted++;
                }
            }

            return chunksEmitted;
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_activeTtsCts, turnCts))
                {
                    _activeTtsCts = null;
                }

                _isSpeaking = false;
            }
        }
    }

    public VoiceActivity PushUserAudioForBargeIn(IVoiceActivity vadSession, ReadOnlySpan<byte> pcm16)
    {
        var activity = vadSession.Push(pcm16);
        if (activity.Speaking)
        {
            TriggerBargeIn();
        }

        return activity;
    }

    public void TriggerBargeIn()
    {
        CancellationTokenSource? toCancel;
        lock (_gate)
        {
            toCancel = _activeTtsCts;
            _activeTtsCts = null;
            _isSpeaking = false;
            _isCapturingNewUtterance = true;
        }

        try
        {
            toCancel?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public async Task<string> TranscribeUtteranceAsync(ReadOnlyMemory<byte> pcm16, SttOptions? options = null, CancellationToken ct = default)
    {
        using var stream = new MemoryStream(pcm16.ToArray(), writable: false);
        var response = await stt.GetTextAsync(stream, options is null ? null : new SpeechToTextOptions { SpeechLanguage = options.Language }, ct);
        return response.Text ?? string.Empty;
    }

    internal static List<string> DrainCompleteSentences(StringBuilder buffer)
    {
        var results = new List<string>();
        var text = buffer.ToString();
        var start = 0;

        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch is '.' or '?' or '!' or '\n')
            {
                var segment = text[start..(i + 1)].Trim();
                if (segment.Length > 0)
                {
                    results.Add(segment);
                }

                start = i + 1;
            }
        }

        if (start > 0)
        {
            buffer.Remove(0, start);
        }

        return results;
    }
}
