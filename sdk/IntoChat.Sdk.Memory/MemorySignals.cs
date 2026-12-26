namespace IntoChat.Sdk.Memory;

[Signal("memory.item.upserted")]
public sealed record MemoryItemUpserted(
    string MemoryId,
    string ScopeId,
    MemoryKind Kind,
    string Title,
    DateTimeOffset OccurredAt) : Signal;

[Signal("memory.item.forgotten")]
public sealed record MemoryItemForgotten(
    string MemoryId,
    DateTimeOffset OccurredAt) : Signal;

[Signal("memory.working-note.updated")]
public sealed record WorkingNoteUpdated(
    string Slice,
    DateTimeOffset OccurredAt) : Signal;
