using System.Security.Cryptography;
using DigitalBrain.Identity.Local.Custody;

namespace IntoChat.OS.Host.Storage;

internal static class CustodySealedFileStore
{
    public const byte PlainMarker = 0x00;
    public const byte SealedMarker = 0x01;

    public static byte[] WrapPayload(
        IMasterKeyCustody? custody,
        string account,
        string context,
        ReadOnlySpan<byte> plaintext)
    {
        if (custody is null)
        {
            var plain = new byte[1 + plaintext.Length];
            plain[0] = PlainMarker;
            plaintext.CopyTo(plain.AsSpan(1));
            return plain;
        }

        var wrapped = custody.Wrap(account, context, plaintext.ToArray());
        var framed = new byte[1 + wrapped.Length];
        framed[0] = SealedMarker;
        Buffer.BlockCopy(wrapped, 0, framed, 1, wrapped.Length);
        return framed;
    }

    public static byte[] UnwrapPayload(
        IMasterKeyCustody? custody,
        string account,
        string context,
        byte[] stored,
        string missingCustodyMessage)
    {
        if (stored.Length > 1 && stored[0] == SealedMarker)
        {
            if (custody is null)
            {
                throw new CryptographicException(missingCustodyMessage);
            }

            return custody.Unwrap(account, context, stored[1..]);
        }

        return stored.Length > 0 && stored[0] == PlainMarker ? stored[1..] : stored;
    }

    public static async ValueTask WriteAtomicAsync(string path, byte[] bytes, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmp = path + ".tmp";
        await File.WriteAllBytesAsync(tmp, bytes, ct).ConfigureAwait(false);
        File.Move(tmp, path, overwrite: true);
    }

    public static byte[]? TryUnwrapOrNull(
        IMasterKeyCustody? custody,
        string account,
        string context,
        byte[] raw)
    {
        if (raw.Length <= 1)
        {
            return null;
        }

        if (raw[0] == SealedMarker)
        {
            if (custody is null)
            {
                throw new CryptographicException($"Master key custody is required to unseal '{account}'.");
            }

            return custody.Unwrap(account, context, raw[1..]);
        }

        return raw[0] == PlainMarker ? raw[1..] : null;
    }
}
