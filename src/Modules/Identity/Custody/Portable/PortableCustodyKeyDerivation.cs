using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;

namespace IntoChat.OS.Host.Custody.Portable;

internal static class PortableCustodyKeyDerivation
{
    internal const int SaltBytes = 32;

    internal static void ValidateKdfFloor(int memoryKiB, int iterations, int parallelism, bool enforceProductionFloor)
    {
        var minMem = enforceProductionFloor
            ? PortableCustodyKdfParameters.ProductionMinMemoryKiB
            : PortableCustodyKdfParameters.TestingMinMemoryKiB;
        if (memoryKiB < minMem || iterations < 1 || parallelism < 1)
        {
            throw new CryptographicException($"Argon2id parameters (m={memoryKiB} KiB, t={iterations}, p={parallelism}) are below the required security floor ({minMem} KiB).");
        }
    }

    internal static byte[] DeriveCombinedMasterKey(
        string passphrase, byte[] argon2Salt, int memoryKiB, int iterations, int parallelism,
        IFido2HmacSecretProvider? fido2Provider, byte[]? fido2CredentialId, byte[]? fido2Salt, ReadOnlySpan<byte> fido2Pin, string rpId)
    {
        var passBytes = Encoding.UTF8.GetBytes(passphrase);
        var argon2Key = new byte[32];
        byte[]? fidoSecret = null;
        try
        {
            GenerateArgon2Id(passBytes, argon2Salt, memoryKiB, iterations, parallelism, argon2Key);
            if (fido2CredentialId is not { Length: > 0 })
            {
                return HKDF.DeriveKey(HashAlgorithmName.SHA256, argon2Key, 32, salt: argon2Salt, info: "intochat-portable-argon2id-only-v1"u8.ToArray());
            }

            fidoSecret = ReadFidoSecret(fido2Provider, fido2CredentialId, fido2Salt, fido2Pin, rpId);
            return CombineArgonAndFido(argon2Key, fidoSecret, argon2Salt);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passBytes);
            CryptographicOperations.ZeroMemory(argon2Key);
            if (fidoSecret is not null) { CryptographicOperations.ZeroMemory(fidoSecret); }
        }
    }

    private static void GenerateArgon2Id(byte[] passBytes, byte[] salt, int memoryKiB, int iterations, int parallelism, byte[] output)
    {
        var argonParams = new Argon2Parameters.Builder(Argon2Parameters.Argon2id)
            .WithVersion(Argon2Parameters.Version13)
            .WithSalt(salt)
            .WithMemoryAsKB(memoryKiB)
            .WithIterations(iterations)
            .WithParallelism(parallelism)
            .Build();
        var generator = new Argon2BytesGenerator();
        generator.Init(argonParams);
        generator.GenerateBytes(passBytes, output, 0, output.Length);
    }

    private static byte[] ReadFidoSecret(
        IFido2HmacSecretProvider? fido2Provider,
        byte[] fido2CredentialId,
        byte[]? fido2Salt,
        ReadOnlySpan<byte> fido2Pin,
        string rpId)
    {
        if (fido2Provider is null || fido2Salt is not { Length: SaltBytes })
        {
            throw new CryptographicException("FIDO2 credential requires a valid 32-byte hmac-secret salt and provider.");
        }

        var fidoSecret = fido2Provider.GetHmacSecret32(rpId, fido2CredentialId, fido2Salt, fido2Pin);
        if (fidoSecret.Length != 32)
        {
            throw new CryptographicException("FIDO2 provider returned invalid hmac-secret length.");
        }

        return fidoSecret;
    }

    private static byte[] CombineArgonAndFido(byte[] argon2Key, byte[] fidoSecret, byte[] argon2Salt)
    {
        var combinedIkm = new byte[64];
        try
        {
            argon2Key.CopyTo(combinedIkm, 0);
            fidoSecret.CopyTo(combinedIkm, 32);
            return HKDF.DeriveKey(HashAlgorithmName.SHA256, combinedIkm, 32, salt: argon2Salt, info: "intochat-portable-fido2-argon2id-v1"u8.ToArray());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(combinedIkm);
        }
    }

    internal static byte[] ComputeKeyCheckTag(ReadOnlySpan<byte> rootKey, ReadOnlySpan<byte> argon2Salt, byte[]? fido2Salt)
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

    internal static void DeriveAccountKey(ReadOnlySpan<byte> root, string accountId, Span<byte> destination)
    {
        var info = Encoding.UTF8.GetBytes($"portable-custody-v1|{accountId}");
        HKDF.DeriveKey(HashAlgorithmName.SHA256, root, destination, salt: default, info: info);
    }

    internal static byte[] BuildAad(string accountId, string context)
        => Encoding.UTF8.GetBytes($"portable-custody-aad-v1|{accountId}|{context}");
}
