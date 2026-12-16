using System.Buffers.Binary;
using System.Security.Cryptography;
using DigitalBrain.Cryptography;
using DigitalBrain.Identity.Local.Custody;

namespace IntoChat.OS.Host.Custody.PinVault;

/// <summary>
/// Machine-bound <c>PIN_VAULT_WRAP</c> outer envelope wrapper (<c>wrap</c> / <c>unwrap</c> over <c>stdin</c> / <c>stdout</c>).
/// Generates a fresh 256-bit data encryption key per <see cref="Wrap"/>, seals the payload with
/// <see cref="Aead"/> (AES-256-GCM), and wraps the data key under <see cref="IMasterKeyCustody"/>.
/// Tampering, wrong hardware/PCR/FIDO2 state, or malformed frames throw <see cref="CryptographicException"/>
/// with zero payload echo.
/// </summary>
public sealed class CustodyEnvelopeWrapper
{
    public const string DefaultAccountId = "pin-vault";
    public const string DefaultContext = "pin-vault-outer-wrap-v1";
    public const int MaxPayloadBytes = 16 * 1024 * 1024;
    public const int MaxWrappedKeyBytes = 64 * 1024;
    public const int MaxEnvelopeBytes = 5 + 4 + MaxWrappedKeyBytes + 1 + Aead.NonceSize + Aead.TagSize + MaxPayloadBytes;

    private static ReadOnlySpan<byte> Magic => "ICPV1"u8;
    private const int HeaderPrefixBytes = 5 + 4; // Magic (5B) + BE32 wrappedKeyLength (4B)

    private readonly IMasterKeyCustody _custody;
    private readonly string _accountId;
    private readonly string _context;

    public CustodyEnvelopeWrapper(
        IMasterKeyCustody custody,
        string accountId = DefaultAccountId,
        string context = DefaultContext)
    {
        _custody = custody ?? throw new ArgumentNullException(nameof(custody));
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(context);
        _accountId = accountId;
        _context = context;
    }

    public byte[] Wrap(ReadOnlySpan<byte> payload)
    {
        if (payload.IsEmpty)
        {
            throw new CryptographicException("PIN_VAULT_WRAP wrap input cannot be empty.");
        }

        if (payload.Length > MaxPayloadBytes)
        {
            throw new CryptographicException("PIN_VAULT_WRAP wrap input exceeds maximum allowed envelope size.");
        }

        var dataKey = Aead.NewKey();
        try
        {
            var wrappedKey = _custody.Wrap(_accountId, _context, dataKey);
            if (wrappedKey.Length == 0 || wrappedKey.Length > MaxWrappedKeyBytes)
            {
                throw new CryptographicException("Master key custody produced an invalid wrapped data key length.");
            }

            var sealedPayload = Aead.Seal(dataKey, _context, payload);
            var envelope = new byte[HeaderPrefixBytes + wrappedKey.Length + sealedPayload.Length];
            Magic.CopyTo(envelope.AsSpan(0, Magic.Length));
            BinaryPrimitives.WriteInt32BigEndian(envelope.AsSpan(Magic.Length, 4), wrappedKey.Length);
            wrappedKey.CopyTo(envelope.AsSpan(HeaderPrefixBytes));
            sealedPayload.CopyTo(envelope.AsSpan(HeaderPrefixBytes + wrappedKey.Length));
            return envelope;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dataKey);
        }
    }

    public byte[] Unwrap(ReadOnlySpan<byte> envelope)
    {
        const int MinSealedLen = 1 + Aead.NonceSize + Aead.TagSize + 1;
        if (envelope.Length < HeaderPrefixBytes + 1 + MinSealedLen || envelope.Length > MaxEnvelopeBytes)
        {
            throw new CryptographicException("PIN_VAULT_WRAP envelope is truncated or exceeds size bounds.");
        }

        if (!envelope[..Magic.Length].SequenceEqual(Magic))
        {
            throw new CryptographicException("PIN_VAULT_WRAP envelope header is unrecognized.");
        }

        var wrappedKeyLen = BinaryPrimitives.ReadInt32BigEndian(envelope.Slice(Magic.Length, 4));
        if (wrappedKeyLen <= 0 || wrappedKeyLen > MaxWrappedKeyBytes)
        {
            throw new CryptographicException("PIN_VAULT_WRAP wrapped key length is invalid.");
        }

        var sealedStart = HeaderPrefixBytes + wrappedKeyLen;
        if (sealedStart + MinSealedLen > envelope.Length)
        {
            throw new CryptographicException("PIN_VAULT_WRAP envelope payload is truncated.");
        }

        var wrappedKey = envelope.Slice(HeaderPrefixBytes, wrappedKeyLen).ToArray();
        var dataKey = _custody.Unwrap(_accountId, _context, wrappedKey);
        try
        {
            if (dataKey.Length != Aead.KeySize)
            {
                throw new CryptographicException("Master key custody returned an invalid data key size.");
            }

            return Aead.Open(dataKey, _context, envelope[sealedStart..]);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dataKey);
        }
    }

    public async Task WrapStreamAsync(Stream stdin, Stream stdout, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(stdin);
        ArgumentNullException.ThrowIfNull(stdout);

        var input = await ReadBoundedAsync(stdin, MaxPayloadBytes, ct).ConfigureAwait(false);
        byte[]? wrapped = null;
        try
        {
            wrapped = Wrap(input);
            await stdout.WriteAsync(wrapped, ct).ConfigureAwait(false);
            await stdout.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(input);
            if (wrapped is not null)
            {
                CryptographicOperations.ZeroMemory(wrapped);
            }
        }
    }

    public async Task UnwrapStreamAsync(Stream stdin, Stream stdout, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(stdin);
        ArgumentNullException.ThrowIfNull(stdout);

        var input = await ReadBoundedAsync(stdin, MaxEnvelopeBytes, ct).ConfigureAwait(false);
        byte[]? unwrapped = null;
        try
        {
            unwrapped = Unwrap(input);
            await stdout.WriteAsync(unwrapped, ct).ConfigureAwait(false);
            await stdout.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(input);
            if (unwrapped is not null)
            {
                CryptographicOperations.ZeroMemory(unwrapped);
            }
        }
    }

    private static async Task<byte[]> ReadBoundedAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var chunk = new byte[16 * 1024];
        try
        {
            var total = 0;
            while (true)
            {
                var read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                total += read;
                if (total > maxBytes)
                {
                    throw new CryptographicException("PIN_VAULT_WRAP input exceeded maximum allowed size.");
                }

                ms.Write(chunk, 0, read);
            }

            return ms.ToArray();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(chunk);
            if (ms.TryGetBuffer(out var seg) && seg.Array is not null)
            {
                CryptographicOperations.ZeroMemory(seg.Array);
            }
        }
    }
}
