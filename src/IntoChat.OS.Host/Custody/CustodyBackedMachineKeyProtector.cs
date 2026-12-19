using System.Security.Cryptography;
using DigitalBrain.Identity.Local.Custody;

namespace IntoChat.OS.Host.Custody;

public sealed class CustodyBackedMachineKeyProtector(
    IMasterKeyCustody custody,
    bool allowLegacyUnsealedFallback = true,
    IMachineKeyProtector? legacyProtector = null) : IMachineKeyProtector
{
    public const string MachineAccount = "__machine__";
    public const string MachineContext = "intochat.os.machine-protector.v1";

    private static ReadOnlySpan<byte> MagicHeader => "ICMK1"u8;

    private readonly IMasterKeyCustody _custody = custody ?? throw new ArgumentNullException(nameof(custody));

    public byte[] Protect(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var wrapped = _custody.Wrap(MachineAccount, MachineContext, key);
        var output = new byte[MagicHeader.Length + wrapped.Length];
        MagicHeader.CopyTo(output);
        wrapped.CopyTo(output.AsSpan(MagicHeader.Length));
        return output;
    }

    public byte[] Unprotect(byte[] stored) => UnwrapLegacyOrProtected(stored);

    public byte[] UnwrapLegacyOrProtected(byte[] stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        if (stored.Length >= MagicHeader.Length && stored.AsSpan(0, MagicHeader.Length).SequenceEqual(MagicHeader))
        {
            return _custody.Unwrap(MachineAccount, MachineContext, stored.AsSpan(MagicHeader.Length).ToArray());
        }

        if (!allowLegacyUnsealedFallback)
        {
            throw new CryptographicException("Sovereign OS refuses legacy unsealed machine key blobs lacking the ICMK1 hardware custody header.");
        }

        var fallback = legacyProtector ?? MachineKeyProtectors.ForCurrentPlatform();
        return fallback.Unprotect(stored);
    }
}
