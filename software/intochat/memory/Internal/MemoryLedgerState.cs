using IntoChat.Sdk.Memory;
using IntoChat.Sdk.Storage;

namespace IntoChat.Software.Memory.Internal;

[GenerateSerializer]
public sealed class MemoryLedgerState
{
    [Id(0)]
    public Dictionary<string, MemoryRecord> Entries { get; set; } = new(StringComparer.Ordinal);

    [Id(1)]
    public Dictionary<string, string> LatestByUri { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [Id(2)]
    public Dictionary<string, string> WorkingNotes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public MemoryRecord? FindAuthorized(string memoryId, MemoryScope callerScope)
    {
        if (!Entries.TryGetValue(memoryId, out var record))
        {
            return null;
        }

        return callerScope.MayRead(record.Scope) ? record : null;
    }
}

[GenerateSerializer]
public sealed record MemoryRecord(
    [property: Id(0)] string MemoryId,
    [property: Id(1)] MemoryScope Scope,
    [property: Id(2)] string Kind,
    [property: Id(3)] string Title,
    [property: Id(4)] string Summary,
    [property: Id(5)] StorageRef[] GroundingRefs,
    [property: Id(6)] string? VerbatimQuote,
    [property: Id(7)] int Importance,
    [property: Id(8)] DateTimeOffset OccurredAt,
    [property: Id(9)] string? SupersedesMemoryId = null);
