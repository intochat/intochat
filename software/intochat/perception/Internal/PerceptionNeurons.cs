using System.Runtime.CompilerServices;
using IntoChat.Sdk.AI;
using Microsoft.Extensions.AI;
using Orleans;
using Orleans.Concurrency;

namespace IntoChat.Software.Perception.Internal;

[StatelessWorker]
[GrainType(IHearModel.TypeName)]
internal sealed class HearModel(ISpeechToTextClient sttClient) : Neuron, IHearModel
{
    private const int MaxStreamBytes = 10 * 1024 * 1024;

    public async Task<TranscriptResult> TranscribeAsync(AudioClip clip, SttOptions? options = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(clip);
        using var stream = new MemoryStream(clip.Bytes, writable: false);
        var sttOptions = options is null ? null : new SpeechToTextOptions { SpeechLanguage = options.Language };
        var result = await sttClient.GetTextAsync(stream, sttOptions, ct);
        return new TranscriptResult(result.Text ?? string.Empty, options?.Language, result.ModelId);
    }

    public async IAsyncEnumerable<TranscriptDelta> StreamTranscribeAsync(
        IAsyncEnumerable<ReadOnlyMemory<byte>> pcm16Stream,
        SttOptions? options = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        using var buffer = new MemoryStream();
        await foreach (var chunk in pcm16Stream.WithCancellation(ct))
        {
            if (buffer.Length + chunk.Length > MaxStreamBytes)
            {
                throw new InvalidOperationException("Audio stream exceeds maximum 10 MiB limit.");
            }

            buffer.Write(chunk.Span);
        }

        var transcript = await TranscribeAsync(new AudioClip(buffer.ToArray()), options, ct);
        yield return new TranscriptDelta(transcript.Text, IsFinal: true, Language: transcript.Language);
    }
}

[StatelessWorker]
[GrainType(ISpeakModel.TypeName)]
internal sealed class SpeakModel(KokoroSherpaTtsProvider tts) : Neuron, ISpeakModel
{
    public async IAsyncEnumerable<AudioChunk> StreamSpeakAsync(
        string text,
        TtsOptions? options = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        await foreach (var chunk in tts.StreamPcm16Async(text, options, ct))
        {
            yield return chunk;
        }
    }
}

[StatelessWorker]
[GrainType(ITalkModel.TypeName)]
internal sealed class TalkModel(CascadedTalkPipeline pipeline) : Neuron, ITalkModel
{
    public Task<TalkSessionHandle> OpenSessionAsync(TalkSessionConfig config, CancellationToken ct = default)
        => Task.FromResult(pipeline.OpenSession(config));
}

[StatelessWorker]
[GrainType(IEmbedModel.TypeName)]
internal sealed class EmbedModel(IEmbeddingGenerator<string, Embedding<float>> embedder) : Neuron, IEmbedModel
{
    public async Task<float[][]> EmbedBatchAsync(IReadOnlyList<string> inputs, int? targetDimensions = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        var options = targetDimensions is { } dims ? new EmbeddingGenerationOptions { Dimensions = dims } : null;
        var results = await embedder.GenerateAsync(inputs, options, ct);
        return [.. results.Select(static e => e.Vector.ToArray())];
    }
}
