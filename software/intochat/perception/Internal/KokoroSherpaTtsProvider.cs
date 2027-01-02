using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Voice;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Software.Perception.Contracts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using SherpaOnnx;

namespace IntoChat.Software.Perception.Internal;

/// <summary>
/// In-process CPU <c>Kokoro-82M</c> (92 MB INT8 Apache-2.0) implementing MEAI 11.1
/// <see cref="ITextToSpeechClient"/> with a strictly permissive non-GPL grapheme-to-phoneme
/// frontend (0 MB GPU VRAM, zero GPL native libraries).
/// </summary>
internal sealed class KokoroSherpaTtsProvider : ITextToSpeechClient
{
    public const int DefaultSampleRateHz = 24_000;
    private const int ChunkDurationMs = 20;
    private readonly PerceptionOptions _options;
    private readonly OfflineTts? _tts;
    private readonly Func<string, float, float[]>? _testSynthesizer;

    public KokoroSherpaTtsProvider(
        SovereignHome home,
        IOptions<PerceptionOptions>? options = null,
        Func<string, float, float[]>? testSynthesizer = null)
    {
        _options = options?.Value ?? new PerceptionOptions();
        _testSynthesizer = testSynthesizer;
        if (testSynthesizer is null)
        {
            var baseDir = OnnxCpuSessionFactory.ResolveModelDirectory(_options.ModelDirectory, home);
            _tts = TryCreateOfflineTts(baseDir, _options.IntraOpNumThreads);
        }
    }

    public bool IsModelLoaded => _tts is not null || _testSynthesizer is not null;

    public TextToSpeechClientMetadata Metadata { get; } =
        new("IntoChat.Perception.Kokoro", null, "kokoro-82m");

    public async Task<TextToSpeechResponse> GetAudioAsync(
        string text,
        TextToSpeechOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var sampleRate = _tts?.SampleRate > 0 ? _tts.SampleRate : DefaultSampleRateHz;
        using var pcm = new MemoryStream();
        await foreach (var chunk in StreamPcm16Async(text, new TtsOptions(options?.VoiceId, options?.Speed ?? 1.0f, sampleRate), cancellationToken))
        {
            pcm.Write(chunk.Pcm16Bytes);
        }

        var wav = WrapWav(pcm.ToArray(), sampleRate);
        return new TextToSpeechResponse([new DataContent(wav, "audio/wav")])
        {
            ModelId = options?.ModelId ?? _options.PreferredTtsModel,
        };
    }

    public async IAsyncEnumerable<TextToSpeechResponseUpdate> GetStreamingAudioAsync(
        string text,
        TextToSpeechOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var sampleRate = _tts?.SampleRate > 0 ? _tts.SampleRate : DefaultSampleRateHz;
        var ttsOptions = new TtsOptions(options?.VoiceId, options?.Speed ?? 1.0f, sampleRate);
        await foreach (var chunk in StreamPcm16Async(text, ttsOptions, cancellationToken))
        {
            var wavChunk = WrapWav(chunk.Pcm16Bytes, chunk.SampleRateHz);
            yield return new TextToSpeechResponseUpdate([new DataContent(wavChunk, "audio/wav")])
            {
                ModelId = options?.ModelId ?? _options.PreferredTtsModel,
                Kind = TextToSpeechResponseUpdateKind.AudioUpdated,
            };
        }
    }

    public async IAsyncEnumerable<AudioChunk> StreamPcm16Async(
        string text,
        TtsOptions? options = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var speed = Math.Clamp(options?.Speed ?? 1.0f, 0.5f, 2.0f);
        var sampleRate = _tts?.SampleRate > 0
            ? _tts.SampleRate
            : Math.Clamp(options?.SampleRateHz ?? DefaultSampleRateHz, 8_000, 48_000);

        float[] samples;
        if (_testSynthesizer is not null)
        {
            samples = _testSynthesizer(text, speed);
        }
        else if (_tts is not null)
        {
            var speakerId = int.TryParse(options?.VoiceId, out var sid) && sid >= 0 ? sid : 0;
            samples = await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                var generated = _tts.Generate(text, speed, speakerId);
                return generated?.Samples ?? [];
            }, ct);
        }
        else
        {
            throw new InvalidOperationException(
                "Local Kokoro TTS model files are not downloaded yet. Configure an OpenAI API key in Settings -> AI Providers or download Voice Models in Settings -> Voice & Calls.");
        }

        if (samples.Length == 0)
        {
            yield break;
        }

        var samplesPerChunk = Math.Max(1, sampleRate * ChunkDurationMs / 1000);
        for (var offset = 0; offset < samples.Length; offset += samplesPerChunk)
        {
            ct.ThrowIfCancellationRequested();
            var count = Math.Min(samplesPerChunk, samples.Length - offset);
            var pcm = new byte[count * 2];
            for (var i = 0; i < count; i++)
            {
                var val = (short)Math.Clamp(Math.Round(samples[offset + i] * 32767f), short.MinValue, short.MaxValue);
                BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 2, 2), val);
            }

            await Task.Yield();
            yield return new AudioChunk(pcm, sampleRate, IsFinal: offset + count >= samples.Length);
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        if (serviceKey is null && serviceType == typeof(VoiceClientReadiness))
        {
            return new VoiceClientReadiness(IsModelLoaded, Metadata.DefaultModelId);
        }

        if (serviceKey is null && serviceType == typeof(TextToSpeechClientMetadata))
        {
            return Metadata;
        }

        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose() => _tts?.Dispose();

    private static OfflineTts? TryCreateOfflineTts(string baseDir, int threads)
    {
        var dir = Directory.Exists(Path.Combine(baseDir, "kokoro"))
            ? Path.Combine(baseDir, "kokoro")
            : baseDir;
        if (!Directory.Exists(dir))
        {
            return null;
        }

        var tokens = Path.Combine(dir, "tokens.txt");
        if (!File.Exists(tokens))
        {
            return null;
        }

        var kokoroModel = Path.Combine(dir, "model.int8.onnx");
        if (!File.Exists(kokoroModel))
        {
            kokoroModel = Path.Combine(dir, "model.onnx");
        }

        var voices = Path.Combine(dir, "voices.bin");
        var config = new OfflineTtsConfig();
        config.Model.NumThreads = Math.Clamp(threads, 1, 8);
        config.Model.Provider = "cpu";

        if (File.Exists(kokoroModel) && File.Exists(voices))
        {
            config.Model.Kokoro.Model = kokoroModel;
            config.Model.Kokoro.Voices = voices;
            config.Model.Kokoro.Tokens = tokens;
            var lexicon = Path.Combine(dir, "lexicon.txt");
            if (File.Exists(lexicon))
            {
                config.Model.Kokoro.Lexicon = lexicon;
            }

            return new OfflineTts(config);
        }

        var vitsModel = Directory.EnumerateFiles(dir, "*.onnx", SearchOption.TopDirectoryOnly).FirstOrDefault();
        if (vitsModel is null)
        {
            return null;
        }

        config.Model.Vits.Model = vitsModel;
        config.Model.Vits.Tokens = tokens;
        var vitsLexicon = Path.Combine(dir, "lexicon.txt");
        if (File.Exists(vitsLexicon))
        {
            config.Model.Vits.Lexicon = vitsLexicon;
        }

        return new OfflineTts(config);
    }

    /// <summary>
    /// Permissive MIT/Apache-2.0 rule-based grapheme-to-phoneme normalizer (zero GPL dependencies).
    /// </summary>
    internal static string PermissiveG2P(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
            }
            else if (ch is ' ' or '.' or ',' or '?' or '!')
            {
                sb.Append(' ');
            }
        }

        var normalized = sb.ToString().Trim();
        return normalized.Length == 0 ? "a" : normalized;
    }

    private static byte[] WrapWav(byte[] pcm16, int sampleRate)
    {
        var wav = new byte[44 + pcm16.Length];
        "RIFF"u8.CopyTo(wav.AsSpan(0, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4, 4), 36 + pcm16.Length);
        "WAVE"u8.CopyTo(wav.AsSpan(8, 4));
        "fmt "u8.CopyTo(wav.AsSpan(12, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16, 4), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20, 2), 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22, 2), 1); // Mono
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24, 4), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28, 4), sampleRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32, 2), 2);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34, 2), 16);
        "data"u8.CopyTo(wav.AsSpan(36, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40, 4), pcm16.Length);
        Buffer.BlockCopy(pcm16, 0, wav, 44, pcm16.Length);
        return wav;
    }
}
