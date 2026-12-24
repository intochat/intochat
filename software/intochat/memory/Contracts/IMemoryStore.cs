namespace IntoChat.Memory;

public enum MemoryKind
{
    Fact = 0,
    Preference = 1,
    Rule = 2,
    Decision = 3,
    Commitment = 4,
    Episode = 5,
}

public sealed record MemoryItem(
    string Id,
    string BrainId,
    string ScopeId,
    MemoryKind Kind,
    string Title,
    string Content,
    string? InformationCid,
    int Importance,
    DateTimeOffset OccurredAt,
    float[]? Embedding = null,
    bool Redacted = false);

public sealed record MemorySearchQuery(
    string BrainId,
    string Text,
    string[] AllowedScopes,
    float[]? QueryEmbedding = null,
    string? Person = null,
    DateTimeOffset? FromUtc = null,
    DateTimeOffset? ToUtc = null,
    int Limit = 8);

public sealed record MemorySearchResult(MemoryItem Item, double Score);

public interface IMemoryStore
{
    Task<string> UpsertAsync(MemoryItem item, CancellationToken ct = default);

    Task<bool> DeleteAsync(string brainId, string memoryId, CancellationToken ct = default);

    Task<MemoryItem?> GetAsync(string brainId, string memoryId, string[] allowedScopes, CancellationToken ct = default);

    Task<MemorySearchResult[]> SearchAsync(MemorySearchQuery query, CancellationToken ct = default);

    Task<MemoryItem[]> ListByKindAsync(string brainId, string[] allowedScopes, MemoryKind kind, int limit = 32, CancellationToken ct = default);
}
