using IntoChat.Contracts;

namespace IntoChat.Sdk.AI;

[GenerateSerializer, Immutable, Alias("ai.audio-clip")]
public sealed record AudioClip(
    [property: Id(0)] byte[] Bytes,
    [property: Id(1)] string MediaType = "audio/wav",
    [property: Id(2)] int SampleRateHz = 16_000);

[GenerateSerializer, Immutable, Alias("ai.stt-options")]
public sealed record SttOptions(
    [property: Id(0)] string? Language = null,
    [property: Id(1)] string? PromptHint = null);

[GenerateSerializer, Immutable, Alias("ai.transcript-result")]
public sealed record TranscriptResult(
    [property: Id(0)] string Text,
    [property: Id(1)] string? Language = null,
    [property: Id(2)] string? ModelId = null);

[GenerateSerializer, Immutable, Alias("ai.transcript-delta")]
public sealed record TranscriptDelta(
    [property: Id(0)] string Text,
    [property: Id(1)] bool IsFinal = false,
    [property: Id(2)] string? Language = null);

[GenerateSerializer, Immutable, Alias("ai.tts-options")]
public sealed record TtsOptions(
    [property: Id(0)] string? VoiceId = null,
    [property: Id(1)] float Speed = 1.0f,
    [property: Id(2)] int SampleRateHz = 24_000);

[GenerateSerializer, Immutable, Alias("ai.audio-chunk")]
public sealed record AudioChunk(
    [property: Id(0)] byte[] Pcm16Bytes,
    [property: Id(1)] int SampleRateHz = 24_000,
    [property: Id(2)] bool IsFinal = false);

[GenerateSerializer, Immutable, Alias("ai.talk-session-config")]
public sealed record TalkSessionConfig(
    [property: Id(0)] string SessionId,
    [property: Id(1)] string? VoiceId = null,
    [property: Id(2)] string? Language = null,
    [property: Id(3)] bool EnableBargeIn = true);

[GenerateSerializer, Immutable, Alias("ai.talk-session-handle")]
public sealed record TalkSessionHandle(
    [property: Id(0)] string SessionId,
    [property: Id(1)] string PipelineLabel,
    [property: Id(2)] bool Ready);

[NeuronAlias(TypeName, Formerly = ["os.ai.audio"]), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IHearModel : INeuron
{
    public const string TypeName = "os.ai.hear";
    public const string DefaultKey = "default";

    Task<TranscriptResult> TranscribeAsync(AudioClip clip, SttOptions? options = null, CancellationToken ct = default);

    IAsyncEnumerable<TranscriptDelta> StreamTranscribeAsync(
        IAsyncEnumerable<ReadOnlyMemory<byte>> pcm16Stream,
        SttOptions? options = null,
        CancellationToken ct = default);
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface ISpeakModel : INeuron
{
    public const string TypeName = "os.ai.speak";
    public const string DefaultKey = "default";

    IAsyncEnumerable<AudioChunk> StreamSpeakAsync(string text, TtsOptions? options = null, CancellationToken ct = default);
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface ITalkModel : INeuron
{
    public const string TypeName = "os.ai.talk";
    public const string DefaultKey = "default";

    Task<TalkSessionHandle> OpenSessionAsync(TalkSessionConfig config, CancellationToken ct = default);
}
