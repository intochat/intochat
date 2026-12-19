using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Cryptography;
using DigitalBrain.Identity.Local.Custody;

namespace IntoChat.OS.Host.Custody.Tpm2;

public sealed class LinuxTpm2MasterKeyCustody : IHostMasterKeyCustody
{
    public const byte CurrentVersion = 1;
    private const int FixedHeaderPrefixBytes = 4 + 1 + 2 + 2;
    private const int NonceBytes = 12;
    private const int TagBytes = 16;

    private static ReadOnlySpan<byte> Magic => "ICT2"u8;

    private readonly Func<ITpm2Transport> _transportFactory;
    private readonly Func<Tpm2PcrPolicy> _policyProvider;

    public LinuxTpm2MasterKeyCustody(Func<ITpm2Transport>? transportFactory = null, Func<Tpm2PcrPolicy>? policyProvider = null)
    {
        _transportFactory = transportFactory ?? (static () => new DevTpmRm0Transport());
        _policyProvider = policyProvider ?? (static () => DefaultSecureBootPcr7Policy);
    }

    public static Tpm2PcrPolicy DefaultSecureBootPcr7Policy { get; } = new(RawPcrIndices: [7]);

    public MasterKeyCustodyKind Kind => MasterKeyCustodyKind.Tpm;

    public byte[] Wrap(string accountId, string context, byte[] secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(secret);

        var dataKey = RandomNumberGenerator.GetBytes(32);
        try
        {
            var sealedKeyBlob = SealDataKey(dataKey);
            return BuildEnvelope(accountId, context, secret, dataKey, sealedKeyBlob);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dataKey);
        }
    }

    public byte[] Unwrap(string accountId, string context, byte[] wrapped)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(wrapped);

        var (privBlob, pubBlob, cursor) = ParseHeader(wrapped);
        byte[]? dataKey = null;
        try
        {
            dataKey = UnsealDataKey(privBlob, pubBlob);
            if (dataKey.Length != 32)
            {
                throw new CryptographicException("Unsealed TPM 2.0 data key has invalid length.");
            }

            return DecryptSealedEnvelope(dataKey, wrapped.AsSpan(cursor), accountId, context);
        }
        finally
        {
            if (dataKey is not null) { CryptographicOperations.ZeroMemory(dataKey); }
        }
    }

    private static byte[] DecryptSealedEnvelope(byte[] dataKey, ReadOnlySpan<byte> payload, string accountId, string context)
    {
        var plaintext = new byte[payload.Length - NonceBytes - TagBytes];
        Aead.Decrypt(
            dataKey,
            payload[..NonceBytes],
            payload[(NonceBytes + TagBytes)..],
            payload.Slice(NonceBytes, TagBytes),
            plaintext,
            BuildAad(accountId, context));
        return plaintext;
    }

    private Tpm2SealedBlob SealDataKey(byte[] dataKey)
    {
        using var transport = _transportFactory();
        var client = new Tpm2DeviceClient(transport);
        var primary = client.CreatePrimaryStorageKeyP256();
        try
        {
            var blob = client.CreateSealedSecret(primary, dataKey, _policyProvider());
            if (blob.PrivateBlob.Length > ushort.MaxValue || blob.PublicBlob.Length > ushort.MaxValue)
            {
                throw new CryptographicException("TPM 2.0 sealed key object exceeds maximum 64 KiB wire frame.");
            }

            return blob;
        }
        finally
        {
            client.FlushContext(primary);
        }
    }

    private byte[] UnsealDataKey(byte[] privBlob, byte[] pubBlob)
    {
        using var transport = _transportFactory();
        var client = new Tpm2DeviceClient(transport);
        var primary = client.CreatePrimaryStorageKeyP256();
        try
        {
            return client.UnsealSecret(primary, new Tpm2SealedBlob(privBlob, pubBlob), _policyProvider());
        }
        finally
        {
            client.FlushContext(primary);
        }
    }

    private static byte[] BuildEnvelope(string accountId, string context, byte[] secret, byte[] dataKey, Tpm2SealedBlob blob)
    {
        var totalLen = FixedHeaderPrefixBytes + blob.PrivateBlob.Length + blob.PublicBlob.Length + NonceBytes + TagBytes + secret.Length;
        var output = new byte[totalLen];
        Magic.CopyTo(output.AsSpan(0, 4));
        output[4] = CurrentVersion;
        BinaryPrimitives.WriteUInt16BigEndian(output.AsSpan(5, 2), (ushort)blob.PrivateBlob.Length);
        BinaryPrimitives.WriteUInt16BigEndian(output.AsSpan(7, 2), (ushort)blob.PublicBlob.Length);

        var cursor = FixedHeaderPrefixBytes;
        blob.PrivateBlob.CopyTo(output.AsSpan(cursor, blob.PrivateBlob.Length));
        cursor += blob.PrivateBlob.Length;
        blob.PublicBlob.CopyTo(output.AsSpan(cursor, blob.PublicBlob.Length));
        cursor += blob.PublicBlob.Length;

        var nonce = output.AsSpan(cursor, NonceBytes);
        RandomNumberGenerator.Fill(nonce);
        var tag = output.AsSpan(cursor + NonceBytes, TagBytes);
        var ciphertext = output.AsSpan(cursor + NonceBytes + TagBytes, secret.Length);
        Aead.Encrypt(dataKey, nonce, secret, ciphertext, tag, BuildAad(accountId, context));
        return output;
    }

    private static (byte[] PrivBlob, byte[] PubBlob, int CipherCursor) ParseHeader(byte[] wrapped)
    {
        if (wrapped.Length < FixedHeaderPrefixBytes + NonceBytes + TagBytes || !wrapped.AsSpan(0, 4).SequenceEqual(Magic))
        {
            throw new CryptographicException("Wrapped secret does not carry a valid ICT2 Linux TPM 2.0 header.");
        }

        if (wrapped[4] != CurrentVersion)
        {
            throw new CryptographicException($"Unsupported ICT2 Linux TPM 2.0 envelope version {wrapped[4]}.");
        }

        var privLen = BinaryPrimitives.ReadUInt16BigEndian(wrapped.AsSpan(5, 2));
        var pubLen = BinaryPrimitives.ReadUInt16BigEndian(wrapped.AsSpan(7, 2));
        if (privLen == 0 || pubLen == 0 || wrapped.Length < FixedHeaderPrefixBytes + privLen + pubLen + NonceBytes + TagBytes)
        {
            throw new CryptographicException("Wrapped ICT2 Linux TPM 2.0 envelope is truncated.");
        }

        var cursor = FixedHeaderPrefixBytes;
        var privBlob = wrapped.AsSpan(cursor, privLen).ToArray();
        cursor += privLen;
        var pubBlob = wrapped.AsSpan(cursor, pubLen).ToArray();
        return (privBlob, pubBlob, cursor + pubLen);
    }

    internal static byte[] BuildAad(string accountId, string context)
        => Encoding.UTF8.GetBytes($"tpm2-v1|{accountId}|{context}");
}
