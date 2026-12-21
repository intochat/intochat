using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using DigitalBrain.Serialization;

namespace DigitalBrain.Information;

[JsonConverter(typeof(ParsableStringJsonConverter<Cid>))]
public readonly record struct Cid : IParsable<Cid>
{
    public const int HexLength = 64;

    public Cid(string sha256Hex, long sizeBytes = 0)
    {
        if (!IsValidHex(sha256Hex))
        {
            throw new ArgumentException("Cid requires a 64-character lowercase SHA-256 hex digest.", nameof(sha256Hex));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(sizeBytes);
        Sha256Hex = sha256Hex;
        SizeBytes = sizeBytes;
    }

    public string Sha256Hex { get; }

    public long SizeBytes { get; }

    public static Cid Compute(ReadOnlySpan<byte> data)
    {
        Span<byte> digest = stackalloc byte[32];
        _ = SHA256.HashData(data, digest);
        return new Cid(Convert.ToHexStringLower(digest), data.Length);
    }

    public static Cid Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, provider, out var cid) ? cid : throw new FormatException($"'{s}' is not a valid Cid.");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out Cid result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(s)) { return false; }
        var sep = s.IndexOf(':', StringComparison.Ordinal);
        if (sep < 0)
        {
            if (!IsValidHex(s)) { return false; }
            result = new Cid(s);
            return true;
        }

        var hex = s[..sep];
        if (!IsValidHex(hex) || !long.TryParse(s[(sep + 1)..], out var size) || size < 0)
        {
            return false;
        }

        result = new Cid(hex, size);
        return true;
    }

    public static bool IsValidHex([NotNullWhen(true)] string? value)
    {
        if (value is null || value.Length != HexLength) { return false; }
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) { return false; }
        }

        return true;
    }

    public override string ToString()
        => Sha256Hex is null ? string.Empty : (SizeBytes > 0 ? $"{Sha256Hex}:{SizeBytes}" : Sha256Hex);
}

public readonly record struct InformationSpan(
    Cid Cid,
    long Offset,
    int Length,
    string MediaType = "application/octet-stream");
