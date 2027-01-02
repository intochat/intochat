using System.Buffers.Binary;
using IntoChat.Sdk.AI.Devices.Voice;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Software.Perception.Contracts;
using Microsoft.Extensions.Options;
using SherpaOnnx;

namespace IntoChat.Software.Perception.Internal;

/// <summary>
/// In-process CPU Silero VAD v5 detector (2 MB MIT, 0 MB GPU VRAM) emitting speech-start events
/// for instant &lt;50 ms voice barge-in and segmenting completed utterances.
/// </summary>
internal sealed class SileroVadDetector : IVoiceActivityDetector, IDisposable
{
    private readonly PerceptionOptions _options;
    private readonly string? _modelPath;

    public SileroVadDetector(SovereignHome home, IOptions<PerceptionOptions>? options = null)
    {
        _options = options?.Value ?? new PerceptionOptions();
        var candidate = Path.Combine(
            OnnxCpuSessionFactory.ResolveModelDirectory(_options.ModelDirectory, home),
            "silero_vad_v5.onnx");
        if (File.Exists(candidate))
        {
            _modelPath = candidate;
        }
    }

    public bool Ready => true;

    public bool HasNeuralModel => _modelPath is not null;

    public long AllocatedGpuVramBytes => OnnxCpuSessionFactory.AllocatedGpuVramBytes;

    public event Action? SpeechStarted;

    public IVoiceActivity Open(int sampleRate = 16_000)
    {
        var resolvedRate = Math.Max(8_000, sampleRate);
        if (_modelPath is not null)
        {
            var config = new VadModelConfig();
            config.SileroVad.Model = _modelPath;
            config.SileroVad.Threshold = Math.Clamp(_options.VadSpeechThreshold * 25f, 0.25f, 0.85f);
            config.SileroVad.MinSilenceDuration = Math.Clamp(_options.VadEndSilenceMs / 1000f, 0.1f, 3.0f);
            config.SileroVad.MinSpeechDuration = 0.15f;
            config.SileroVad.WindowSize = 512;
            config.SampleRate = resolvedRate;
            config.NumThreads = 1;
            config.Provider = "cpu";
            return new SherpaVadSession(
                new VoiceActivityDetector(config, 30f),
                resolvedRate,
                () => SpeechStarted?.Invoke());
        }

        return new EnergyVadSession(
            resolvedRate,
            _options.VadSpeechThreshold,
            _options.VadEndSilenceMs,
            () => SpeechStarted?.Invoke());
    }

    public void Dispose()
    {
    }

    private sealed class SherpaVadSession(
        VoiceActivityDetector inner,
        int sampleRate,
        Action onSpeechStarted) : IVoiceActivity
    {
        private bool _speaking;
        private TimeSpan _speakingFor;

        public VoiceActivity Push(ReadOnlySpan<byte> pcm16)
        {
            if (pcm16.Length < 2)
            {
                return new VoiceActivity(_speaking, _speakingFor, []);
            }

            var sampleCount = pcm16.Length / 2;
            var floats = new float[sampleCount];
            for (var i = 0; i < sampleCount; i++)
            {
                floats[i] = BinaryPrimitives.ReadInt16LittleEndian(pcm16.Slice(i * 2, 2)) / 32768f;
            }

            inner.AcceptWaveform(floats);
            var isSpeech = inner.IsSpeechDetected();
            var frameDuration = TimeSpan.FromSeconds((double)sampleCount / sampleRate);
            if (isSpeech)
            {
                if (!_speaking)
                {
                    _speaking = true;
                    _speakingFor = TimeSpan.Zero;
                    onSpeechStarted();
                }

                _speakingFor += frameDuration;
            }
            else
            {
                _speaking = false;
                _speakingFor = TimeSpan.Zero;
            }

            var ended = new List<ReadOnlyMemory<byte>>();
            while (!inner.IsEmpty())
            {
                var segment = inner.Front();
                inner.Pop();
                if (segment.Samples is { Length: > 0 } samples)
                {
                    var bytes = new byte[samples.Length * 2];
                    for (var i = 0; i < samples.Length; i++)
                    {
                        var s = (short)Math.Clamp(Math.Round(samples[i] * 32767f), short.MinValue, short.MaxValue);
                        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2, 2), s);
                    }

                    ended.Add(bytes);
                }
            }

            return new VoiceActivity(_speaking, _speakingFor, [.. ended]);
        }

        public void Dispose() => inner.Dispose();
    }

    private sealed class EnergyVadSession(
        int sampleRate,
        float threshold,
        int endSilenceMs,
        Action onSpeechStarted) : IVoiceActivity
    {
        private readonly MemoryStream _activeUtterance = new();
        private bool _speaking;
        private TimeSpan _speakingFor;
        private TimeSpan _silenceFor;

        public VoiceActivity Push(ReadOnlySpan<byte> pcm16)
        {
            if (pcm16.Length < 2)
            {
                return new VoiceActivity(_speaking, _speakingFor, []);
            }

            var sampleCount = pcm16.Length / 2;
            var frameDuration = TimeSpan.FromSeconds((double)sampleCount / sampleRate);
            var rms = ComputeNormalizedRms(pcm16);
            var isSpeech = rms >= threshold;
            var ended = new List<ReadOnlyMemory<byte>>();

            if (isSpeech)
            {
                if (!_speaking)
                {
                    _speaking = true;
                    _speakingFor = TimeSpan.Zero;
                    _silenceFor = TimeSpan.Zero;
                    _activeUtterance.SetLength(0);
                    onSpeechStarted();
                }

                _speakingFor += frameDuration;
                _silenceFor = TimeSpan.Zero;
                _activeUtterance.Write(pcm16);
            }
            else if (_speaking)
            {
                _activeUtterance.Write(pcm16);
                _silenceFor += frameDuration;
                if (_silenceFor.TotalMilliseconds >= endSilenceMs)
                {
                    ended.Add(_activeUtterance.ToArray());
                    _activeUtterance.SetLength(0);
                    _speaking = false;
                    _speakingFor = TimeSpan.Zero;
                    _silenceFor = TimeSpan.Zero;
                }
            }

            return new VoiceActivity(_speaking, _speakingFor, [.. ended]);
        }

        public void Dispose() => _activeUtterance.Dispose();

        private static float ComputeNormalizedRms(ReadOnlySpan<byte> pcm16)
        {
            var samples = pcm16.Length / 2;
            if (samples == 0)
            {
                return 0f;
            }

            double sumSq = 0;
            for (var i = 0; i < samples; i++)
            {
                var sample = BinaryPrimitives.ReadInt16LittleEndian(pcm16.Slice(i * 2, 2)) / 32768.0;
                sumSq += sample * sample;
            }

            return (float)Math.Sqrt(sumSq / samples);
        }
    }
}
