namespace IntoChat.OS.Modules.AI.Memory;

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
    public byte ScopeKind { get; init; }
    public string ScopeOwner { get; init; } = string.Empty;

    [System.Text.Json.Serialization.JsonIgnore]
    public MemoryScope BrainScope => MemoryScopeRecord.FromByte(ScopeKind, ScopeOwner);
}

public sealed record MemoryFactRecord(string Id, string Subject, string Text, int Importance, DateTimeOffset RecordedAt)
{
    public byte ScopeKind { get; init; }
    public string ScopeOwner { get; init; } = string.Empty;

    [System.Text.Json.Serialization.JsonIgnore]
    public MemoryScope BrainScope => MemoryScopeRecord.FromByte(ScopeKind, ScopeOwner);
}

public sealed record MemoryEpisodeRecord(string Id, string Agent, string Summary, int Importance, DateTimeOffset RecordedAt)
{
    public byte ScopeKind { get; init; }
    public string ScopeOwner { get; init; } = string.Empty;

    [System.Text.Json.Serialization.JsonIgnore]
    public MemoryScope BrainScope => MemoryScopeRecord.FromByte(ScopeKind, ScopeOwner);
}

public sealed record MemoryEdgeRecord(string SourceEntity, string TargetEntity, string Relation, double Weight = 1.0)
{
    public byte ScopeKind { get; init; }
    public string ScopeOwner { get; init; } = string.Empty;

    [System.Text.Json.Serialization.JsonIgnore]
    public MemoryScope BrainScope => MemoryScopeRecord.FromByte(ScopeKind, ScopeOwner);
}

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
    public string[] LegacyMigratedKeys { get; init; } = [];
}

public static class MemoryScopeRecord
{
    public static byte KindOf(MemoryScope scope) => (byte)scope.Kind;

    public static MemoryScope FromByte(byte kind, string? owner)
        => (MemoryScope.Variant)kind switch
        {
            MemoryScope.Variant.Agent => MemoryScope.Agent(owner ?? string.Empty),
            MemoryScope.Variant.Squad => MemoryScope.Squad(owner ?? string.Empty),
            MemoryScope.Variant.App => MemoryScope.App(owner ?? string.Empty),
            MemoryScope.Variant.Space => MemoryScope.Space(owner ?? string.Empty),
            MemoryScope.Variant.Pack => MemoryScope.Pack(owner ?? string.Empty),
            _ => MemoryScope.Brain,
        };

    public static MemoryScope OfArgument(string? scope) => MemoryScope.FromMethodScope(scope);
}

public sealed record MemoryEntity(
    string Kind,
    string KeyProperty,
    string KeyValue,
    IReadOnlyDictionary<string, object?>? Properties = null);

public sealed record MemoryLink(
    string FromKind,
    string FromKeyProperty,
    string FromKeyValue,
    string RelationType,
    string ToKind,
    string ToKeyProperty,
    string ToKeyValue);
