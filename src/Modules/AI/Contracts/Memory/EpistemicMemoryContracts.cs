using Orleans;

namespace IntoChat.OS.Modules.AI.Memory;

public enum EpistemicRelationKind : byte
{
    Supports = 0,
    Replaces = 1,
    Contradicts = 2,
    Answers = 3,
    About = 4,
}

[GenerateSerializer, Alias("ai.memory.epistemic-claim")]
public sealed record EpistemicClaim(
    [property: Id(0)] string ClaimId,
    [property: Id(1)] string ScopeKey,
    [property: Id(2)] string Topic,
    [property: Id(3)] string Statement,
    [property: Id(4)] string AuthorId,
    [property: Id(5)] string EpisodeId,
    [property: Id(6)] long RecordedAtUnixMs,
    [property: Id(7)] double Confidence = 1.0,
    [property: Id(8)] string? Signature = null);

[GenerateSerializer, Alias("ai.memory.epistemic-question")]
public sealed record EpistemicQuestion(
    [property: Id(0)] string QuestionId,
    [property: Id(1)] string ScopeKey,
    [property: Id(2)] string Topic,
    [property: Id(3)] string Prompt,
    [property: Id(4)] string AuthorId,
    [property: Id(5)] string EpisodeId,
    [property: Id(6)] long RecordedAtUnixMs);

[GenerateSerializer, Alias("ai.memory.epistemic-edge")]
public sealed record EpistemicEdge(
    [property: Id(0)] string FromId,
    [property: Id(1)] string FromLabel,
    [property: Id(2)] EpistemicRelationKind Relation,
    [property: Id(3)] string ToId,
    [property: Id(4)] string ToLabel,
    [property: Id(5)] string AuthorId,
    [property: Id(6)] long RecordedAtUnixMs);

[GenerateSerializer, Alias("ai.memory.epistemic-change")]
public sealed record EpistemicChangeRecord(
    [property: Id(0)] string ChangeId,
    [property: Id(1)] string ScopeKey,
    [property: Id(2)] string AuthorId,
    [property: Id(3)] long RecordedAtUnixMs,
    [property: Id(4)] EpistemicClaim[] Claims,
    [property: Id(5)] EpistemicQuestion[] Questions,
    [property: Id(6)] EpistemicEdge[] Edges,
    [property: Id(7)] string ContentHash);

[GenerateSerializer, Alias("ai.memory.epistemic-snapshot")]
public sealed record EpistemicContextSnapshot(
    [property: Id(0)] EpistemicClaim[] ActiveClaims,
    [property: Id(1)] EpistemicClaim[] ContradictedClaims,
    [property: Id(2)] EpistemicQuestion[] OpenQuestions);
