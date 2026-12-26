namespace IntoChat.Sdk.Memory;

public enum MemoryKind
{
    Fact = 0,
    Preference = 1,
    Rule = 2,
    Decision = 3,
    Commitment = 4,
    Episode = 5,
    State = 6,
    HowTo = 7,
    Idea = 8,
    Question = 9,
}

[GenerateSerializer, Alias("memory.item")]
public sealed record MemoryItem(
    [property: Id(0)] string Id,
    [property: Id(1)] string BrainId,
    [property: Id(2)] string ScopeId,
    [property: Id(3)] MemoryKind Kind,
    [property: Id(4)] string Title,
    [property: Id(5)] string Content,
    [property: Id(6)] string? InformationCid,
    [property: Id(7)] int Importance,
    [property: Id(8)] DateTimeOffset OccurredAt,
    [property: Id(9)] float[]? Embedding = null,
    [property: Id(10)] bool Redacted = false);

[GenerateSerializer, Alias("memory.search-query")]
public sealed record MemorySearchQuery(
    [property: Id(0)] string BrainId,
    [property: Id(1)] string Text,
    [property: Id(2)] string[] AllowedScopes,
    [property: Id(3)] float[]? QueryEmbedding = null,
    [property: Id(4)] string? Person = null,
    [property: Id(5)] DateTimeOffset? FromUtc = null,
    [property: Id(6)] DateTimeOffset? ToUtc = null,
    [property: Id(7)] int Limit = 8);

[GenerateSerializer, Alias("memory.search-result")]
public sealed record MemorySearchResult(
    [property: Id(0)] MemoryItem Item,
    [property: Id(1)] double Score);

public interface IMemoryStore
{
    Task<string> UpsertAsync(MemoryItem item, CancellationToken ct = default);

    Task<bool> DeleteAsync(string brainId, string memoryId, CancellationToken ct = default);

    Task<MemoryItem?> GetAsync(string brainId, string memoryId, string[] allowedScopes, CancellationToken ct = default);

    Task<MemorySearchResult[]> SearchAsync(MemorySearchQuery query, CancellationToken ct = default);

    Task<MemoryItem[]> ListByKindAsync(string brainId, string[] allowedScopes, MemoryKind kind, int limit = 32, CancellationToken ct = default);
}
