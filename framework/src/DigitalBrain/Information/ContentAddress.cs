using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.Information;

[JsonConverter(typeof(Sha256DigestJsonConverter))]
public readonly record struct Sha256Digest
{
    public const int HexLength = 64;

    public Sha256Digest(string hexValue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hexValue);
        if (hexValue.Length != HexLength || !hexValue.All(Uri.IsHexDigit))
        {
            throw new ArgumentException("Sha256Digest requires an exact 64-character hexadecimal SHA-256 string.", nameof(hexValue));
        }

        HexValue = hexValue.ToLowerInvariant();
    }

    public string HexValue { get; }

    public bool IsEmpty => string.IsNullOrEmpty(HexValue);

    public static Sha256Digest Compute(ReadOnlySpan<byte> content)
    {
        Span<byte> digestBytes = stackalloc byte[32];
        _ = SHA256.HashData(content, digestBytes);
        return new Sha256Digest(Convert.ToHexStringLower(digestBytes));
    }

    public override string ToString() => HexValue ?? string.Empty;
}

public sealed class Sha256DigestJsonConverter : JsonConverter<Sha256Digest>
{
    public override Sha256Digest Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => new(reader.GetString() ?? throw new JsonException("Sha256Digest cannot be null."));

    public override void Write(Utf8JsonWriter writer, Sha256Digest value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}

[JsonConverter(typeof(MediaTypeJsonConverter))]
public readonly record struct MediaType
{
    public static MediaType OctetStream { get; } = new("application/octet-stream");
    public static MediaType Markdown { get; } = new("text/markdown");
    public static MediaType PlainText { get; } = new("text/plain");
    public static MediaType Json { get; } = new("application/json");

    public MediaType(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (!value.Contains('/', StringComparison.Ordinal) || value.Any(static c => char.IsControl(c) || char.IsWhiteSpace(c)))
        {
            throw new ArgumentException($"'{value}' is not a valid MIME media type (expected 'type/subtype').", nameof(value));
        }

        Value = value.ToLowerInvariant();
    }

    public string Value { get; }

    public override string ToString() => Value ?? string.Empty;
}

public sealed class MediaTypeJsonConverter : JsonConverter<MediaType>
{
    public override MediaType Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => new(reader.GetString() ?? throw new JsonException("MediaType cannot be null."));

    public override void Write(Utf8JsonWriter writer, MediaType value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}

public readonly record struct ContentAddress
{
    [JsonConstructor]
    public ContentAddress(Sha256Digest digest, long byteLength)
    {
        if (digest.IsEmpty)
        {
            throw new ArgumentException("ContentAddress requires a valid Sha256Digest.", nameof(digest));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(byteLength);
        Digest = digest;
        ByteLength = byteLength;
    }

    public Sha256Digest Digest { get; }

    public long ByteLength { get; }

    public bool IsEmpty => Digest.IsEmpty;

    public static ContentAddress FromBytes(ReadOnlySpan<byte> content)
        => new(Sha256Digest.Compute(content), content.Length);

    public static ContentAddress FromUtf8(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return FromBytes(Encoding.UTF8.GetBytes(text));
    }

    public override string ToString()
        => IsEmpty ? string.Empty : $"cas:sha256:{Digest.HexValue}:{ByteLength}";
}

public readonly record struct ContentSlice
{
    [JsonConstructor]
    public ContentSlice(ContentAddress address, long byteOffset, long byteLength, MediaType mediaType)
    {
        if (address.IsEmpty) { throw new ArgumentException("ContentSlice requires a non-empty ContentAddress.", nameof(address)); }
        ArgumentOutOfRangeException.ThrowIfNegative(byteOffset);
        ArgumentOutOfRangeException.ThrowIfNegative(byteLength);
        if (byteOffset + byteLength > address.ByteLength)
        {
            throw new ArgumentOutOfRangeException(nameof(byteLength), "ContentSlice exceeds the total ByteLength of its ContentAddress.");
        }

        Address = address;
        ByteOffset = byteOffset;
        ByteLength = byteLength;
        MediaType = string.IsNullOrEmpty(mediaType.Value) ? MediaType.OctetStream : mediaType;
    }

    public ContentAddress Address { get; }

    public long ByteOffset { get; }

    public long ByteLength { get; }

    public MediaType MediaType { get; }

    public static ContentSlice FullDocument(ContentAddress address, MediaType? mediaType = null)
        => new(address, 0, address.ByteLength, mediaType ?? MediaType.OctetStream);
}

public interface IContentAddressedStore
{
    ValueTask<ContentAddress> StoreStreamAsync(Stream content, CancellationToken ct = default);

    ValueTask<ContentAddress> StoreBytesAsync(ReadOnlyMemory<byte> content, CancellationToken ct = default);

    ValueTask<Stream> OpenReadSliceAsync(ContentSlice slice, CancellationToken ct = default);

    ValueTask<bool> ContainsAsync(ContentAddress address, CancellationToken ct = default);
}
