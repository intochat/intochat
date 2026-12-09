using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// One memory document authored by a behavior script. Concrete fields are expressed as <see cref="Facets"/>
/// so a script can invent a new source without changing this contract.
/// </summary>
public sealed record MemoryWriteNote(
    string Id,
    string Kind,
    string Title,
    string Text,
    DateTimeOffset? OccurredAt,
    IReadOnlyDictionary<string, string?>? Facets = null);

/// <summary>A node a behavior script wants projected into the brain's memory graph.</summary>
public sealed record MemoryEntity(
    string Kind,
    string KeyProperty,
    string KeyValue,
    IReadOnlyDictionary<string, object?>? Properties = null);

/// <summary>A directed relationship between two <see cref="MemoryEntity"/> values.</summary>
public sealed record MemoryLink(
    string FromKind,
    string FromKeyProperty,
    string FromKeyValue,
    string RelationType,
    string ToKind,
    string ToKeyProperty,
    string ToKeyValue);

/// <summary>Well-known facet keys the built-in memory read models understand.</summary>
public static class MemoryFacets
{
    public const string RecordingFileId = "recordingFileId";
    public const string MeetingEventRef = "meetingEventRef";
    public const string Participants = "participants";
    public const string Language = "language";
}

/// <summary>
/// Generic memory write capability for behavior scripts: notes into vector memory, entities and links into
/// the brain's memory graph. The script owns the concrete schema; this contract only carries it.
/// </summary>
[NeuronAlias("ai.memory-writer"), DefaultNeuronType("ai.memory-writer"), DefaultNeuronKey(DefaultKey)]
public interface IMemoryWriter
{
    const string DefaultKey = "default";

    Task<int> Write(MemoryCollection collection, MemoryWriteNote[] notes, CancellationToken ct = default);

    Task<int> Link(MemoryEntity[] entities, MemoryLink[] links, CancellationToken ct = default);
}

/// <summary>Durable, opaque progress marker owned by one behavior script for one attachment.</summary>
[NeuronAlias("ai.work-cursor"), DefaultNeuronType("ai.work-cursor"), DefaultNeuronKey(DefaultKey)]
public interface IWorkCursor
{
    const string DefaultKey = "default";

    [ReadOnlyCall, Interleaves]
    Task<long> Get(string owner, string key, CancellationToken ct = default);

    Task Set(string owner, string key, long value, CancellationToken ct = default);
}

[Signal("ai.work-cursor-set")]
public sealed record WorkCursorSet(string Owner, string Key, long Value) : Signal;
