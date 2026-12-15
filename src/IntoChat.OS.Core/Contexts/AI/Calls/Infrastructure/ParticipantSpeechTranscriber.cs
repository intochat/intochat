using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Voice;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

/// <summary>One utterance of a human track, interim or final, with a turn id stable across both.</summary>
internal sealed record ParticipantUtterance(
    string Speaker,
    string ParticipantId,
    string Text,
    string TurnId,
    bool IsFinal);

/// <summary>
/// Per-participant VAD speech segmenter + Speech-to-Text transcriber for LiveKit rooms.
/// Attributes every spoken utterance to the exact participant (<paramref name="participantName"/>),
/// pins ISO-639-1 <paramref name="speechLanguage"/> so short clips never hallucinate Spanish or Finnish,
/// and cancels stale in-flight interim STT requests immediately when an utterance ends.
/// </summary>
internal sealed class ParticipantSpeechTranscriber(
    string brainId,
    string participantIdentity,
    string participantName,
    int sampleRate,
    IVoiceClients voiceClients,
    CallRecord callRecord,
    ILogger logger,
    Func<ParticipantUtterance, CancellationToken, Task>? onUtteranceAsync = null,
    Func<string, Task>? onUnavailableAsync = null,
    string? speechLanguage = null)
{
    private const int SilenceTailFrames = 22; // ~220ms of 10ms frames after speech ends
    private const int MinSpeechBytes = 9_600; // ~200ms at 24kHz PCM16 mono
    private const int MaxSpeechBytes = 24_000 * 2 * 18; // ~18s max utterance chunk

    private readonly MemoryStream _buffer = new();
    private readonly int _interimEveryBytes = Math.Max(16_000, sampleRate * 2); // ~1.0s (sampleRate * 2 bytes/sec)
    private readonly string _resolvedLanguage = string.IsNullOrWhiteSpace(speechLanguage)
        ? VoiceLocalePolicy.DefaultEnglish.IsoCode
        : speechLanguage.Trim();

    private int _silenceFrames;
    private bool _inSpeech;
    private bool _unavailableLogged;
    private bool _failureNotified;
    private string _turnId = string.Empty;
    private int _lastInterimBytes;
    private CancellationTokenSource? _interimCts;
    private Task? _interimTask;
    private ISpeechToTextClient? _client;
    private SpeechToTextOptions? _options;

    private string Speaker => string.IsNullOrWhiteSpace(participantName) ? participantIdentity : participantName;

    public async Task ProcessFrameAsync(byte[] pcm16Le, CancellationToken ct)
    {
        if (pcm16Le.Length == 0) { return; }

        var hasSpeech = LiveKitAudioBridge.HasSpeechEnergy(pcm16Le);
        if (hasSpeech)
        {
            if (!_inSpeech)
            {
                _inSpeech = true;
                _turnId = $"stt-{Guid.NewGuid().ToString("N")[..12]}";
                _lastInterimBytes = 0;
                if (onUtteranceAsync is not null)
                {
                    await onUtteranceAsync(
                        new ParticipantUtterance(Speaker, participantIdentity, string.Empty, _turnId, IsFinal: false),
                        ct).ConfigureAwait(false);
                }
            }

            _silenceFrames = 0;
            _buffer.Write(pcm16Le, 0, pcm16Le.Length);
            if (_buffer.Length >= MaxSpeechBytes)
            {
                await FlushUtteranceAsync(ct).ConfigureAwait(false);
                return;
            }

            MaybeStartInterim((int)_buffer.Length, ct);
            return;
        }

        if (!_inSpeech)
        {
            return;
        }

        _silenceFrames++;
        _buffer.Write(pcm16Le, 0, pcm16Le.Length);
        if (_silenceFrames >= SilenceTailFrames)
        {
            await FlushUtteranceAsync(ct).ConfigureAwait(false);
        }
    }

    public async Task FlushUtteranceAsync(CancellationToken ct)
    {
        if (!_inSpeech)
        {
            _buffer.SetLength(0);
            return;
        }

        _inSpeech = false;
        _silenceFrames = 0;
        CancelPendingInterim();

        if (_buffer.Length < MinSpeechBytes)
        {
            _buffer.SetLength(0);
            return;
        }

        var pcmBytes = _buffer.ToArray();
        _buffer.SetLength(0);
        var turnId = _turnId;
        _turnId = string.Empty;

        await TranscribeAsync(pcmBytes, turnId, isFinal: true, ct).ConfigureAwait(false);
    }

    private void CancelPendingInterim()
    {
        var cts = _interimCts;
        _interimCts = null;
        _interimTask = null;
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
            cts.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void MaybeStartInterim(int bufferedBytes, CancellationToken ct)
    {
        if (_interimTask is { IsCompleted: false }) { return; }
        if (bufferedBytes - _lastInterimBytes < _interimEveryBytes) { return; }
        if (bufferedBytes < _interimEveryBytes) { return; }

        _lastInterimBytes = bufferedBytes;
        var pcm = _buffer.ToArray();
        var turnId = _turnId;
        CancelPendingInterim();
        var interimCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _interimCts = interimCts;
        _interimTask = TranscribeAsync(pcm, turnId, isFinal: false, interimCts.Token);
    }

    private async Task TranscribeAsync(byte[] pcmBytes, string turnId, bool isFinal, CancellationToken ct)
    {
        if (!await EnsureClientAsync(ct).ConfigureAwait(false)) { return; }

        try
        {
            using var wavStream = Pcm16Wav.Wrap(pcmBytes, sampleRate);
            var response = await _client!.GetTextAsync(wavStream, _options, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var text = response.Text?.Trim();
            if (string.IsNullOrWhiteSpace(text)) { return; }

            if (isFinal)
            {
                callRecord.HeardFrom(Speaker, text, participantIdentity);
            }

            if (onUtteranceAsync is not null)
            {
                await onUtteranceAsync(
                    new ParticipantUtterance(Speaker, participantIdentity, text, turnId, isFinal),
                    ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            DisposeClient();
            logger.LogWarning(ex, "Per-participant live STT failed for participant {Participant}.", participantIdentity);
            if (!_failureNotified)
            {
                _failureNotified = true;
                await NotifyUnavailableAsync($"speech-to-text failed: {ex.Message}").ConfigureAwait(false);
            }
        }
    }

    private async Task<bool> EnsureClientAsync(CancellationToken ct)
    {
        if (_client is not null) { return true; }

        var hear = await voiceClients.Hear(brainId, ct).ConfigureAwait(false);
        if (hear.Client is null)
        {
            if (!_unavailableLogged)
            {
                _unavailableLogged = true;
                var reason = hear.Unavailable ?? "no speech-to-text model is ready.";
                logger.LogWarning(
                    "Call transcription is unavailable for brain {BrainId}: {Reason}",
                    brainId,
                    reason);
                await NotifyUnavailableAsync(reason).ConfigureAwait(false);
            }

            return false;
        }

        _client = hear.Client;
        _options = new SpeechToTextOptions
        {
            ModelId = hear.Model?.Value,
            SpeechLanguage = _resolvedLanguage,
        };
        return true;
    }

    private async Task NotifyUnavailableAsync(string reason)
    {
        if (onUnavailableAsync is null) { return; }
        try
        {
            await onUnavailableAsync(reason).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Publishing the transcription-unavailable notice failed.");
        }
    }

    private void DisposeClient()
    {
        _client?.Dispose();
        _client = null;
        _options = null;
    }
}
