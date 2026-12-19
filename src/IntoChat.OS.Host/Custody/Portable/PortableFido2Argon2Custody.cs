using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Cryptography;
using DigitalBrain.Identity.Local.Custody;
using IntoChat.OS.Host.Custody.Ephemeral;

namespace IntoChat.OS.Host.Custody.Portable;

public sealed record PortableCustodyHeader(
    byte[] Argon2Salt,
    int MemoryKiB,
    int Iterations,
    int Parallelism,
    byte[]? Fido2CredentialId,
    byte[]? Fido2Salt,
    byte[] KeyCheckTag);

public sealed record PortableCustodyKdfParameters(
    int MemoryKiB,
    int Iterations,
    int Parallelism)
{
    public const int ProductionMinMemoryKiB = 262_144;
    public const int TestingMinMemoryKiB = 8_192;

    public static PortableCustodyKdfParameters ProductionDefault { get; } = new(
        MemoryKiB: ProductionMinMemoryKiB,
        Iterations: 4,
        Parallelism: 4);

    public static PortableCustodyKdfParameters ForTesting(int memoryKiB = 16_384, int iterations = 2, int parallelism = 2)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(memoryKiB, TestingMinMemoryKiB);
        ArgumentOutOfRangeException.ThrowIfLessThan(iterations, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(parallelism, 1);
        return new PortableCustodyKdfParameters(memoryKiB, iterations, parallelism);
    }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(PortableCustodyHeader))]
internal sealed partial class PortableCustodyJsonContext : JsonSerializerContext;

public sealed class PortableFido2Argon2Custody : IHostMasterKeyCustody, IDisposable
{
    public const string DefaultRelyingPartyId = "sovereign.intochat.os";
    private static ReadOnlySpan<byte> Magic => "ICP2"u8;

    private readonly PinnedSecretBuffer _masterKey;
    private readonly PortableCustodyHeader _header;

    private PortableFido2Argon2Custody(PinnedSecretBuffer masterKey, PortableCustodyHeader header)
    {
        _masterKey = masterKey;
        _header = header;
    }

    public MasterKeyCustodyKind Kind => MasterKeyCustodyKind.PortableFido2;
    public PortableCustodyHeader Header => _header;

    public static PortableFido2Argon2Custody EnrollNew(
        string passphrase,
        PortableCustodyKdfParameters? kdfParameters = null,
        IFido2HmacSecretProvider? fido2Provider = null,
        byte[]? fido2CredentialId = null,
        ReadOnlySpan<byte> fido2Pin = default,
        string rpId = DefaultRelyingPartyId,
        bool enforceProductionFloor = true)
    {
        if (string.IsNullOrEmpty(passphrase) || passphrase.Length < 12)
        {
            throw new ArgumentException("Portable Sovereign OS custody requires a passphrase of at least 12 characters.", nameof(passphrase));
        }

        var kdf = kdfParameters ?? PortableCustodyKdfParameters.ProductionDefault;
        PortableCustodyKeyDerivation.ValidateKdfFloor(kdf.MemoryKiB, kdf.Iterations, kdf.Parallelism, enforceProductionFloor);

        var argon2Salt = RandomNumberGenerator.GetBytes(PortableCustodyKeyDerivation.SaltBytes);
        var resolvedCredId = fido2CredentialId;
        byte[]? fido2Salt = null;
        if (fido2Provider is not null)
        {
            resolvedCredId ??= fido2Provider.EnrollCredential(rpId, fido2Pin).CredentialId;
            fido2Salt = RandomNumberGenerator.GetBytes(PortableCustodyKeyDerivation.SaltBytes);
        }

        return FinalizeEnrollment(passphrase, argon2Salt, kdf, fido2Provider, resolvedCredId, fido2Salt, fido2Pin, rpId);
    }

    private static PortableFido2Argon2Custody FinalizeEnrollment(
        string passphrase,
        byte[] argon2Salt,
        PortableCustodyKdfParameters kdf,
        IFido2HmacSecretProvider? fido2Provider,
        byte[]? resolvedCredId,
        byte[]? fido2Salt,
        ReadOnlySpan<byte> fido2Pin,
        string rpId)
    {
        var rootKey = PortableCustodyKeyDerivation.DeriveCombinedMasterKey(
            passphrase, argon2Salt, kdf.MemoryKiB, kdf.Iterations, kdf.Parallelism,
            fido2Provider, resolvedCredId, fido2Salt, fido2Pin, rpId);
        try
        {
            var checkTag = PortableCustodyKeyDerivation.ComputeKeyCheckTag(rootKey, argon2Salt, fido2Salt);
            var header = new PortableCustodyHeader(argon2Salt, kdf.MemoryKiB, kdf.Iterations, kdf.Parallelism, resolvedCredId, fido2Salt, checkTag);
            return new PortableFido2Argon2Custody(new PinnedSecretBuffer(rootKey), header);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(rootKey);
        }
    }

    public static PortableFido2Argon2Custody Unlock(
        PortableCustodyHeader header,
        string passphrase,
        IFido2HmacSecretProvider? fido2Provider = null,
        ReadOnlySpan<byte> fido2Pin = default,
        string rpId = DefaultRelyingPartyId,
        bool enforceProductionFloor = true)
    {
        ArgumentNullException.ThrowIfNull(header);
        if (header.Argon2Salt is not { Length: PortableCustodyKeyDerivation.SaltBytes } || header.KeyCheckTag is not { Length: 32 })
        {
            throw new CryptographicException("Portable custody header is malformed or truncated.");
        }

        PortableCustodyKeyDerivation.ValidateKdfFloor(header.MemoryKiB, header.Iterations, header.Parallelism, enforceProductionFloor);
        if (header.Fido2CredentialId is { Length: > 0 } && fido2Provider is null)
        {
            throw new CryptographicException("This Portable Brain requires its enrolled FIDO2 security key to unlock.");
        }

        var rootKey = PortableCustodyKeyDerivation.DeriveCombinedMasterKey(
            passphrase ?? string.Empty, header.Argon2Salt, header.MemoryKiB, header.Iterations, header.Parallelism,
            fido2Provider, header.Fido2CredentialId, header.Fido2Salt, fido2Pin, rpId);
        return VerifyDerivedRootKey(rootKey, header);
    }

    private static PortableFido2Argon2Custody VerifyDerivedRootKey(byte[] rootKey, PortableCustodyHeader header)
    {
        try
        {
            var expectedTag = PortableCustodyKeyDerivation.ComputeKeyCheckTag(rootKey, header.Argon2Salt, header.Fido2Salt);
            if (!CryptographicOperations.FixedTimeEquals(expectedTag, header.KeyCheckTag))
            {
                throw new CryptographicException("Invalid passphrase or wrong FIDO2 security key for Portable Brain custody.");
            }

            return new PortableFido2Argon2Custody(new PinnedSecretBuffer(rootKey), header);
        }
        finally { CryptographicOperations.ZeroMemory(rootKey); }
    }

    public string SerializeHeaderJson()
        => JsonSerializer.Serialize(_header, PortableCustodyJsonContext.Default.PortableCustodyHeader);

    public static PortableCustodyHeader DeserializeHeaderJson(string json)
        => JsonSerializer.Deserialize(json, PortableCustodyJsonContext.Default.PortableCustodyHeader)
            ?? throw new CryptographicException("Portable custody header JSON could not be parsed.");

    public byte[] Wrap(string accountId, string context, byte[] secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(secret);
        return _masterKey.UseSecret(root =>
        {
            Span<byte> derived = stackalloc byte[Aead.KeySize];
            PortableCustodyKeyDerivation.DeriveAccountKey(root, accountId, derived);
            try
            {
                var aad = PortableCustodyKeyDerivation.BuildAad(accountId, context);
                var output = new byte[Magic.Length + Aead.NonceSize + Aead.TagSize + secret.Length];
                Magic.CopyTo(output.AsSpan(0, Magic.Length));
                var nonce = output.AsSpan(Magic.Length, Aead.NonceSize);
                RandomNumberGenerator.Fill(nonce);
                Aead.Encrypt(derived, nonce, secret, output.AsSpan(Magic.Length + Aead.NonceSize + Aead.TagSize), output.AsSpan(Magic.Length + Aead.NonceSize, Aead.TagSize), aad);
                return output;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(derived);
            }
        });
    }

    public byte[] Unwrap(string accountId, string context, byte[] wrapped)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(wrapped);
        var headerLen = Magic.Length + Aead.NonceSize + Aead.TagSize;
        if (wrapped.Length < headerLen || !wrapped.AsSpan(0, Magic.Length).SequenceEqual(Magic))
        {
            throw new CryptographicException("Wrapped secret does not carry a valid ICP2 Portable custody header.");
        }

        return _masterKey.UseSecret(root =>
        {
            Span<byte> derived = stackalloc byte[Aead.KeySize];
            PortableCustodyKeyDerivation.DeriveAccountKey(root, accountId, derived);
            try
            {
                var aad = PortableCustodyKeyDerivation.BuildAad(accountId, context);
                var plain = new byte[wrapped.Length - headerLen];
                Aead.Decrypt(derived, wrapped.AsSpan(Magic.Length, Aead.NonceSize), wrapped.AsSpan(headerLen), wrapped.AsSpan(Magic.Length + Aead.NonceSize, Aead.TagSize), plain, aad);
                return plain;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(derived);
            }
        });
    }

    public void Zeroize() => _masterKey.Zeroize();
    public void Dispose() => _masterKey.Dispose();
}
