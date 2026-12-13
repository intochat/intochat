using System.Security.Cryptography;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Runtime.Orleans;

namespace IntoChat.OS.Host.Custody;

/// <summary>
/// Bridges <see cref="IMachineKeyProtector"/> (<c>devices/link.bin</c> and <c>DesktopMasterKey</c>)
/// directly onto the host's single root <see cref="IMasterKeyCustody"/> authority.
/// Supports non-destructive dual-read of legacy Desktop DPAPI / raw <c>link.bin</c> bytes on non-sovereign
/// topologies while refusing unsealed legacy blobs fail-closed when <paramref name="allowLegacyUnsealedFallback"/> is <see langword="false"/>.
/// </summary>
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
