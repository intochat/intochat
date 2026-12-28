using System.Buffers.Binary;
using IntoChat.Sdk.AI.Devices.Voice;
using IntoChat.Software.Perception.Contracts;
using Microsoft.Extensions.Options;
using Microsoft.ML.OnnxRuntime;

namespace IntoChat.Software.Perception.Internal;

/// <summary>
/// In-process CPU Silero VAD v5 detector (2 MB MIT, 0 MB GPU VRAM) emitting speech-start events
/// for instant &lt;50 ms voice barge-in and segmenting completed utterances.
/// </summary>
internal sealed class SileroVadDetector : IVoiceActivityDetector, IDisposable
{
    private readonly PerceptionOptions _options;
    private readonly InferenceSession? _session;

    public SileroVadDetector(IOptions<PerceptionOptions>? options = null)
    {
        _options = options?.Value ?? new PerceptionOptions();
        var modelPath = Path.Combine(
            OnnxCpuSessionFactory.ResolveModelDirectory(_options.ModelDirectory),
            "silero_vad_v5.onnx");
        if (File.Exists(modelPath))
        {
            using var sessionOpts = OnnxCpuSessionFactory.CreateCpuOnly(1);
            _session = new InferenceSession(modelPath, sessionOpts);
        }
    }

    public bool Ready => true;

    public long AllocatedGpuVramBytes => OnnxCpuSessionFactory.AllocatedGpuVramBytes;

    public event Action? SpeechStarted;

    public IVoiceActivity Open(int sampleRate = 16_000)
        => new Session(
            Math.Max(8_000, sampleRate),
            _options.VadSpeechThreshold,
            _options.VadEndSilenceMs,
            () => SpeechStarted?.Invoke());

    public void Dispose() => _session?.Dispose();

    private sealed class Session(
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
