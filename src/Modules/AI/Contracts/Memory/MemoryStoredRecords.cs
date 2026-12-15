namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>One durable note in the brain memory store: method scope for rule matching, brain scope for isolation.</summary>
public sealed record MemoryNoteRecord(
    string Id,
    string Kind,
    string Scope,
    MemoryTrust Trust,
    string Subject,
    string Body,
    int Importance,
    DateTimeOffset RecordedAt,
    float[]? Embedding = null,
    string[]? Entities = null)
{
    /// <summary>The memory scope that owns this note; persisted so a note is never scoped by its grain key alone.</summary>
    public byte ScopeKind { get; init; }

    public string ScopeOwner { get; init; } = string.Empty;

    [System.Text.Json.Serialization.JsonIgnore]
    public MemoryScope BrainScope => MemoryScopeRecord.FromByte(ScopeKind, ScopeOwner);
}

/// <summary>One durable fact in the brain memory store.</summary>
public sealed record MemoryFactRecord(
    string Id,
    string Subject,
    string Text,
    int Importance,
    DateTimeOffset RecordedAt)
{
    public byte ScopeKind { get; init; }
    public string ScopeOwner { get; init; } = string.Empty;

    [System.Text.Json.Serialization.JsonIgnore]
    public MemoryScope BrainScope => MemoryScopeRecord.FromByte(ScopeKind, ScopeOwner);
}

/// <summary>One summarized conversation episode in the brain memory store.</summary>
public sealed record MemoryEpisodeRecord(
    string Id,
    string Agent,
    string Summary,
    int Importance,
    DateTimeOffset RecordedAt)
{
    public byte ScopeKind { get; init; }
    public string ScopeOwner { get; init; } = string.Empty;

    [System.Text.Json.Serialization.JsonIgnore]
    public MemoryScope BrainScope => MemoryScopeRecord.FromByte(ScopeKind, ScopeOwner);
}

/// <summary>One directed entity relation in the brain memory store.</summary>
public sealed record MemoryEdgeRecord(
    string SourceEntity,
    string TargetEntity,
    string Relation,
    double Weight = 1.0)
{
    public byte ScopeKind { get; init; }
    public string ScopeOwner { get; init; } = string.Empty;

    [System.Text.Json.Serialization.JsonIgnore]
    public MemoryScope BrainScope => MemoryScopeRecord.FromByte(ScopeKind, ScopeOwner);
}

/// <summary>
/// Persisted shape of the one brain-scoped memory aggregate. Field layout matches the per-scope <c>MemoryState</c> it
/// replaces; every record carries its explicit brain scope (a closed variant stored as kind + owner) instead of a grain key.
/// </summary>
public sealed record MemoryAggregateState
{
    public MemoryAggregateState() { }

    public long Revision { get; init; }
    public MemoryEpisodeRecord[] Episodes { get; init; } = [];
    public MemoryFactRecord[] Facts { get; init; } = [];
    public MemoryNoteRecord[] Notes { get; init; } = [];
    public MemoryEdgeRecord[] Edges { get; init; } = [];
    public bool GraphImported { get; init; }
    public bool Synced { get; init; }

    /// <summary>
    /// Legacy per-scope grain keys whose stored <c>MemoryState</c> was folded into this aggregate (see
    /// <c>MemoryLegacyImport</c>). Empty on a fresh brain; each legacy key is imported at most once and never deleted.
    /// </summary>
    public string[] LegacyMigratedKeys { get; init; } = [];
}

/// <summary>Validated value object for the closed <see cref="MemoryScope"/> union, stored as a variant byte plus owner.</summary>
public static class MemoryScopeRecord
{
    public static byte KindOf(MemoryScope scope) => (byte)scope.Kind;

    public static MemoryScope FromByte(byte kind, string? owner)
        => (MemoryScope.Variant)kind switch
        {
            MemoryScope.Variant.Agent => MemoryScope.Agent(owner ?? string.Empty),
            MemoryScope.Variant.Squad => MemoryScope.Squad(owner ?? string.Empty),
            MemoryScope.Variant.App => MemoryScope.App(owner ?? string.Empty),
            _ => MemoryScope.Brain,
        };

    /// <summary>Parses a scope as a method argument accepts it: canonical keys, and non-key words like <c>owner</c> map to the baseline.</summary>
    public static MemoryScope OfArgument(string? scope)
        => MemoryScope.FromMethodScope(scope);
}
