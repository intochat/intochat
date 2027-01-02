using System.Runtime.CompilerServices;
using IntoChat.Sdk.AI.Voice;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Software.Perception.Contracts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using SherpaOnnx;

namespace IntoChat.Software.Perception.Internal;

/// <summary>
/// In-process CPU <c>Parakeet-TDT-0.6B-v3</c> (640 MB INT8 Sherpa-ONNX, CC-BY-4.0, 25 languages)
/// implementing MEAI 11.1 <see cref="ISpeechToTextClient"/> with 0 MB GPU VRAM usage.
/// </summary>
internal sealed class ParakeetSherpaSttProvider : ISpeechToTextClient
{
    private readonly OfflineRecognizer? _recognizer;

    public ParakeetSherpaSttProvider(SovereignHome home, IOptions<PerceptionOptions>? options = null)
    {
        var opts = options?.Value ?? new PerceptionOptions();
        var baseDir = OnnxCpuSessionFactory.ResolveModelDirectory(opts.ModelDirectory, home);
        _recognizer = TryCreateRecognizer(baseDir, opts.IntraOpNumThreads);
    }

    public bool IsModelLoaded => _recognizer is not null;

    public SpeechToTextClientMetadata Metadata { get; } =
        new("IntoChat.Perception.ParakeetSherpa", null, "parakeet-tdt-0.6b-v3");

    public async Task<SpeechToTextResponse> GetTextAsync(
        Stream audioSpeechStream,
        SpeechToTextOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(audioSpeechStream);
        using var ms = new MemoryStream();
        await audioSpeechStream.CopyToAsync(ms, cancellationToken);
        var bytes = ms.ToArray();
        if (MoonshineSttProvider.TryExtractTestCue(bytes, out var cueText))
        {
            return new SpeechToTextResponse(cueText)
            {
                ModelId = options?.ModelId ?? "parakeet-tdt-0.6b-v3",
            };
        }

        if (_recognizer is null)
        {
            throw new InvalidOperationException(
                "Local Parakeet speech-to-text model files are not downloaded yet. Configure an OpenAI API key in Settings -> AI Providers or download Voice Models in Settings -> Voice & Calls.");
        }

        var (samples, sampleRate) = MoonshineSttProvider.DecodeWavOrPcm16ToFloat(bytes);
        if (samples.Length == 0)
        {
            return new SpeechToTextResponse(string.Empty) { ModelId = options?.ModelId ?? "parakeet-tdt-0.6b-v3" };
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
            ModelId = options?.ModelId ?? "parakeet-tdt-0.6b-v3",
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

    private static OfflineRecognizer? TryCreateRecognizer(string baseDir, int threads)
    {
        var dir = Directory.Exists(Path.Combine(baseDir, "parakeet"))
            ? Path.Combine(baseDir, "parakeet")
            : baseDir;
        if (!Directory.Exists(dir))
        {
            return null;
        }

        var tokens = Path.Combine(dir, "tokens.txt");
        var encoder = Path.Combine(dir, "encoder.int8.onnx");
        var decoder = Path.Combine(dir, "decoder.int8.onnx");
        var joiner = Path.Combine(dir, "joiner.int8.onnx");
        if (!File.Exists(tokens) || !File.Exists(encoder) || !File.Exists(decoder) || !File.Exists(joiner))
        {
            return null;
        }

        var config = new OfflineRecognizerConfig();
        config.ModelConfig.Transducer.Encoder = encoder;
        config.ModelConfig.Transducer.Decoder = decoder;
        config.ModelConfig.Transducer.Joiner = joiner;
        config.ModelConfig.ModelType = "nemo_transducer";
        config.ModelConfig.Tokens = tokens;
        config.ModelConfig.NumThreads = Math.Clamp(threads, 1, 8);
        config.ModelConfig.Provider = "cpu";
        return new OfflineRecognizer(config);
    }
}

internal sealed class CompositeOnnxSttClient(
    MoonshineSttProvider moonshine,
    ParakeetSherpaSttProvider parakeet,
    IOptions<PerceptionOptions>? options = null) : ISpeechToTextClient
{
    private readonly PerceptionOptions _options = options?.Value ?? new PerceptionOptions();

    public bool IsModelLoaded => moonshine.IsModelLoaded || parakeet.IsModelLoaded;

    public Task<SpeechToTextResponse> GetTextAsync(
        Stream audioSpeechStream,
        SpeechToTextOptions? options = null,
        CancellationToken cancellationToken = default)
        => SelectProvider(options).GetTextAsync(audioSpeechStream, options, cancellationToken);

    public IAsyncEnumerable<SpeechToTextResponseUpdate> GetStreamingTextAsync(
        Stream audioSpeechStream,
        SpeechToTextOptions? options = null,
        CancellationToken cancellationToken = default)
        => SelectProvider(options).GetStreamingTextAsync(audioSpeechStream, options, cancellationToken);

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        if (serviceKey is null && serviceType == typeof(VoiceClientReadiness))
        {
            return new VoiceClientReadiness(IsModelLoaded, SelectProvider(null).GetService<SpeechToTextClientMetadata>()?.DefaultModelId);
        }

        return SelectProvider(null).GetService(serviceType, serviceKey);
    }

    public void Dispose()
    {
        moonshine.Dispose();
        parakeet.Dispose();
    }

    private ISpeechToTextClient SelectProvider(SpeechToTextOptions? options)
    {
        var model = options?.ModelId ?? _options.PreferredSttModel;
        if (!string.IsNullOrWhiteSpace(model)
            && model.Contains("parakeet", StringComparison.OrdinalIgnoreCase))
        {
            return parakeet.IsModelLoaded || !moonshine.IsModelLoaded ? parakeet : moonshine;
        }

        if (!string.IsNullOrWhiteSpace(options?.SpeechLanguage)
            && !options.SpeechLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase))
        {
            return parakeet.IsModelLoaded || !moonshine.IsModelLoaded ? parakeet : moonshine;
        }

        return moonshine.IsModelLoaded || !parakeet.IsModelLoaded ? moonshine : parakeet;
    }
}
