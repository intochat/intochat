using System.Runtime.CompilerServices;
using IntoChat.Sdk.AI;
using Microsoft.Extensions.AI;

namespace IntoChat.Software.Perception.Internal;

/// <summary>
/// In-host DI bridge implementing <see cref="IPerceptionPort"/> for <c>IModelFabric</c>
/// without introducing cross-software references into <c>IntoChat.Software.Perception</c>.
/// </summary>
internal sealed class PerceptionPort(
    ISpeechToTextClient sttClient,
    KokoroSherpaTtsProvider tts,
    CascadedTalkPipeline cascaded,
    PersonaPlexVoiceBackend personaPlex,
    IEmbeddingGenerator<string, Embedding<float>> embedder,
    SileroVadDetector? vad = null) : IPerceptionPort
{
    private const int MaxStreamBytes = 10 * 1024 * 1024;

    public async Task<TranscriptResult> TranscribeAsync(AudioClip clip, SttOptions? options = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(clip);
        using var stream = new MemoryStream(clip.Bytes, writable: false);
        var sttOptions = options is null ? null : new SpeechToTextOptions { SpeechLanguage = options.Language };
        var result = await sttClient.GetTextAsync(stream, sttOptions, ct).ConfigureAwait(false);
        return new TranscriptResult(result.Text ?? string.Empty, options?.Language, result.ModelId);
    }

    public async IAsyncEnumerable<TranscriptDelta> StreamTranscribeAsync(
        IAsyncEnumerable<ReadOnlyMemory<byte>> pcm16Stream,
        SttOptions? options = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        using var buffer = new MemoryStream();
        await foreach (var chunk in pcm16Stream.WithCancellation(ct).ConfigureAwait(false))
        {
            if (buffer.Length + chunk.Length > MaxStreamBytes)
            {
                throw new InvalidOperationException("Audio stream exceeds maximum 10 MiB limit.");
            }

            buffer.Write(chunk.Span);
        }

        var transcript = await TranscribeAsync(new AudioClip(buffer.ToArray()), options, ct).ConfigureAwait(false);
        yield return new TranscriptDelta(transcript.Text, IsFinal: true, Language: transcript.Language);
    }

    public async IAsyncEnumerable<AudioChunk> SynthesizeAsync(
        string text,
        TtsOptions? options = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        await foreach (var chunk in tts.StreamPcm16Async(text, options, ct).ConfigureAwait(false))
        {
            yield return chunk;
        }
    }

    public async Task<VoiceSessionHandle> OpenVoiceSessionAsync(VoiceSessionConfig config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);

        if (!string.Equals(config.PreferredBackend, "cascaded", StringComparison.OrdinalIgnoreCase))
        {
            var handle = await personaPlex.TryOpenSessionAsync(config, ct).ConfigureAwait(false);
            if (handle is not null)
            {
                return handle;
            }
        }

        return cascaded.OpenSession(config);
    }

    public async Task<float[][]> EmbedAsync(IReadOnlyList<string> inputs, int? targetDimensions = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        var options = targetDimensions is { } dims ? new EmbeddingGenerationOptions { Dimensions = dims } : null;
        var results = await embedder.GenerateAsync(inputs, options, ct).ConfigureAwait(false);
        return [.. results.Select(static e => e.Vector.ToArray())];
    }

    public async Task<ModelModeDescriptorDto[]> DescribeModesAsync(CancellationToken ct = default)
    {
        var personaPlexHealthy = await personaPlex.IsHealthyAsync(ct).ConfigureAwait(false);
        var voiceToVoiceModel = personaPlexHealthy ? "nvidia/personaplex-7b-v1" : "cascaded-local";
        var voiceToVoiceEngine = personaPlexHealthy ? "PGX Spark (PersonaPlex 7B)" : "Local ONNX (VAD+STT+TTS)";

        return
        [
            new(
                "voice.stt",
                "Speech-to-Text",
                AiModality.VoiceToText,
                "moonshine-tiny",
                "Local CPU ONNX",
                IsReady: true,
                Summary: "Moonshine/Parakeet in-process STT (0 MB GPU VRAM)."),
            new(
                "voice.tts",
                "Text-to-Voice",
                AiModality.TextToVoice,
                "kokoro-82m",
                "Local CPU ONNX",
                IsReady: true,
                Summary: "Kokoro-82M non-GPL synthesis (0 MB GPU VRAM)."),
            new(
                "voice.talk",
                "Live Voice-to-Voice",
                AiModality.VoiceToVoice,
                voiceToVoiceModel,
                voiceToVoiceEngine,
                IsReady: personaPlexHealthy || (vad?.Ready ?? true),
                Summary: personaPlexHealthy
                    ? $"Full-duplex NVIDIA PersonaPlex 7B at {personaPlex.Endpoint}."
                    : "Local cascaded full-duplex pipeline (Silero VAD + STT + TTS)."),
            new(
                "embedding.default",
                "Semantic Embeddings",
                AiModality.Embedding,
                "snowflake-arctic-embed-m-v2",
                "Local CPU ONNX",
                IsReady: true,
                Summary: "256/768-D MRL CPU embeddings (0 MB GPU VRAM)."),
        ];
    }
}
