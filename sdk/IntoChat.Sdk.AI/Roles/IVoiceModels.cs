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
