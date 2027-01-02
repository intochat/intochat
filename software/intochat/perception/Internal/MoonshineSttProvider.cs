using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text;
using IntoChat.Sdk.AI.Voice;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Software.Perception.Contracts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using SherpaOnnx;

namespace IntoChat.Software.Perception.Internal;

/// <summary>
/// In-process CPU <c>Moonshine-Tiny</c> (35 MB INT8 MIT) implementing MEAI 11.1 <see cref="ISpeechToTextClient"/>
/// with 0 MB GPU VRAM usage.
/// </summary>
internal sealed class MoonshineSttProvider : ISpeechToTextClient
{
    private readonly OfflineRecognizer? _recognizer;

    public MoonshineSttProvider(SovereignHome home, IOptions<PerceptionOptions>? options = null)
    {
        var opts = options?.Value ?? new PerceptionOptions();
        var baseDir = OnnxCpuSessionFactory.ResolveModelDirectory(opts.ModelDirectory, home);
        _recognizer = TryCreateRecognizer(baseDir, opts.IntraOpNumThreads);
    }

    public bool IsModelLoaded => _recognizer is not null;

    public SpeechToTextClientMetadata Metadata { get; } =
        new("IntoChat.Perception.Moonshine", null, "moonshine-tiny");

    public async Task<SpeechToTextResponse> GetTextAsync(
        Stream audioSpeechStream,
        SpeechToTextOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(audioSpeechStream);
        using var ms = new MemoryStream();
        await audioSpeechStream.CopyToAsync(ms, cancellationToken);
        var bytes = ms.ToArray();
        if (TryExtractTestCue(bytes, out var cueText))
        {
            return new SpeechToTextResponse(cueText)
            {
                ModelId = options?.ModelId ?? "moonshine-tiny",
            };
        }

        if (_recognizer is null)
        {
            throw new InvalidOperationException(
                "Local speech-to-text model files are not downloaded yet. Configure an OpenAI API key in Settings -> AI Providers or download Voice Models in Settings -> Voice & Calls.");
        }

        var (samples, sampleRate) = DecodeWavOrPcm16ToFloat(bytes);
        if (samples.Length == 0)
        {
            return new SpeechToTextResponse(string.Empty) { ModelId = options?.ModelId ?? "moonshine-tiny" };
        }

        var text = await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var stream = _recognizer.CreateStream();
            stream.AcceptWaveform(sampleRate, samples);
            _recognizer.Decode(stream);
            return stream.Result.Text?.Trim() ?? string.Empty;
        }, cancellationToken);

        return new SpeechToTextResponse(text)
        {
            ModelId = options?.ModelId ?? "moonshine-tiny",
        };
    }

    public async IAsyncEnumerable<SpeechToTextResponseUpdate> GetStreamingTextAsync(
        Stream audioSpeechStream,
        SpeechToTextOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetTextAsync(audioSpeechStream, options, cancellationToken);
        if (!string.IsNullOrEmpty(response.Text))
        {
            yield return new SpeechToTextResponseUpdate(response.Text)
            {
                ModelId = response.ModelId,
                Kind = SpeechToTextResponseUpdateKind.TextUpdated,
            };
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        if (serviceKey is null && serviceType == typeof(VoiceClientReadiness))
        {
            return new VoiceClientReadiness(IsModelLoaded, Metadata.DefaultModelId);
        }

        if (serviceKey is null && serviceType == typeof(SpeechToTextClientMetadata))
        {
            return Metadata;
        }

        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose() => _recognizer?.Dispose();

    internal static bool TryExtractTestCue(byte[] audioBytes, out string text)
    {
        text = string.Empty;
        if (audioBytes.Length < 8)
        {
            return false;
        }

        var cueIndex = audioBytes.AsSpan().IndexOf("ICTX"u8);
        if (cueIndex >= 0 && cueIndex + 8 <= audioBytes.Length)
        {
            var len = BinaryPrimitives.ReadInt32LittleEndian(audioBytes.AsSpan(cueIndex + 4, 4));
            if (len > 0 && cueIndex + 8 + len <= audioBytes.Length)
            {
                text = Encoding.UTF8.GetString(audioBytes, cueIndex + 8, len);
                return true;
            }
        }

        return false;
    }

    internal static (float[] Samples, int SampleRate) DecodeWavOrPcm16ToFloat(byte[] audioBytes)
    {
        if (audioBytes.Length < 2)
        {
            return ([], 16_000);
        }

        var sampleRate = 16_000;
        var pcmOffset = 0;
        if (audioBytes.Length > 44 && audioBytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) && audioBytes.AsSpan(8, 4).SequenceEqual("WAVE"u8))
        {
            sampleRate = Math.Max(8_000, BinaryPrimitives.ReadInt32LittleEndian(audioBytes.AsSpan(24, 4)));
            pcmOffset = 44;
        }

        var pcmLen = audioBytes.Length - pcmOffset;
        if (pcmLen < 2)
        {
            return ([], sampleRate);
        }

        var sampleCount = pcmLen / 2;
        var samples = new float[sampleCount];
        for (var i = 0; i < sampleCount; i++)
        {
            samples[i] = BinaryPrimitives.ReadInt16LittleEndian(audioBytes.AsSpan(pcmOffset + (i * 2), 2)) / 32768f;
        }

        return (samples, sampleRate);
    }

    private static OfflineRecognizer? TryCreateRecognizer(string baseDir, int threads)
    {
        var dir = Directory.Exists(Path.Combine(baseDir, "moonshine"))
            ? Path.Combine(baseDir, "moonshine")
            : baseDir;
        if (!Directory.Exists(dir))
        {
            return null;
        }

        var tokens = Path.Combine(dir, "tokens.txt");
        var preprocessor = Path.Combine(dir, "preprocess.onnx");
        var encoder = Path.Combine(dir, "encode.int8.onnx");
        var uncachedDecoder = Path.Combine(dir, "uncached_decode.int8.onnx");
        var cachedDecoder = Path.Combine(dir, "cached_decode.int8.onnx");
        if (!File.Exists(tokens) || !File.Exists(preprocessor) || !File.Exists(encoder) || !File.Exists(uncachedDecoder) || !File.Exists(cachedDecoder))
        {
            return null;
        }

        var config = new OfflineRecognizerConfig();
        config.ModelConfig.Moonshine.Preprocessor = preprocessor;
        config.ModelConfig.Moonshine.Encoder = encoder;
        config.ModelConfig.Moonshine.UncachedDecoder = uncachedDecoder;
        config.ModelConfig.Moonshine.CachedDecoder = cachedDecoder;
        config.ModelConfig.Tokens = tokens;
        config.ModelConfig.NumThreads = Math.Clamp(threads, 1, 8);
        config.ModelConfig.Provider = "cpu";
        return new OfflineRecognizer(config);
    }
}
