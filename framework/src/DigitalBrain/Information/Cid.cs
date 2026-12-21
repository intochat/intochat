using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace DigitalBrain.Information;

public readonly record struct Cid
{
    [JsonConstructor]
    public Cid(string sha256Hex, long sizeBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256Hex);
        ArgumentOutOfRangeException.ThrowIfNegative(sizeBytes);
        Sha256Hex = sha256Hex.ToLowerInvariant();
        SizeBytes = sizeBytes;
    }

    public string Sha256Hex { get; }

    public long SizeBytes { get; }

    public bool IsEmpty => string.IsNullOrEmpty(Sha256Hex);

    public static Cid FromBytes(ReadOnlySpan<byte> payload)
    {
        Span<byte> digest = stackalloc byte[32];
        _ = SHA256.HashData(payload, digest);
        return new Cid(Convert.ToHexStringLower(digest), payload.Length);
    }

    public static Cid FromUtf8(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return FromBytes(Encoding.UTF8.GetBytes(text));
    }

    public override string ToString() => IsEmpty ? string.Empty : $"cid:sha256:{Sha256Hex}:{SizeBytes}";
}

public readonly record struct InformationSpan(
    Cid Cid,
    long Offset,
    long Length,
    string MediaType = "application/octet-stream")
{
    public static InformationSpan Full(Cid cid, string mediaType = "application/octet-stream")
        => new(cid, 0, cid.SizeBytes, mediaType);
}

public interface IInformationStore
{
    ValueTask<Cid> PutAsync(Stream content, CancellationToken ct = default);

    ValueTask<Cid> PutBytesAsync(ReadOnlyMemory<byte> payload, CancellationToken ct = default);

    ValueTask<Stream> OpenReadAsync(Cid cid, long offset = 0, long? length = null, CancellationToken ct = default);

    ValueTask<bool> ExistsAsync(Cid cid, CancellationToken ct = default);
}
