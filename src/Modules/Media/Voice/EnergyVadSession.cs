using IntoChat.OS.Modules.Devices.Voice;

namespace IntoChat.OS.Modules.AI.Voice;

internal sealed class EnergyVadSession(
    int sampleRate,
    double threshold,
    TimeSpan minSpeechDuration,
    TimeSpan silenceTailDuration,
    TimeSpan maxUtteranceDuration,
    TimeSpan preRollDuration) : IVoiceActivity
{
    private readonly int _minSpeechSamples = Math.Max(1, (int)(sampleRate * minSpeechDuration.TotalSeconds));
    private readonly int _silenceTailSamples = Math.Max(1, (int)(sampleRate * silenceTailDuration.TotalSeconds));
    private readonly int _maxUtteranceSamples = Math.Max(Math.Max(1, (int)(sampleRate * minSpeechDuration.TotalSeconds)), (int)(sampleRate * maxUtteranceDuration.TotalSeconds));
    private readonly int _preRollBytes = Math.Max(0, (int)(sampleRate * preRollDuration.TotalSeconds) * 2);
    private readonly List<byte> _preRoll = [];
    private readonly MemoryStream _utterance = new();

    private bool _inSpeech;
    private int _speechSamples;
    private int _silenceSamples;
    private int _utteranceSamples;
    private bool _disposed;

    public VoiceActivity Push(ReadOnlySpan<byte> pcm16)
    {
        if (_disposed || pcm16.Length < 2) { return new VoiceActivity(false, TimeSpan.Zero, []); }

        var frame = pcm16[..(pcm16.Length & ~1)];
        var sampleCount = frame.Length / 2;
        var isSpeech = EnergyVoiceActivityDetector.ComputeRms(frame) >= threshold;

        if (!_inSpeech)
        {
            if (!isSpeech) { AppendPreRoll(frame); return new VoiceActivity(false, TimeSpan.Zero, []); }
            return StartSpeech(frame, sampleCount);
        }

        _utterance.Write(frame);
        _utteranceSamples += sampleCount;
        if (isSpeech)
        {
            _speechSamples += sampleCount;
            _silenceSamples = 0;
            return _utteranceSamples >= _maxUtteranceSamples ? CompleteUtterance() : new VoiceActivity(true, SamplesToDuration(_speechSamples), []);
        }

        _silenceSamples += sampleCount;
        return _silenceSamples >= _silenceTailSamples || _utteranceSamples >= _maxUtteranceSamples
            ? CompleteUtterance()
            : new VoiceActivity(true, SamplesToDuration(_speechSamples), []);
    }

    private VoiceActivity StartSpeech(ReadOnlySpan<byte> frame, int sampleCount)
    {
        _inSpeech = true;
        _speechSamples = sampleCount;
        _silenceSamples = 0;
        _utteranceSamples = sampleCount;
        _utterance.SetLength(0);

        if (_preRoll.Count > 0)
        {
            var pre = _preRoll.ToArray();
            _utterance.Write(pre, 0, pre.Length);
            _utteranceSamples += pre.Length / 2;
            _preRoll.Clear();
        }

        _utterance.Write(frame);
        return new VoiceActivity(true, SamplesToDuration(_speechSamples), []);
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _preRoll.Clear();
        _utterance.Dispose();
    }

    private VoiceActivity CompleteUtterance()
    {
        ReadOnlyMemory<byte>[] ended = _speechSamples >= _minSpeechSamples && _utterance.Length > 0 ? [_utterance.ToArray()] : [];
        _inSpeech = false;
        _speechSamples = 0;
        _silenceSamples = 0;
        _utteranceSamples = 0;
        _utterance.SetLength(0);
        _preRoll.Clear();
        return new VoiceActivity(false, TimeSpan.Zero, ended);
    }

    private void AppendPreRoll(ReadOnlySpan<byte> frame)
    {
        if (_preRollBytes <= 0) { return; }
        if (frame.Length >= _preRollBytes) { _preRoll.Clear(); _preRoll.AddRange(frame[^_preRollBytes..]); return; }
        var overflow = _preRoll.Count + frame.Length - _preRollBytes;
        if (overflow > 0) { _preRoll.RemoveRange(0, overflow); }
        _preRoll.AddRange(frame);
    }

    private TimeSpan SamplesToDuration(int samples) => TimeSpan.FromSeconds((double)samples / sampleRate);
}
