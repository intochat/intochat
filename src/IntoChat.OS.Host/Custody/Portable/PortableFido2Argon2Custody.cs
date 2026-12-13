using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Cryptography;
using DigitalBrain.Identity.Local.Custody;
using IntoChat.OS.Host.Custody.Ephemeral;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;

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
    public const int ProductionMinMemoryKiB = 262_144; // 256 MiB
    public const int TestingMinMemoryKiB = 8_192; // 8 MiB fast unit-test floor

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

/// <summary>
/// Mode B (<c>intochat.mode=portable</c>) Travel Brain USB-C SSD master-key custody:
/// derives a 256-bit motherboard-independent master key at boot from an owner passphrase hardened with
/// high-memory <c>Argon2id</c> (<c>m &gt;= 256 MiB, t=4, p=4</c> in production) combined via <c>HKDF-SHA256</c>
/// with an optional hardware CTAP2 FIDO2 <c>hmac-secret</c> token assertion, pinning the derived key in
/// non-swappable <see cref="PinnedSecretBuffer"/> (<c>mlock</c> / <c>VirtualLock</c>) RAM.
/// </summary>
public sealed class PortableFido2Argon2Custody : IMasterKeyCustody, IDisposable
{
    public const string DefaultRelyingPartyId = "sovereign.intochat.os";
    private const int SaltBytes = 32;
    private static ReadOnlySpan<byte> Magic => "ICP2"u8;

    private readonly PinnedSecretBuffer _masterKey;
    private readonly PortableCustodyHeader _header;

    private PortableFido2Argon2Custody(PinnedSecretBuffer masterKey, PortableCustodyHeader header)
    {
        _masterKey = masterKey;
        _header = header;
    }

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
        ValidateKdfFloor(kdf.MemoryKiB, kdf.Iterations, kdf.Parallelism, enforceProductionFloor);

        var argon2Salt = RandomNumberGenerator.GetBytes(SaltBytes);
        byte[]? fido2Salt = null;
        byte[]? resolvedCredId = fido2CredentialId;

        if (fido2Provider is not null)
        {
            resolvedCredId ??= fido2Provider.EnrollCredential(rpId, fido2Pin).CredentialId;
            fido2Salt = RandomNumberGenerator.GetBytes(SaltBytes);
        }

        var rootKey = DeriveCombinedMasterKey(
            passphrase,
            argon2Salt,
            kdf.MemoryKiB,
            kdf.Iterations,
            kdf.Parallelism,
            fido2Provider,
            resolvedCredId,
            fido2Salt,
            fido2Pin,
            rpId);

        try
        {
            var checkTag = ComputeKeyCheckTag(rootKey, argon2Salt, fido2Salt);
            var header = new PortableCustodyHeader(
                Argon2Salt: argon2Salt,
                MemoryKiB: kdf.MemoryKiB,
                Iterations: kdf.Iterations,
                Parallelism: kdf.Parallelism,
                Fido2CredentialId: resolvedCredId,
                Fido2Salt: fido2Salt,
                KeyCheckTag: checkTag);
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
        if (header.Argon2Salt is not { Length: SaltBytes } || header.KeyCheckTag is not { Length: 32 })
        {
            throw new CryptographicException("Portable custody header is malformed or truncated.");
        }

        ValidateKdfFloor(header.MemoryKiB, header.Iterations, header.Parallelism, enforceProductionFloor);

        if (header.Fido2CredentialId is { Length: > 0 } && fido2Provider is null)
        {
            throw new CryptographicException("This Portable Brain requires its enrolled FIDO2 security key to unlock.");
        }

        var rootKey = DeriveCombinedMasterKey(
            passphrase ?? string.Empty,
            header.Argon2Salt,
            header.MemoryKiB,
            header.Iterations,
            header.Parallelism,
            fido2Provider,
            header.Fido2CredentialId,
            header.Fido2Salt,
            fido2Pin,
            rpId);

        try
        {
            var expectedTag = ComputeKeyCheckTag(rootKey, header.Argon2Salt, header.Fido2Salt);
            if (!CryptographicOperations.FixedTimeEquals(expectedTag, header.KeyCheckTag))
            {
                throw new CryptographicException("Invalid passphrase or wrong FIDO2 security key for Portable Brain custody.");
            }

            return new PortableFido2Argon2Custody(new PinnedSecretBuffer(rootKey), header);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(rootKey);
        }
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
            DeriveAccountKey(root, accountId, derived);
            try
            {
                var aad = BuildAad(accountId, context);
                var output = new byte[Magic.Length + Aead.NonceSize + Aead.TagSize + secret.Length];
                Magic.CopyTo(output.AsSpan(0, Magic.Length));
                var nonce = output.AsSpan(Magic.Length, Aead.NonceSize);
                RandomNumberGenerator.Fill(nonce);
                var tag = output.AsSpan(Magic.Length + Aead.NonceSize, Aead.TagSize);
                var cipher = output.AsSpan(Magic.Length + Aead.NonceSize + Aead.TagSize);
                Aead.Encrypt(derived, nonce, secret, cipher, tag, aad);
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
            DeriveAccountKey(root, accountId, derived);
            try
            {
                var aad = BuildAad(accountId, context);
                var nonce = wrapped.AsSpan(Magic.Length, Aead.NonceSize);
                var tag = wrapped.AsSpan(Magic.Length + Aead.NonceSize, Aead.TagSize);
                var cipher = wrapped.AsSpan(headerLen);
                var plain = new byte[cipher.Length];
                Aead.Decrypt(derived, nonce, cipher, tag, plain, aad);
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

    private static void ValidateKdfFloor(int memoryKiB, int iterations, int parallelism, bool enforceProductionFloor)
    {
        var minMem = enforceProductionFloor
            ? PortableCustodyKdfParameters.ProductionMinMemoryKiB
            : PortableCustodyKdfParameters.TestingMinMemoryKiB;
        if (memoryKiB < minMem || iterations < 1 || parallelism < 1)
        {
            throw new CryptographicException($"Argon2id parameters (m={memoryKiB} KiB, t={iterations}, p={parallelism}) are below the required security floor ({minMem} KiB).");
        }
    }

    private static byte[] DeriveCombinedMasterKey(
        string passphrase,
        byte[] argon2Salt,
        int memoryKiB,
        int iterations,
        int parallelism,
        IFido2HmacSecretProvider? fido2Provider,
        byte[]? fido2CredentialId,
        byte[]? fido2Salt,
        ReadOnlySpan<byte> fido2Pin,
        string rpId)
    {
        var passBytes = Encoding.UTF8.GetBytes(passphrase);
        var argon2Key = new byte[32];
        byte[]? fidoSecret = null;
        byte[]? combinedIkm = null;

        try
        {
            var argonParams = new Argon2Parameters.Builder(Argon2Parameters.Argon2id)
                .WithVersion(Argon2Parameters.Version13)
                .WithSalt(argon2Salt)
                .WithMemoryAsKB(memoryKiB)
                .WithIterations(iterations)
                .WithParallelism(parallelism)
                .Build();
            var generator = new Argon2BytesGenerator();
            generator.Init(argonParams);
            generator.GenerateBytes(passBytes, argon2Key, 0, argon2Key.Length);

            if (fido2CredentialId is { Length: > 0 })
            {
                if (fido2Provider is null || fido2Salt is not { Length: SaltBytes })
                {
                    throw new CryptographicException("FIDO2 credential requires a valid 32-byte hmac-secret salt and provider.");
                }

                fidoSecret = fido2Provider.GetHmacSecret32(rpId, fido2CredentialId, fido2Salt, fido2Pin);
                if (fidoSecret.Length != 32)
                {
                    throw new CryptographicException("FIDO2 provider returned invalid hmac-secret length.");
                }

                combinedIkm = new byte[64];
                argon2Key.CopyTo(combinedIkm, 0);
                fidoSecret.CopyTo(combinedIkm, 32);
                return HKDF.DeriveKey(HashAlgorithmName.SHA256, combinedIkm, 32, salt: argon2Salt, info: "intochat-portable-fido2-argon2id-v1"u8.ToArray());
            }

            return HKDF.DeriveKey(HashAlgorithmName.SHA256, argon2Key, 32, salt: argon2Salt, info: "intochat-portable-argon2id-only-v1"u8.ToArray());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passBytes);
            CryptographicOperations.ZeroMemory(argon2Key);
            if (fidoSecret is not null)
            {
                CryptographicOperations.ZeroMemory(fidoSecret);
            }

            if (combinedIkm is not null)
            {
                CryptographicOperations.ZeroMemory(combinedIkm);
            }
        }
    }

    private static byte[] ComputeKeyCheckTag(ReadOnlySpan<byte> rootKey, ReadOnlySpan<byte> argon2Salt, byte[]? fido2Salt)
    {
        Span<byte> verifierKey = stackalloc byte[32];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, rootKey, verifierKey, salt: default, info: "intochat-portable-keycheck-v1"u8);
        try
        {
            var payload = new byte[argon2Salt.Length + (fido2Salt?.Length ?? 0)];
            argon2Salt.CopyTo(payload);
            fido2Salt?.CopyTo(payload.AsSpan(argon2Salt.Length));
            return HMACSHA256.HashData(verifierKey, payload);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(verifierKey);
        }
    }

    private static void DeriveAccountKey(ReadOnlySpan<byte> root, string accountId, Span<byte> destination)
    {
        var info = Encoding.UTF8.GetBytes($"portable-custody-v1|{accountId}");
        HKDF.DeriveKey(HashAlgorithmName.SHA256, root, destination, salt: default, info: info);
    }

    private static byte[] BuildAad(string accountId, string context)
        => Encoding.UTF8.GetBytes($"portable-custody-aad-v1|{accountId}|{context}");
}
