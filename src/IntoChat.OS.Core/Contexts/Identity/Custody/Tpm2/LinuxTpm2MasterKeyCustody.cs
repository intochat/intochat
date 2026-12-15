using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Cryptography;
using DigitalBrain.Identity.Local.Custody;

namespace IntoChat.OS.Host.Custody.Tpm2;

/// <summary>
/// Hardware-backed Linux TPM 2.0 master key custody over <c>/dev/tpmrm0</c> (or <see cref="SwtpmSocketTransport"/>).
/// Seals a fresh 32-byte AES-256-GCM data key per wrapped secret inside a non-exportable TPM 2.0 P-256 Storage Primary Key
/// (<c>TPMA_OBJECT_FIXEDTPM | FIXEDPARENT</c>) bound to raw PCR 7 (UEFI Secure Boot) and optional signed PCR 11
/// (<c>TPM2_PolicyAuthorize</c> UKI measurement).
/// Wire format:
/// <c>'ICT2' (4B) | version=1 (1B) | tpmPrivateLen (2B BE) | tpmPublicLen (2B BE) | tpmPrivate | tpmPublic | nonce (12B) | tag (16B) | ciphertext</c>
/// </summary>
public sealed class LinuxTpm2MasterKeyCustody : IMasterKeyCustody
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

    public byte[] Wrap(string accountId, string context, byte[] secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(secret);

        var dataKey = RandomNumberGenerator.GetBytes(32);
        try
        {
            Tpm2SealedBlob sealedKeyBlob;
            using (var transport = _transportFactory())
            {
                var client = new Tpm2DeviceClient(transport);
                var primary = client.CreatePrimaryStorageKeyP256();
                try
                {
                    sealedKeyBlob = client.CreateSealedSecret(primary, dataKey, _policyProvider());
                }
                finally
                {
                    client.FlushContext(primary);
                }
            }

            if (sealedKeyBlob.PrivateBlob.Length > ushort.MaxValue || sealedKeyBlob.PublicBlob.Length > ushort.MaxValue)
            {
                throw new CryptographicException("TPM 2.0 sealed key object exceeds maximum 64 KiB wire frame.");
            }

            var aad = BuildAad(accountId, context);
            var totalLen = FixedHeaderPrefixBytes
                + sealedKeyBlob.PrivateBlob.Length
                + sealedKeyBlob.PublicBlob.Length
                + NonceBytes
                + TagBytes
                + secret.Length;
            var output = new byte[totalLen];

            Magic.CopyTo(output.AsSpan(0, 4));
            output[4] = CurrentVersion;
            BinaryPrimitives.WriteUInt16BigEndian(output.AsSpan(5, 2), (ushort)sealedKeyBlob.PrivateBlob.Length);
            BinaryPrimitives.WriteUInt16BigEndian(output.AsSpan(7, 2), (ushort)sealedKeyBlob.PublicBlob.Length);

            var cursor = FixedHeaderPrefixBytes;
            sealedKeyBlob.PrivateBlob.CopyTo(output.AsSpan(cursor, sealedKeyBlob.PrivateBlob.Length));
            cursor += sealedKeyBlob.PrivateBlob.Length;

            sealedKeyBlob.PublicBlob.CopyTo(output.AsSpan(cursor, sealedKeyBlob.PublicBlob.Length));
            cursor += sealedKeyBlob.PublicBlob.Length;

            var nonce = output.AsSpan(cursor, NonceBytes);
            RandomNumberGenerator.Fill(nonce);
            cursor += NonceBytes;

            var tag = output.AsSpan(cursor, TagBytes);
            cursor += TagBytes;

            var ciphertext = output.AsSpan(cursor, secret.Length);
            Aead.Encrypt(dataKey, nonce, secret, ciphertext, tag, aad);
            return output;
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

        if (wrapped.Length < FixedHeaderPrefixBytes + NonceBytes + TagBytes
            || !wrapped.AsSpan(0, 4).SequenceEqual(Magic))
        {
            throw new CryptographicException("Wrapped secret does not carry a valid ICT2 Linux TPM 2.0 header.");
        }

        var version = wrapped[4];
        if (version != CurrentVersion)
        {
            throw new CryptographicException($"Unsupported ICT2 Linux TPM 2.0 envelope version {version}.");
        }

        var privLen = BinaryPrimitives.ReadUInt16BigEndian(wrapped.AsSpan(5, 2));
        var pubLen = BinaryPrimitives.ReadUInt16BigEndian(wrapped.AsSpan(7, 2));
        var minTotal = FixedHeaderPrefixBytes + privLen + pubLen + NonceBytes + TagBytes;
        if (privLen == 0 || pubLen == 0 || wrapped.Length < minTotal)
        {
            throw new CryptographicException("Wrapped ICT2 Linux TPM 2.0 envelope is truncated.");
        }

        var cursor = FixedHeaderPrefixBytes;
        var privBlob = wrapped.AsSpan(cursor, privLen).ToArray();
        cursor += privLen;
        var pubBlob = wrapped.AsSpan(cursor, pubLen).ToArray();
        cursor += pubLen;

        var nonce = wrapped.AsSpan(cursor, NonceBytes);
        cursor += NonceBytes;
        var tag = wrapped.AsSpan(cursor, TagBytes);
        cursor += TagBytes;
        var ciphertext = wrapped.AsSpan(cursor);

        byte[]? dataKey = null;
        try
        {
            using (var transport = _transportFactory())
            {
                var client = new Tpm2DeviceClient(transport);
                var primary = client.CreatePrimaryStorageKeyP256();
                try
                {
                    dataKey = client.UnsealSecret(primary, new Tpm2SealedBlob(privBlob, pubBlob), _policyProvider());
                }
                finally
                {
                    client.FlushContext(primary);
                }
            }

            if (dataKey.Length != 32)
            {
                throw new CryptographicException("Unsealed TPM 2.0 data key has invalid length.");
            }

            var plaintext = new byte[ciphertext.Length];
            Aead.Decrypt(dataKey, nonce, ciphertext, tag, plaintext, BuildAad(accountId, context));
            return plaintext;
        }
        finally
        {
            if (dataKey is not null)
            {
                CryptographicOperations.ZeroMemory(dataKey);
            }
        }
    }

    internal static byte[] BuildAad(string accountId, string context)
        => Encoding.UTF8.GetBytes($"tpm2-v1|{accountId}|{context}");
}
