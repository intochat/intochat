using System.Buffers.Binary;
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
/// Attributes every spoken utterance to the exact participant (<paramref name="participantName"/>)
/// and emits live interim hypotheses while the person is still talking, then the final line.
/// </summary>
internal sealed class ParticipantSpeechTranscriber(
    string brainId,
    string participantIdentity,
    string participantName,
    int sampleRate,
    IVoiceClients voiceClients,
    CallRecord callRecord,
    ILogger logger,
    Func<ParticipantUtterance, CancellationToken, Task>? onUtteranceAsync = null)
{
    private const int SilenceTailFrames = 35; // ~350ms of 10ms frames after speech ends
    private const int MinSpeechBytes = 9_600; // ~200ms at 24kHz PCM16 mono
    private const int MaxSpeechBytes = 24_000 * 2 * 18; // ~18s max utterance chunk

    private readonly MemoryStream _buffer = new();
    private readonly int _interimEveryBytes = Math.Max(16_000, sampleRate * 2 * 6 / 5); // ~1.2s
    private int _silenceFrames;
    private bool _inSpeech;
    private bool _unavailableLogged;
    private string _turnId = string.Empty;
    private int _lastInterimBytes;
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
        if (_interimTask is { } pending)
        {
            try { await pending.ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Interim transcription drain failed for participant {Participant}.", participantIdentity);
            }

            _interimTask = null;
        }

        if (_buffer.Length < MinSpeechBytes)
        {
            _buffer.SetLength(0);
            DisposeClient();
            return;
        }

        var pcmBytes = _buffer.ToArray();
        _buffer.SetLength(0);
        var turnId = _turnId;
        _turnId = string.Empty;

        try
        {
            await TranscribeAsync(pcmBytes, turnId, isFinal: true, ct).ConfigureAwait(false);
        }
        finally
        {
            DisposeClient();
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
        _interimTask = TranscribeAsync(pcm, turnId, isFinal: false, ct);
    }

    private async Task TranscribeAsync(byte[] pcmBytes, string turnId, bool isFinal, CancellationToken ct)
    {
        if (!await EnsureClientAsync(ct).ConfigureAwait(false)) { return; }

        try
        {
            using var wavStream = BuildPcm16MonoWavStream(pcmBytes, sampleRate);
            var response = await _client!.GetTextAsync(wavStream, _options, ct).ConfigureAwait(false);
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
            logger.LogWarning(ex, "Per-participant live STT failed for participant {Participant}.", participantIdentity);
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
                logger.LogWarning(
                    "Call transcription is unavailable for brain {BrainId}: {Reason}",
                    brainId,
                    hear.Unavailable ?? "no speech-to-text model is ready.");
            }

            return false;
        }

        _client = hear.Client;
        _options = new SpeechToTextOptions { ModelId = hear.Model?.Value };
        return true;
    }

    private void DisposeClient()
    {
        _client?.Dispose();
        _client = null;
        _options = null;
    }

    internal static MemoryStream BuildPcm16MonoWavStream(byte[] pcm16Le, int sampleRate)
    {
        const short channels = 1;
        const short bitsPerSample = 16;
        var byteRate = sampleRate * channels * (bitsPerSample / 8);
        const short blockAlign = channels * (bitsPerSample / 8);
        var totalLength = 44 + pcm16Le.Length;
        var wav = new byte[totalLength];

        "RIFF"u8.CopyTo(wav.AsSpan(0, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4, 4), 36 + pcm16Le.Length);
        "WAVE"u8.CopyTo(wav.AsSpan(8, 4));
        "fmt "u8.CopyTo(wav.AsSpan(12, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16, 4), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20, 2), 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22, 2), channels);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24, 4), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28, 4), byteRate);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32, 2), blockAlign);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34, 2), bitsPerSample);
        "data"u8.CopyTo(wav.AsSpan(36, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40, 4), pcm16Le.Length);
        pcm16Le.CopyTo(wav.AsSpan(44));

        return new MemoryStream(wav, writable: false);
    }
}
