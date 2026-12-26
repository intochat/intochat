using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;
using Orleans.Concurrency;

namespace IntoChat.Sdk.AI.Audio;

[GenerateSerializer, Immutable, Alias("os.ai.audio-transcription")]
public sealed record AudioTranscription(
    [property: Id(0)] string Text,
    [property: Id(1)] string? Language = null,
    [property: Id(2)] string? ModelId = null);

[GenerateSerializer, Immutable, Alias("os.ai.audio-synthesis")]
public sealed record AudioSynthesis(
    [property: Id(0)] byte[] AudioBytes,
    [property: Id(1)] string ContentType,
    [property: Id(2)] string? ModelId = null);

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IAiAudio : INeuron
{
    public const string TypeName = "os.ai.audio";
    public const string DefaultKey = "default";

    Task<AudioTranscription> TranscribeAsync(byte[] audioBytes, string contentType, string? language = null, CancellationToken ct = default);

    Task<AudioSynthesis> SynthesizeAsync(string text, string? voice = null, CancellationToken ct = default);
}
