using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace IntoChat.Capabilities.Mesh;

[GenerateSerializer, Immutable]
public readonly record struct ShardCid
{
    public const int HexLength = 64;

    [Id(0)]
    public string Value { get; }

    [JsonConstructor]
    public ShardCid(string value)
    {
        if (!IsValidHex(value))
        {
            throw new ArgumentException("A ShardCid must be a 64-character lowercase hexadecimal SHA-256 digest.", nameof(value));
        }

        Value = value;
    }

    public static ShardCid Compute(ReadOnlySpan<byte> ciphertext)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(ciphertext, hash);
        return new ShardCid(Convert.ToHexStringLower(hash));
    }

    public static ShardCid Parse(string value) => new(value);

    public static bool TryParse(string? value, out ShardCid cid)
    {
        if (IsValidHex(value))
        {
            cid = new ShardCid(value!);
            return true;
        }

        cid = default;
        return false;
    }

    public static bool IsValidHex(string? value)
    {
        if (value is null || value.Length != HexLength)
        {
            return false;
        }

        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            if (!((ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f')))
            {
                return false;
            }
        }

        return true;
    }

    public override string ToString() => Value ?? string.Empty;
}
