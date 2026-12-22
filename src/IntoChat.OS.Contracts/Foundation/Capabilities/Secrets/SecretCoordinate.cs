using System.Security.Cryptography;
using System.Text;

namespace DigitalBrain.Capabilities.Secrets;

public static class SecretCoordinate
{
    public const string DefaultPrefix = "db";

    public const string DefaultOwnerKind = "owner";

    public static string Format(string deploymentId, string ownerId, string name, string ownerKind = DefaultOwnerKind, string prefix = DefaultPrefix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deploymentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var normalizedPrefix = NormalizeToken(prefix, DefaultPrefix, 8);
        var kind = NormalizeToken(ownerKind, DefaultOwnerKind, 16);
        var depHash = HashHex(deploymentId, 8);
        var ownerHash = HashHex(ownerId, 16);
        var nameHash = HashHex(name, 16);
        return $"{normalizedPrefix}-{depHash}-{kind}-{ownerHash}-{nameHash}";
    }

    public static string OwnerPrefix(string deploymentId, string ownerId, string ownerKind = DefaultOwnerKind, string prefix = DefaultPrefix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deploymentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        var normalizedPrefix = NormalizeToken(prefix, DefaultPrefix, 8);
        var kind = NormalizeToken(ownerKind, DefaultOwnerKind, 16);
        var depHash = HashHex(deploymentId, 8);
        var ownerHash = HashHex(ownerId, 16);
        return $"{normalizedPrefix}-{depHash}-{kind}-{ownerHash}-";
    }

    public static string FormatAad(string deploymentId, string ownerId, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deploymentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return $"vault-secret|v1|{deploymentId.Length}:{deploymentId}|{ownerId.Length}:{ownerId}|{name.Length}:{name}";
    }

    private static string NormalizeToken(string? raw, string fallback, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        Span<char> buffer = stackalloc char[Math.Min(raw.Length, maxLength)];
        var length = 0;
        foreach (var ch in raw)
        {
            if (length >= buffer.Length)
            {
                break;
            }

            if (char.IsAsciiLetterOrDigit(ch))
            {
                buffer[length++] = char.ToLowerInvariant(ch);
            }
        }

        return length == 0 ? fallback : new string(buffer[..length]);
    }

    private static string HashHex(string input, int hexChars)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(input), hash);
        return Convert.ToHexString(hash[..(hexChars / 2)]).ToLowerInvariant();
    }
}
