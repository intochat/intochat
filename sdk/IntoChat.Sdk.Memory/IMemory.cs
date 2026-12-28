using IntoChat.Contracts;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.Storage;

namespace IntoChat.Sdk.Memory;

[GenerateSerializer, Signal("os.memory.episode-captured")]
public sealed record EpisodeCaptured(
    [property: Id(0)] MemoryScope Scope,
    [property: Id(1)] string SourceSoftware,
    [property: Id(2)] string SourceRef,
    [property: Id(3)] string Title,
    [property: Id(4)] string VerbatimExcerpt,
    [property: Id(5)] StorageRef[] GroundingRefs,
    [property: Id(6)] DateTimeOffset OccurredAt) : Signal;

[GenerateSerializer, Alias("os.memory.zettel-node")]
public sealed record ZettelNode(
    [property: Id(0)] string MemoryId,
    [property: Id(1)] string ScopeKey,
    [property: Id(2)] string Kind,
    [property: Id(3)] string Title,
    [property: Id(4)] string Summary,
    [property: Id(5)] StorageRef[] GroundingRefs,
    [property: Id(6)] DateTimeOffset OccurredAt);

[GenerateSerializer, Alias("os.memory.vector-pointer-hit")]
public sealed record VectorPointerHit(
    [property: Id(0)] string MemoryId,
    [property: Id(1)] string ScopeKey,
    [property: Id(2)] double Score);

[GenerateSerializer, Alias("os.memory.query")]
public sealed record MemoryQuery(
    [property: Id(0)] string Text,
    [property: Id(1)] MemoryScope Scope,
    [property: Id(2)] int Limit = 8,
    [property: Id(3)] string? Kind = null);

[GenerateSerializer, Alias("os.memory.hit")]
public sealed record MemoryHit(
    [property: Id(0)] string MemoryId,
    [property: Id(1)] string ScopeKey,
    [property: Id(2)] string Kind,
    [property: Id(3)] string Title,
    [property: Id(4)] string Snippet,
    [property: Id(5)] double Score,
    [property: Id(6)] StorageRef[] GroundingRefs,
    [property: Id(7)] DateTimeOffset OccurredAt);

[GenerateSerializer, Alias("os.memory.draft")]
public sealed record MemoryDraft(
    [property: Id(0)] MemoryScope Scope,
    [property: Id(1)] string Kind,
    [property: Id(2)] string Title,
    [property: Id(3)] string Body,
    [property: Id(4)] StorageRef[]? GroundingRefs = null,
    [property: Id(5)] string? VerbatimQuote = null,
    [property: Id(6)] int Importance = 7);

[GenerateSerializer, Alias("os.memory.context")]
public sealed record MemoryContext(
    [property: Id(0)] string[] Rules,
    [property: Id(1)] string[] Preferences,
    [property: Id(2)] MemoryHit[] Memories,
    [property: Id(3)] string PromptBlock);

[GenerateSerializer, Alias("os.memory.turn-pack")]
public sealed record MemoryTurnPack(
    [property: Id(0)] string[] StandingRules,
    [property: Id(1)] string[] LearnedPreferences,
    [property: Id(2)] MemoryHit[] RecalledHits,
    [property: Id(3)] string FormattedInstructionsBlock);

[NeuronAlias("os.memory.graph"), DefaultNeuronType("os.memory.graph"), DefaultNeuronKey("default")]
public interface IMemoryGraph : INeuron
{
    Task UpsertZettelAsync(ZettelNode node, CancellationToken ct = default);
    Task LinkSupersedesAsync(string newMemoryId, string oldMemoryId, CancellationToken ct = default);
    Task<string[]> ExpandNeighborIdsAsync(string memoryId, int kHops = 2, CancellationToken ct = default);
}

[NeuronAlias("os.memory.vectors"), DefaultNeuronType("os.memory.vectors"), DefaultNeuronKey("default")]
public interface IVectorIndex : INeuron
{
    Task UpsertPointerAsync(string memoryId, float[] vector384, string scopeKey, CancellationToken ct = default);
    Task<VectorPointerHit[]> SearchAsync(float[] queryVector384, string[] allowedScopes, int limit = 8, CancellationToken ct = default);
    Task DeleteAsync(string memoryId, CancellationToken ct = default);
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IMemory : INeuron
{
    public const string TypeName = "os.memory";
    public const string DefaultKey = "main";

    Task<MemoryContext> GetContextAsync(string query, MemoryScope scope, int limit = 8, CancellationToken ct = default);
    Task<string> RememberPreferenceAsync(string key, string title, string value, MemoryScope? scope = null, CancellationToken ct = default);
    Task<MemoryTurnPack> AssembleTurnPackAsync(string query, MemoryScope scope, int limit = 8, CancellationToken ct = default);
    Task<MemoryHit[]> SearchAsync(MemoryQuery query, CancellationToken ct = default);
    Task<MemoryHit[]> ExpandNeighborsAsync(string memoryId, MemoryScope callerScope, int kHops = 2, CancellationToken ct = default);
    Task<string?> ReadGroundedSourceAsync(string memoryId, MemoryScope callerScope, CancellationToken ct = default);
    Task<string> RememberAsync(MemoryDraft draft, CancellationToken ct = default);
    Task<bool> ForgetAsync(string memoryId, CancellationToken ct = default);
}
