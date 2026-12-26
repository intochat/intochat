using IntoChat.Capabilities.Mesh;
using IntoChat.Capabilities.Storage;

namespace IntoChat.Sdk.Storage;

[GenerateSerializer, Immutable, Alias("storage.uri")]
public readonly record struct StorageUri([property: Id(0)] string Value)
{
    public static StorageUri For(string mount, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mount);
        var normalizedMount = mount.Trim().ToLowerInvariant();
        var normalizedPath = (path ?? string.Empty).TrimStart('/');
        return new StorageUri($"storage://{normalizedMount}/{normalizedPath}");
    }

    public ItemId ItemId => new(Value ?? string.Empty);

    public override string ToString() => Value ?? string.Empty;
}

[GenerateSerializer, Immutable, Alias("storage.ref")]
public sealed record StorageRef(
    [property: Id(0)] StorageUri Uri,
    [property: Id(1)] ShardCid? ContentCid = null,
    [property: Id(2)] ByteRange? ByteSpan = null,
    [property: Id(3)] string? MediaType = null);

public enum StorageChangeKind
{
    Created = 0,
    Modified = 1,
    Deleted = 2,
    Renamed = 3,
}

[GenerateSerializer, Signal("storage.item.changed")]
public sealed record StorageItemChanged(
    [property: Id(0)] StorageUri Uri,
    [property: Id(1)] ItemKind Kind,
    [property: Id(2)] StorageChangeKind Change,
    [property: Id(3)] DateTimeOffset OccurredAtUtc,
    [property: Id(4)] ShardCid? NewCid = null) : Signal;
