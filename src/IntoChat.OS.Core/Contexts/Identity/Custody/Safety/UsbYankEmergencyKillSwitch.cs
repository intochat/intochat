using System.Runtime.InteropServices;
using System.Text;
using IntoChat.OS.Host.Custody.Ephemeral;
using IntoChat.OS.Host.Custody.PinVault;

namespace IntoChat.OS.Host.Boot;

/// <summary>
/// Mode A (<c>intochat.mode=ephemeral</c>) physical anti-seizure USB-yank kill-switch:
/// monitors Linux kernel <c>NETLINK_KOBJECT_UEVENT</c> (<c>15</c>) packets (or a synthetic uevent stream in tests).
/// The instant an <c>ACTION=remove</c> uevent arrives matching the boot USB device's <c>DEVPATH</c>, synchronously:
/// <list type="number">
/// <item>Zeroizes <see cref="EphemeralRamMasterKeyCustody"/> (<c>PinnedSecretBuffer.Zeroize()</c>).</item>
/// <item>Overwrites and deletes any optional RAM keyring files under <c>/run/intochat</c>.</item>
/// <item>Invokes <c>powerOffAction</c> (<c>reboot(LINUX_REBOOT_CMD_POWER_OFF = 0x4321FEDC)</c> under <c>--pid1</c>).</item>
/// </list>
/// </summary>
public sealed partial class UsbYankEmergencyKillSwitch
{
    public const int AfNetlink = 16;
    public const int SockDgram = 2;
    public const int NetlinkKobjectUevent = 15;
    public const uint LinuxRebootCmdPowerOff = 0x4321FEDC;

    private readonly EphemeralRamMasterKeyCustody _custody;
    private readonly string _bootUsbSysfsDevPath;
    private readonly Action _powerOffAction;
    private readonly string[] _ephemeralPathsToScrub;
    private readonly PinnedSecretReceiverVault? _pinVault;
    private int _triggered;
    private int _scrubFailures;

    public int ScrubFailures => Volatile.Read(ref _scrubFailures);

    public UsbYankEmergencyKillSwitch(
        EphemeralRamMasterKeyCustody custody,
        string bootUsbSysfsDevPath,
        Action? powerOffAction = null,
        string[]? ephemeralPathsToScrub = null,
        PinnedSecretReceiverVault? pinVault = null)
    {
        _custody = custody ?? throw new ArgumentNullException(nameof(custody));
        ArgumentException.ThrowIfNullOrWhiteSpace(bootUsbSysfsDevPath);
        _bootUsbSysfsDevPath = NormalizeDevPath(bootUsbSysfsDevPath);
        _powerOffAction = powerOffAction ?? HardPowerOffSystem;
        _ephemeralPathsToScrub = ephemeralPathsToScrub ?? [];
        _pinVault = pinVault;
    }

    public bool IsTriggered => Volatile.Read(ref _triggered) != 0;

    public async Task MonitorUeventsAsync(Stream netlinkOrSyntheticStream, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(netlinkOrSyntheticStream);
        var buffer = new byte[8192];
        var pending = new List<byte>(4096);

        while (!ct.IsCancellationRequested)
        {
            var read = await netlinkOrSyntheticStream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0)
            {
                if (pending.Count > 0 && MatchesBootUsbRemoveUevent(CollectionsMarshal.AsSpan(pending), _bootUsbSysfsDevPath))
                {
                    TriggerEmergencyZeroizeAndPowerOff();
                }

                break;
            }

            // Netlink datagrams carry NUL-separated KEY=VALUE lines; synthetic streams may separate packets with double NUL or double newline.
            for (var i = 0; i < read; i++)
            {
                pending.Add(buffer[i]);
            }

            if (MatchesBootUsbRemoveUevent(CollectionsMarshal.AsSpan(pending), _bootUsbSysfsDevPath))
            {
                TriggerEmergencyZeroizeAndPowerOff();
                return;
            }

            if (pending.Count > 32768)
            {
                pending.RemoveRange(0, pending.Count - 4096);
            }
        }
    }

    public bool EvaluateDatagram(ReadOnlySpan<byte> rawNetlinkUeventDatagram)
    {
        if (!MatchesBootUsbRemoveUevent(rawNetlinkUeventDatagram, _bootUsbSysfsDevPath))
        {
            return false;
        }

        TriggerEmergencyZeroizeAndPowerOff();
        return true;
    }

    public void TriggerEmergencyZeroizeAndPowerOff()
    {
        if (Interlocked.Exchange(ref _triggered, 1) != 0)
        {
            return;
        }

        // 1. Synchronous zeroization of mlock()ed root key pages and all unlocked PinVault buffers (< 50 us)
        _custody.Zeroize();
        _pinVault?.ZeroizeAll();
        PinVaultZeroizationRegistry.ZeroizeAllActive();

        // 2. Scrub any registered ephemeral RAM keyring files
        foreach (var path in _ephemeralPathsToScrub)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                {
                    var len = (int)Math.Min(new FileInfo(path).Length, 1024 * 1024);
                    if (len > 0)
                    {
                        File.WriteAllBytes(path, new byte[len]);
                    }

                    File.Delete(path);
                }
            }
            catch (IOException)
            {
                Interlocked.Increment(ref _scrubFailures);
            }
            catch (UnauthorizedAccessException)
            {
                Interlocked.Increment(ref _scrubFailures);
            }
        }

        // 3. Cut machine power immediately
        _powerOffAction();
    }

    public static bool MatchesBootUsbRemoveUevent(ReadOnlySpan<byte> datagram, string normalizedBootUsbDevPath)
    {
        if (datagram.IsEmpty || string.IsNullOrWhiteSpace(normalizedBootUsbDevPath))
        {
            return false;
        }

        var text = Encoding.UTF8.GetString(datagram);
        // Packets inside a stream can be separated by double-newline or double-NUL; inspect each packet block independently
        // or inspect KEY=VALUE tokens separated by '\0' or '\n'.
        var hasRemove = false;
        string? devPath = null;

        var start = 0;
        for (var i = 0; i <= text.Length; i++)
        {
            var isSep = i == text.Length || text[i] == '\0' || text[i] == '\n' || text[i] == '\r';
            if (!isSep)
            {
                continue;
            }

            if (i > start)
            {
                var line = text.AsSpan(start, i - start).Trim();
                if (line.Equals("ACTION=remove", StringComparison.Ordinal))
                {
                    hasRemove = true;
                }
                else if (line.StartsWith("DEVPATH=", StringComparison.Ordinal))
                {
                    devPath = NormalizeDevPath(line["DEVPATH=".Length..].ToString());
                }
                else if (line.StartsWith("remove@", StringComparison.Ordinal))
                {
                    // Kernel kobject uevent header line: "remove@/devices/pci0000:00/.../usb1/1-2"
                    hasRemove = true;
                    devPath ??= NormalizeDevPath(line["remove@".Length..].ToString());
                }

                if (hasRemove && devPath is not null && IsSameOrParentUsbDevice(devPath, normalizedBootUsbDevPath))
                {
                    return true;
                }
            }
            else if (i < text.Length && i > 0 && ((text[i] == '\0' && text[i - 1] == '\0') || (text[i] == '\n' && text[i - 1] == '\n')))
            {
                // Packet boundary reset
                hasRemove = false;
                devPath = null;
            }

            start = i + 1;
        }

        return hasRemove && devPath is not null && IsSameOrParentUsbDevice(devPath, normalizedBootUsbDevPath);
    }

    private static bool IsSameOrParentUsbDevice(string removedDevPath, string bootUsbDevPath)
    {
        if (string.Equals(removedDevPath, bootUsbDevPath, StringComparison.Ordinal))
        {
            return true;
        }

        // Pulling the physical USB stick emits ACTION=remove for the parent USB device path (e.g. /devices/.../usb1/1-2)
        // as well as child block partitions (/devices/.../usb1/1-2/1-2:1.0/host0/.../block/sda/sda3).
        return bootUsbDevPath.StartsWith(removedDevPath + "/", StringComparison.Ordinal)
            || removedDevPath.StartsWith(bootUsbDevPath + "/", StringComparison.Ordinal);
    }

    private static string NormalizeDevPath(string path)
    {
        var trimmed = path.Trim().Replace('\\', '/');
        if (trimmed.StartsWith("/sys/", StringComparison.Ordinal))
        {
            trimmed = trimmed["/sys".Length..];
        }

        if (!trimmed.StartsWith('/'))
        {
            trimmed = "/" + trimmed;
        }

        return trimmed.TrimEnd('/');
    }

    public static void HardPowerOffSystem()
    {
        if (OperatingSystem.IsLinux())
        {
            LinuxSync();
            _ = LinuxReboot((int)LinuxRebootCmdPowerOff);
        }
    }

    [LibraryImport("libc", EntryPoint = "sync")]
    private static partial void LinuxSync();

    [LibraryImport("libc", EntryPoint = "reboot", SetLastError = true)]
    private static partial int LinuxReboot(int cmd);
}
