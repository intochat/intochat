using System.Security.Cryptography;
using System.Text;
using IntoChat.Sdk.Identity.Relay;

namespace IntoChat.Capabilities.Mesh;

public static class PersonalAeadV2
{
    public const byte Version = Aead.Version;
    private const string HkdfInfoPrefix = "personal-aead-v2:epoch-key:";

    public static string BuildAssociatedData(BrainId brainId, long sequence, long revocationEpoch, string streamKey)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sequence);
        ArgumentOutOfRangeException.ThrowIfNegative(revocationEpoch);
        ArgumentException.ThrowIfNullOrWhiteSpace(streamKey);
        return $"personal-aead-v2|{brainId.Value}|{sequence}|{revocationEpoch}|{streamKey}";
    }

    public static byte[] DeriveEpochKey(ReadOnlySpan<byte> masterKey, BrainId brainId, long revocationEpoch)
    {
        ValidateMasterKeyAndEpoch(masterKey, revocationEpoch);
        var epochKey = new byte[Aead.KeySize];
        DeriveEpochKeyCore(masterKey, brainId, revocationEpoch, epochKey);
        return epochKey;
    }

    public static byte[] Seal(
        ReadOnlySpan<byte> masterKey,
        BrainId brainId,
        long sequence,
        long revocationEpoch,
        string streamKey,
        ReadOnlySpan<byte> plaintext)
    {
        ValidateMasterKeyAndEpoch(masterKey, revocationEpoch);
        var associatedData = BuildAssociatedData(brainId, sequence, revocationEpoch, streamKey);
        Span<byte> epochKey = stackalloc byte[Aead.KeySize];
        try
        {
            DeriveEpochKeyCore(masterKey, brainId, revocationEpoch, epochKey);
            return Aead.Seal(epochKey, associatedData, plaintext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(epochKey);
        }
    }

    public static byte[] Open(
        ReadOnlySpan<byte> masterKey,
        BrainId brainId,
        long sequence,
        long revocationEpoch,
        string streamKey,
        ReadOnlySpan<byte> sealedBytes)
    {
        ValidateMasterKeyAndEpoch(masterKey, revocationEpoch);
        var associatedData = BuildAssociatedData(brainId, sequence, revocationEpoch, streamKey);
        Span<byte> epochKey = stackalloc byte[Aead.KeySize];
        try
        {
            DeriveEpochKeyCore(masterKey, brainId, revocationEpoch, epochKey);
            return Aead.Open(epochKey, associatedData, sealedBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(epochKey);
        }
    }

    private static void ValidateMasterKeyAndEpoch(ReadOnlySpan<byte> masterKey, long revocationEpoch)
    {
        if (masterKey.Length < Aead.KeySize)
        {
            throw new ArgumentException($"Master key must be at least {Aead.KeySize} bytes.", nameof(masterKey));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(revocationEpoch);
    }

    private static void DeriveEpochKeyCore(ReadOnlySpan<byte> masterKey, BrainId brainId, long revocationEpoch, Span<byte> destination)
    {
        var info = Encoding.UTF8.GetBytes($"{HkdfInfoPrefix}{brainId.Value}:{revocationEpoch}");
        HKDF.DeriveKey(HashAlgorithmName.SHA256, masterKey, destination, salt: [], info: info);
    }
}
