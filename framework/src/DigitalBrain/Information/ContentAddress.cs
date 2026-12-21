using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace DigitalBrain.Information;

public readonly record struct ContentAddress
{
    [JsonConstructor]
    public ContentAddress(string sha256Hex, long byteLength)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256Hex);
        ArgumentOutOfRangeException.ThrowIfNegative(byteLength);
        Sha256Hex = sha256Hex.ToLowerInvariant();
        ByteLength = byteLength;
    }

    public string Sha256Hex { get; }

    public long ByteLength { get; }

    public bool IsEmpty => string.IsNullOrEmpty(Sha256Hex);

    public static ContentAddress FromBytes(ReadOnlySpan<byte> content)
    {
        Span<byte> digest = stackalloc byte[32];
        _ = SHA256.HashData(content, digest);
        return new ContentAddress(Convert.ToHexStringLower(digest), content.Length);
    }

    public static ContentAddress FromUtf8(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return FromBytes(Encoding.UTF8.GetBytes(text));
    }

    public override string ToString()
        => IsEmpty ? string.Empty : $"cas:sha256:{Sha256Hex}:{ByteLength}";
}

public readonly record struct ContentSlice(
    ContentAddress Address,
    long ByteOffset,
    long ByteLength,
    string MediaType = "application/octet-stream")
{
    public static ContentSlice FullDocument(ContentAddress address, string mediaType = "application/octet-stream")
        => new(address, 0, address.ByteLength, mediaType);
}

public interface IContentAddressedStore
{
    ValueTask<ContentAddress> StoreStreamAsync(Stream content, CancellationToken ct = default);

    ValueTask<ContentAddress> StoreBytesAsync(ReadOnlyMemory<byte> content, CancellationToken ct = default);

    ValueTask<Stream> OpenReadSliceAsync(ContentSlice slice, CancellationToken ct = default);

    ValueTask<bool> ContainsAsync(ContentAddress address, CancellationToken ct = default);
}
