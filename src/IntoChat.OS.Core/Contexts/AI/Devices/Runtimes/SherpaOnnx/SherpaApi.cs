using System.Text.RegularExpressions;
using SherpaOnnx;

namespace IntoChat.OS.Modules.Devices.Runtimes.SherpaOnnx;

internal sealed partial class SherpaApi : ISherpaApi
{
    // In sherpa-onnx >= 2.0.0, Kokoro phonemizes English via lexicon-us-en.txt (DataDir/espeak-ng-data
    // is deprecated and ignored). Splitting camelCase identifiers (e.g. "IntoChat" -> "Into Chat")
    // avoids OOV word skipping on brand and symbol names.
    [GeneratedRegex(@"(?<=[a-z])(?=[A-Z])", RegexOptions.CultureInvariant)]
    private static partial Regex CamelCaseBoundary();

    public ISherpaTts CreateTts(string modelDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelDirectory);

        var config = new OfflineTtsConfig();
        config.Model.Kokoro.Model = Path.Combine(modelDirectory, SherpaModels.KokoroModelFileName);
        config.Model.Kokoro.Voices = Path.Combine(modelDirectory, "voices.bin");
        config.Model.Kokoro.Tokens = Path.Combine(modelDirectory, "tokens.txt");

        var lexicons = new List<string>();
        foreach (var lexName in new[] { "lexicon-us-en.txt", "lexicon-gb-en.txt", "lexicon-zh.txt", "lexicon-custom.txt" })
        {
            var lexPath = Path.Combine(modelDirectory, lexName);
            if (File.Exists(lexPath))
            {
                lexicons.Add(lexPath);
            }
        }

        if (lexicons.Count > 0)
        {
            config.Model.Kokoro.Lexicon = string.Join(",", lexicons);
        }

        var dictDir = Path.Combine(modelDirectory, "dict");
        if (Directory.Exists(dictDir))
        {
            config.Model.Kokoro.DictDir = dictDir;
        }

        config.Model.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        config.Model.Provider = "cpu";
        config.Model.Debug = 0;

        return new NativeSherpaTts(new OfflineTts(config), isSupertonic: false);
    }

    public ISherpaTts CreateSupertonicTts(string modelDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelDirectory);

        var config = new OfflineTtsConfig();
        config.Model.Supertonic.DurationPredictor = Path.Combine(modelDirectory, "duration_predictor.int8.onnx");
        config.Model.Supertonic.TextEncoder = Path.Combine(modelDirectory, "text_encoder.int8.onnx");
        config.Model.Supertonic.VectorEstimator = Path.Combine(modelDirectory, "vector_estimator.int8.onnx");
        config.Model.Supertonic.Vocoder = Path.Combine(modelDirectory, SherpaModels.SupertonicVocoderFileName);
        config.Model.Supertonic.TtsJson = Path.Combine(modelDirectory, "tts.json");
        config.Model.Supertonic.UnicodeIndexer = Path.Combine(modelDirectory, "unicode_indexer.bin");
        config.Model.Supertonic.VoiceStyle = Path.Combine(modelDirectory, "voice.bin");
        config.Model.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 6);
        config.Model.Provider = "cpu";
        config.Model.Debug = 0;

        return new NativeSherpaTts(new OfflineTts(config), isSupertonic: true);
    }

    public ISherpaVad CreateVad(string modelPath, int sampleRate)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        var config = new VadModelConfig();
        config.SileroVad.Model = modelPath;
        config.SileroVad.Threshold = 0.55f;
        config.SileroVad.MinSilenceDuration = 0.85f;
        config.SileroVad.MinSpeechDuration = 0.25f;
        config.SileroVad.WindowSize = 512;
        config.SampleRate = sampleRate;
        config.NumThreads = 1;
        config.Provider = "cpu";
        config.Debug = 0;

        return new NativeSherpaVad(new VoiceActivityDetector(config, bufferSizeInSeconds: 60f), sampleRate, config.SileroVad.WindowSize);
    }

    internal static string NormalizeForLexicon(string text)
        => string.IsNullOrWhiteSpace(text) ? string.Empty : CamelCaseBoundary().Replace(text, " ");

    private sealed class NativeSherpaTts(OfflineTts tts, bool isSupertonic) : ISherpaTts
    {
        private readonly Lock _gate = new();
        private bool _disposed;

        public int SampleRate => tts.SampleRate;

        public float[] Synthesize(string text, float speed, int speakerId, CancellationToken ct)
            => Synthesize(text, speed, speakerId, language: null, ct);

        public float[] Synthesize(string text, float speed, int speakerId, string? language, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var normalized = isSupertonic ? text.Trim() : NormalizeForLexicon(text);
            if (string.IsNullOrWhiteSpace(normalized))
            {
                return [];
            }

            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                ct.ThrowIfCancellationRequested();

                // OfflineTtsGeneratedAudio defines Dispose() without implementing IDisposable.
                OfflineTtsGeneratedAudio audio;
                if (isSupertonic)
                {
                    var genConfig = new OfflineTtsGenerationConfig
                    {
                        Sid = speakerId,
                        Speed = speed,
                        NumSteps = 8,
                    };
                    genConfig.Extra["lang"] = !string.IsNullOrWhiteSpace(language)
                        ? language
                        : SherpaModels.DetectLanguage(normalized);
                    var callback = new OfflineTtsCallbackProgressWithArg((_, _, _, _) => ct.IsCancellationRequested ? 0 : 1);
                    audio = tts.GenerateWithConfig(normalized, genConfig, callback);
                }
                else
                {
                    audio = ct.CanBeCanceled
                        ? tts.GenerateWithCallback(normalized, speed, speakerId, new OfflineTtsCallback((_, _) => ct.IsCancellationRequested ? 0 : 1))
                        : tts.Generate(normalized, speed, speakerId);
                }

                try
                {
                    ct.ThrowIfCancellationRequested();
                    var source = audio.Samples;
                    if (source is null || source.Length == 0)
                    {
                        return [];
                    }

                    var copy = new float[source.Length];
                    Array.Copy(source, copy, source.Length);
                    return copy;
                }
                finally
                {
                    audio.Dispose();
                }
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                tts.Dispose();
            }
        }
    }

    private sealed class NativeSherpaVad(VoiceActivityDetector vad, int sampleRate, int windowSize) : ISherpaVad
    {
        public int SampleRate => sampleRate;

        public int WindowSize => windowSize;

        public void AcceptWaveform(float[] samples) => vad.AcceptWaveform(samples);

        public bool IsSpeechDetected() => vad.IsSpeechDetected();

        public bool IsEmpty() => vad.IsEmpty();

        public float[] PopSegment()
        {
            var front = vad.Front();
            var source = front.Samples;
            var copy = source is { Length: > 0 } ? new float[source.Length] : [];
            if (copy.Length > 0)
            {
                Array.Copy(source, copy, source.Length);
            }

            vad.Pop();
            return copy;
        }

        public void Flush() => vad.Flush();

        public void Dispose() => vad.Dispose();
    }
}
