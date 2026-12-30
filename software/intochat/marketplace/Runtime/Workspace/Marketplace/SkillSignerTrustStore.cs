using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

internal interface ISkillSignerTrustStore
{
    bool IsTrustedSigner(string publisher, ReadOnlySpan<byte> publicKey32, out string? error);
}

internal sealed class InMemorySkillSignerTrustStore : ISkillSignerTrustStore
{
    public static ISkillSignerTrustStore Empty { get; } = new EmptySkillSignerTrustStore();

    private readonly Lock _gate = new();
    private readonly Dictionary<string, List<byte[]>> _publisherKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<byte[]> _evalAuthorityKeys = [];
    private readonly List<byte[]> _revokedKeys = [];

    public static InMemorySkillSignerTrustStore ForSinglePublisherKey(string publisher, ReadOnlySpan<byte> publicKey32)
    {
        var store = new InMemorySkillSignerTrustStore();
        store.TrustPublisherKey(publisher, publicKey32);
        return store;
    }

    public static InMemorySkillSignerTrustStore FromConfiguration(IConfigurationSection? section)
    {
        var store = new InMemorySkillSignerTrustStore();
        if (section is null || !section.Exists())
        {
            return store;
        }

        foreach (var publisherSection in section.GetSection("Publishers").GetChildren())
        {
            var publisher = NormalizePublisher(publisherSection.Key);
            if (string.IsNullOrEmpty(publisher)) { continue; }
            foreach (var keyHex in EnumerateConfiguredKeys(publisherSection))
            {
                if (TryParsePublicKeyHex(keyHex, out var keyBytes))
                {
                    store.TrustPublisherKey(publisher, keyBytes);
                }
            }
        }

        foreach (var keyHex in EnumerateConfiguredKeys(section.GetSection("EvalAuthorities")))
        {
            if (TryParsePublicKeyHex(keyHex, out var keyBytes))
            {
                store.TrustEvalAuthorityKey(keyBytes);
            }
        }

        foreach (var keyHex in EnumerateConfiguredKeys(section.GetSection("RevokedKeys")))
        {
            if (TryParsePublicKeyHex(keyHex, out var keyBytes))
            {
                store.RevokeKey(keyBytes);
            }
        }

        return store;
    }

    public void TrustPublisherKey(string publisher, ReadOnlySpan<byte> publicKey32)
    {
        var canonical = NormalizePublisher(publisher);
        if (string.IsNullOrEmpty(canonical))
        {
            throw new ArgumentException("Publisher name is required.", nameof(publisher));
        }

        ValidatePublicKeyLength(publicKey32, nameof(publicKey32));
        lock (_gate)
        {
            if (!_publisherKeys.TryGetValue(canonical, out var keys))
            {
                keys = [];
                _publisherKeys[canonical] = keys;
            }

            if (!ContainsKey(keys, publicKey32))
            {
                keys.Add(publicKey32.ToArray());
            }
        }
    }

    public void TrustPublisherKeyHex(string publisher, string publicKeyHex)
    {
        if (!TryParsePublicKeyHex(publicKeyHex, out var keyBytes))
        {
            throw new ArgumentException("Ed25519 public key must be a 64-character hex string.", nameof(publicKeyHex));
        }

        TrustPublisherKey(publisher, keyBytes);
    }

    public void TrustEvalAuthorityKey(ReadOnlySpan<byte> publicKey32)
    {
        ValidatePublicKeyLength(publicKey32, nameof(publicKey32));
        lock (_gate)
        {
            if (!ContainsKey(_evalAuthorityKeys, publicKey32))
            {
                _evalAuthorityKeys.Add(publicKey32.ToArray());
            }
        }
    }

    public void TrustEvalAuthorityKeyHex(string publicKeyHex)
    {
        if (!TryParsePublicKeyHex(publicKeyHex, out var keyBytes))
        {
            throw new ArgumentException("Ed25519 public key must be a 64-character hex string.", nameof(publicKeyHex));
        }

        TrustEvalAuthorityKey(keyBytes);
    }

    public void RevokeKey(ReadOnlySpan<byte> publicKey32)
    {
        ValidatePublicKeyLength(publicKey32, nameof(publicKey32));
        lock (_gate)
        {
            if (!ContainsKey(_revokedKeys, publicKey32))
            {
                _revokedKeys.Add(publicKey32.ToArray());
            }
        }
    }

    public void RevokeKeyHex(string publicKeyHex)
    {
        if (!TryParsePublicKeyHex(publicKeyHex, out var keyBytes))
        {
            throw new ArgumentException("Ed25519 public key must be a 64-character hex string.", nameof(publicKeyHex));
        }

        RevokeKey(keyBytes);
    }

    public bool IsTrustedSigner(string publisher, ReadOnlySpan<byte> publicKey32, out string? error)
    {
        var canonical = NormalizePublisher(publisher);
        if (string.IsNullOrEmpty(canonical))
        {
            error = "SkillBundle manifest publisher is missing.";
            return false;
        }

        if (publicKey32.Length != SkillBundleSigning.PublicKeyBytes)
        {
            error = $"Ed25519 signer public key must be {SkillBundleSigning.PublicKeyBytes} bytes.";
            return false;
        }

        lock (_gate)
        {
            if (ContainsKey(_revokedKeys, publicKey32))
            {
                error = $"Ed25519 signer public key for publisher '{canonical}' has been revoked.";
                return false;
            }

            if (_publisherKeys.TryGetValue(canonical, out var keys) && ContainsKey(keys, publicKey32))
            {
                error = null;
                return true;
            }

            if (ContainsKey(_evalAuthorityKeys, publicKey32))
            {
                error = null;
                return true;
            }
        }

        error = $"Untrusted Ed25519 signer public key for publisher '{canonical}'.";
        return false;
    }

    internal static string NormalizePublisher(string? publisher)
        => string.IsNullOrWhiteSpace(publisher) ? string.Empty : publisher.Trim().ToLowerInvariant();

    internal static bool TryParsePublicKeyHex(string? hex, out byte[] keyBytes)
    {
        keyBytes = [];
        if (string.IsNullOrWhiteSpace(hex))
        {
            return false;
        }

        var trimmed = hex.Trim();
        if (trimmed.Length != SkillBundleSigning.PublicKeyBytes * 2 || !trimmed.All(Uri.IsHexDigit))
        {
            return false;
        }

        try
        {
            keyBytes = Convert.FromHexString(trimmed);
            return keyBytes.Length == SkillBundleSigning.PublicKeyBytes;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static IEnumerable<string> EnumerateConfiguredKeys(IConfigurationSection section)
    {
        if (!string.IsNullOrWhiteSpace(section.Value))
        {
            foreach (var part in section.Value.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                yield return part;
            }
        }

        foreach (var child in section.GetChildren())
        {
            if (!string.IsNullOrWhiteSpace(child.Value))
            {
                foreach (var part in child.Value.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    yield return part;
                }
            }
        }
    }

    private static bool ContainsKey(List<byte[]> keys, ReadOnlySpan<byte> candidate)
    {
        for (var i = 0; i < keys.Count; i++)
        {
            if (CryptographicOperations.FixedTimeEquals(keys[i], candidate))
            {
                return true;
            }
        }

        return false;
    }

    private static void ValidatePublicKeyLength(ReadOnlySpan<byte> publicKey32, string paramName)
    {
        if (publicKey32.Length != SkillBundleSigning.PublicKeyBytes)
        {
            throw new ArgumentException($"Ed25519 public key must be {SkillBundleSigning.PublicKeyBytes} bytes.", paramName);
        }
    }

    private sealed class EmptySkillSignerTrustStore : ISkillSignerTrustStore
    {
        public bool IsTrustedSigner(string publisher, ReadOnlySpan<byte> publicKey32, out string? error)
        {
            var canonical = NormalizePublisher(publisher);
            error = string.IsNullOrEmpty(canonical)
                ? "SkillBundle manifest publisher is missing."
                : $"Untrusted Ed25519 signer public key for publisher '{canonical}': no trusted keys are configured.";
            return false;
        }
    }
}
