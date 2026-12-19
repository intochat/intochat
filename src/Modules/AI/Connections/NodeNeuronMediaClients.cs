using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Access;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Connections;

internal sealed class NodeNeuronEmbeddingGenerator(
    IInferenceConnection connection,
    BrainId brain,
    string modelId,
    EdgeAuthority? edge) : IEmbeddingGenerator<string, Embedding<float>>
{
    public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(values);
        var inputs = values.ToArray();
        using var _ = edge is { Current: null } ? edge.Enter(edge.Module(AIModule.ModuleName, brain)) : null;
        var vectors = await connection.GenerateEmbeddings(options?.ModelId ?? modelId, inputs, cancellationToken).ConfigureAwait(false);
        return [.. vectors.Select(static v => new Embedding<float>(v))];
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
        => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose() { }
}

internal sealed class NodeNeuronSpeechToTextClient(
    IInferenceConnection connection,
    BrainId brain,
    string modelId,
    EdgeAuthority? edge) : ISpeechToTextClient
{
    public async Task<SpeechToTextResponse> GetTextAsync(
        Stream audioSpeechStream,
        SpeechToTextOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(audioSpeechStream);
        using var ms = new MemoryStream();
        await audioSpeechStream.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
        using var _ = edge is { Current: null } ? edge.Enter(edge.Module(AIModule.ModuleName, brain)) : null;
        var text = await connection.TranscribeAudio(options?.ModelId ?? modelId, ms.ToArray(), options?.SpeechLanguage, cancellationToken).ConfigureAwait(false);
        return new SpeechToTextResponse(text) { ModelId = modelId };
    }

    public async IAsyncEnumerable<SpeechToTextResponseUpdate> GetStreamingTextAsync(
        Stream audioSpeechStream,
        SpeechToTextOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var res = await GetTextAsync(audioSpeechStream, options, cancellationToken).ConfigureAwait(false);
        yield return new SpeechToTextResponseUpdate(res.Text) { ModelId = modelId };
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
        => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose() { }
}

internal sealed class NodeNeuronTextToSpeechClient(
    IInferenceConnection connection,
    BrainId brain,
    string modelId,
    EdgeAuthority? edge) : ITextToSpeechClient
{
    public async Task<TextToSpeechResponse> GetAudioAsync(
        string text,
        TextToSpeechOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        using var _ = edge is { Current: null } ? edge.Enter(edge.Module(AIModule.ModuleName, brain)) : null;
        var pcm24 = await connection.SynthesizeSpeech(options?.ModelId ?? modelId, text, options?.VoiceId, cancellationToken).ConfigureAwait(false);
        return new TextToSpeechResponse([new DataContent(pcm24, "audio/pcm;rate=24000")]) { ModelId = modelId };
    }

    public async IAsyncEnumerable<TextToSpeechResponseUpdate> GetStreamingAudioAsync(
        string text,
        TextToSpeechOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var res = await GetAudioAsync(text, options, cancellationToken).ConfigureAwait(false);
        yield return new TextToSpeechResponseUpdate(res.Contents) { ModelId = modelId };
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
        => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose() { }
}
