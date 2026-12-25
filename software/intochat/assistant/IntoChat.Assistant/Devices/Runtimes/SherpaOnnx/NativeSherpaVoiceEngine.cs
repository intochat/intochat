using SherpaOnnx;

namespace IntoChat.Devices.Runtimes.SherpaOnnx;

public sealed class NativeSherpaVoiceEngine : ISherpaVoiceEngine
{
    public ISherpaTts CreateTts(string modelDirectory)
    {
        if (string.IsNullOrWhiteSpace(modelDirectory) || !Directory.Exists(modelDirectory))
        {
            throw new DirectoryNotFoundException($"SherpaOnnx TTS model directory not found: '{modelDirectory}'.");
        }

        var onnxModel = Directory.EnumerateFiles(modelDirectory, "*.onnx", SearchOption.TopDirectoryOnly).FirstOrDefault()
            ?? throw new FileNotFoundException($"No .onnx model file found in '{modelDirectory}'.");

        var tokens = Path.Combine(modelDirectory, "tokens.txt");
        if (!File.Exists(tokens))
        {
            throw new FileNotFoundException($"SherpaOnnx tokens.txt not found in '{modelDirectory}'.", tokens);
        }

        var config = new OfflineTtsConfig();
        config.Model.Vits.Model = onnxModel;
        config.Model.Vits.Tokens = tokens;

        var dataDir = Path.Combine(modelDirectory, "espeak-ng-data");
        if (Directory.Exists(dataDir))
        {
            config.Model.Vits.DataDir = dataDir;
        }

        var lexicon = Path.Combine(modelDirectory, "lexicon.txt");
        if (File.Exists(lexicon))
        {
            config.Model.Vits.Lexicon = lexicon;
        }

        config.Model.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        config.Model.Provider = "cpu";
        return new NativeSherpaTts(new OfflineTts(config));
    }

    public ISherpaVad CreateVad(string modelPath, int sampleRate)
    {
        if (string.IsNullOrWhiteSpace(modelPath) || !File.Exists(modelPath))
        {
            throw new FileNotFoundException($"SherpaOnnx VAD model file not found: '{modelPath}'.", modelPath);
        }

        var config = new VadModelConfig();
        config.SileroVad.Model = modelPath;
        config.SileroVad.Threshold = 0.5f;
        config.SileroVad.MinSilenceDuration = 0.5f;
        config.SileroVad.MinSpeechDuration = 0.25f;
        config.SileroVad.WindowSize = 512;
        config.SampleRate = sampleRate > 0 ? sampleRate : 16000;
        config.NumThreads = 1;
        config.Provider = "cpu";
        return new NativeSherpaVad(new VoiceActivityDetector(config, 30f), config.SampleRate, config.SileroVad.WindowSize);
    }

    private sealed class NativeSherpaTts(OfflineTts inner) : ISherpaTts
    {
        public int SampleRate => inner.SampleRate;

        public float[] Synthesize(string text, float speed, int speakerId, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var audio = inner.Generate(text, speed > 0f ? speed : 1.0f, speakerId);
            return audio?.Samples ?? [];
        }

        public void Dispose() => inner.Dispose();
    }

    private sealed class NativeSherpaVad(VoiceActivityDetector inner, int sampleRate, int windowSize) : ISherpaVad
    {
        public int SampleRate => sampleRate;

        public int WindowSize => windowSize;

        public void AcceptWaveform(float[] samples) => inner.AcceptWaveform(samples);

        public bool IsSpeechDetected() => inner.IsSpeechDetected();

        public bool IsEmpty() => inner.IsEmpty();

        public float[] PopSegment()
        {
            if (inner.IsEmpty())
            {
                return [];
            }

            var segment = inner.Front();
            inner.Pop();
            return segment.Samples ?? [];
        }

        public void Flush() => inner.Flush();

        public void Dispose() => inner.Dispose();
    }
}
