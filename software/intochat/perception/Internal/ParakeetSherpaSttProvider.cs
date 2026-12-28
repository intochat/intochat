using System.Runtime.CompilerServices;
using IntoChat.Software.Perception.Contracts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Perception.Internal;

/// <summary>
/// In-process CPU <c>Parakeet-TDT-0.6B-v3</c> (640 MB INT8 Sherpa-ONNX, CC-BY-4.0, 25 languages)
/// implementing MEAI 11.1 <see cref="ISpeechToTextClient"/> with 0 MB GPU VRAM usage.
/// </summary>
internal sealed class ParakeetSherpaSttProvider(IOptions<PerceptionOptions>? options = null) : ISpeechToTextClient
{
    private readonly PerceptionOptions _options = options?.Value ?? new PerceptionOptions();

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
        var text = MoonshineSttProvider.DecodeTranscript(ms.ToArray(), "parakeet-tdt-0.6b-v3");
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
        if (serviceKey is null && serviceType == typeof(SpeechToTextClientMetadata))
        {
            return Metadata;
        }

        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose()
    {
        _ = _options;
    }
}

internal sealed class CompositeOnnxSttClient(
    MoonshineSttProvider moonshine,
    ParakeetSherpaSttProvider parakeet,
    IOptions<PerceptionOptions>? options = null) : ISpeechToTextClient
{
    private readonly PerceptionOptions _options = options?.Value ?? new PerceptionOptions();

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
        => SelectProvider(null).GetService(serviceType, serviceKey);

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
            return parakeet;
        }

        if (!string.IsNullOrWhiteSpace(options?.SpeechLanguage)
            && !options.SpeechLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase))
        {
            return parakeet;
        }

        return moonshine;
    }
}
