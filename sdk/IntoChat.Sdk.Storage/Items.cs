namespace IntoChat.Capabilities.Storage;

[GenerateSerializer, Immutable]
public readonly record struct ItemId([property: Id(0)] string Value)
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

[GenerateSerializer, Immutable]
public sealed record Item(
    [property: Id(0)] ItemId Id,
    [property: Id(1)] string Name,
    [property: Id(2)] ItemKind Kind,
    [property: Id(3)] long? Size,
    [property: Id(4)] DateTimeOffset? Modified,
    [property: Id(5)] ItemFlags Flags,
    [property: Id(6)] string? Hash = null,
    [property: Id(7)] ItemId? Target = null);

[GenerateSerializer, Immutable]
public sealed record StorageDescriptor(
    [property: Id(0)] string Label,
    [property: Id(1)] string Kind,
    [property: Id(2)] Quota Quota,
    [property: Id(3)] ItemFlags Flags);

[GenerateSerializer, Immutable]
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

    [Id(0)]
    public long Offset { get; }

    [Id(1)]
    public long? Length { get; }
}

[GenerateSerializer, Immutable]
public sealed record Content(
    [property: Id(0)] ReadOnlyMemory<byte> Bytes,
    [property: Id(1)] string MediaType,
    [property: Id(2)] long? TotalLength);

[GenerateSerializer, Immutable]
public sealed record Page<T>(
    [property: Id(0)] IReadOnlyList<T> Items,
    [property: Id(1)] string? NextCursor);
