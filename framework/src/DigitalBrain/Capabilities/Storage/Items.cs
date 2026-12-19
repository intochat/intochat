namespace DigitalBrain.Capabilities.Storage;

public readonly record struct ItemId(string Value)
{
    public override string ToString() => Value ?? string.Empty;
}

public enum ItemKind
{
    File,

    Folder,

    Link,
}

[Flags]
public enum ItemFlags
{
    None = 0,

    Read = 1,

    Write = 2,

    Trash = 4,

    Delete = 8,

    Move = 16,

    Copy = 32,

    Rename = 64,

    Search = 128,

    CreateFolder = 256,

    Shared = 512,

    CloudOnly = 1024,
}

public sealed record Item(
    ItemId Id,
    string Name,
    ItemKind Kind,
    long? Size,
    DateTimeOffset? Modified,
    ItemFlags Flags,
    string? Hash = null,
    ItemId? Target = null);

public sealed record StorageDescriptor(string Label, string Kind, Quota Quota, ItemFlags Flags);

public readonly record struct ByteRange
{
    [System.Text.Json.Serialization.JsonConstructor]
    public ByteRange(long Offset, long? Length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(Offset);
        if (Length is { } length)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(length, nameof(Length));
        }
        this.Offset = Offset;
        this.Length = Length;
    }

    public long Offset { get; }

    public long? Length { get; }
}

public sealed record Content(ReadOnlyMemory<byte> Bytes, string MediaType, long? TotalLength);

public sealed record Page<T>(IReadOnlyList<T> Items, string? NextCursor);
