using System.Runtime.InteropServices;
using System.Text;
using IntoChat.OS.Host.Custody.Ephemeral;
using IntoChat.OS.Host.Custody.PinVault;

namespace IntoChat.OS.Host.Boot;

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
    private readonly IPinnedSecretStore? _pinVault;
    private int _triggered;
    private int _scrubFailures;

    public int ScrubFailures => Volatile.Read(ref _scrubFailures);

    public UsbYankEmergencyKillSwitch(
        EphemeralRamMasterKeyCustody custody,
        string bootUsbSysfsDevPath,
        Action? powerOffAction = null,
        string[]? ephemeralPathsToScrub = null,
        IPinnedSecretStore? pinVault = null)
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
            if (TryTriggerFromChunk(read, buffer, pending))
            {
                return;
            }

            if (read == 0)
            {
                break;
            }
        }
    }

    private bool TryTriggerFromChunk(int read, byte[] buffer, List<byte> pending)
    {
        if (read == 0)
        {
            if (pending.Count > 0 && MatchesBootUsbRemoveUevent(CollectionsMarshal.AsSpan(pending), _bootUsbSysfsDevPath))
            {
                TriggerEmergencyZeroizeAndPowerOff();
            }

            return false;
        }

        for (var i = 0; i < read; i++)
        {
            pending.Add(buffer[i]);
        }

        if (MatchesBootUsbRemoveUevent(CollectionsMarshal.AsSpan(pending), _bootUsbSysfsDevPath))
        {
            TriggerEmergencyZeroizeAndPowerOff();
            return true;
        }

        if (pending.Count > 32768)
        {
            pending.RemoveRange(0, pending.Count - 4096);
        }

        return false;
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

        _custody.Zeroize();
        _pinVault?.ZeroizeAll();
        PinVaultZeroizationRegistry.ZeroizeAllActive();

        foreach (var path in _ephemeralPathsToScrub)
        {
            ScrubEphemeralPath(path);
        }

        _powerOffAction();
    }

    private void ScrubEphemeralPath(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) { return; }
            var len = (int)Math.Min(new FileInfo(path).Length, 1024 * 1024);
            if (len > 0) { File.WriteAllBytes(path, new byte[len]); }
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Interlocked.Increment(ref _scrubFailures);
        }
    }

    public static bool MatchesBootUsbRemoveUevent(ReadOnlySpan<byte> datagram, string normalizedBootUsbDevPath)
    {
        if (datagram.IsEmpty || string.IsNullOrWhiteSpace(normalizedBootUsbDevPath)) { return false; }
        var text = Encoding.UTF8.GetString(datagram);
        var hasRemove = false;
        string? devPath = null;
        var start = 0;
        for (var i = 0; i <= text.Length; i++)
        {
            if (!IsUeventSeparator(text, i)) { continue; }
            if (ProcessUeventToken(text, start, i, ref hasRemove, ref devPath, normalizedBootUsbDevPath)) { return true; }
            start = i + 1;
        }

        return hasRemove && devPath is not null && IsSameOrParentUsbDevice(devPath, normalizedBootUsbDevPath);
    }

    private static bool IsUeventSeparator(string text, int index) =>
        index == text.Length || text[index] == '\0' || text[index] == '\n' || text[index] == '\r';

    private static bool ProcessUeventToken(
        string text, int start, int end, ref bool hasRemove, ref string? devPath, string normalizedBootUsbDevPath)
    {
        if (end > start)
        {
            ParseUeventLine(text.AsSpan(start, end - start).Trim(), ref hasRemove, ref devPath);
            return hasRemove && devPath is not null && IsSameOrParentUsbDevice(devPath, normalizedBootUsbDevPath);
        }

        if (end < text.Length && end > 0 && ((text[end] == '\0' && text[end - 1] == '\0') || (text[end] == '\n' && text[end - 1] == '\n')))
        {
            hasRemove = false;
            devPath = null;
        }

        return false;
    }

    private static void ParseUeventLine(ReadOnlySpan<char> line, ref bool hasRemove, ref string? devPath)
    {
        if (line.Equals("ACTION=remove", StringComparison.Ordinal)) { hasRemove = true; }
        else if (line.StartsWith("DEVPATH=", StringComparison.Ordinal)) { devPath = NormalizeDevPath(line["DEVPATH=".Length..].ToString()); }
        else if (line.StartsWith("remove@", StringComparison.Ordinal))
        {
            hasRemove = true;
            devPath ??= NormalizeDevPath(line["remove@".Length..].ToString());
        }
    }

    private static bool IsSameOrParentUsbDevice(string removedDevPath, string bootUsbDevPath)
    {
        if (string.Equals(removedDevPath, bootUsbDevPath, StringComparison.Ordinal)) { return true; }
        return bootUsbDevPath.StartsWith(removedDevPath + "/", StringComparison.Ordinal)
            || removedDevPath.StartsWith(bootUsbDevPath + "/", StringComparison.Ordinal);
    }

    private static string NormalizeDevPath(string path)
    {
        var trimmed = path.Trim().Replace('\\', '/');
        if (trimmed.StartsWith("/sys/", StringComparison.Ordinal)) { trimmed = trimmed["/sys".Length..]; }
        if (!trimmed.StartsWith('/')) { trimmed = "/" + trimmed; }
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
