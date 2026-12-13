using System.Globalization;
using IntoChat.OS.Host.Boot;

namespace IntoChat.OS.Host.Custody;

/// <summary>
/// Verifies that durable Sovereign OS state roots (<c>/var/lib/intochat</c>, <c>relate.rl</c>, Orleans grain journals)
/// never reside on unencrypted block devices and that zero unencrypted physical disk swap entries exist in <c>/proc/swaps</c>.
/// </summary>
public static class StorageEncryptionVerifier
{
    public static void AssertLiveSystemEncryptedStateMount(string stateDirectory, SovereignBootMode bootMode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stateDirectory);
        if (bootMode == SovereignBootMode.DesktopHost)
        {
            return;
        }

        if (!OperatingSystem.IsLinux())
        {
            throw new InvalidOperationException($"Bare-metal Sovereign OS mode '{bootMode}' requires Linux LUKS2/tmpfs mount verification.");
        }

        var mountsText = File.Exists("/proc/mounts") ? File.ReadAllText("/proc/mounts") : string.Empty;
        var swapsText = File.Exists("/proc/swaps") ? File.ReadAllText("/proc/swaps") : string.Empty;
        AssertEncryptedStateMount(stateDirectory, bootMode, mountsText, swapsText, ReadLiveDmUuid);
    }

    public static void AssertEncryptedStateMount(
        string stateDirectory,
        SovereignBootMode bootMode,
        string procMountsText,
        string procSwapsText,
        Func<string, string?> readDmUuid)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stateDirectory);
        ArgumentNullException.ThrowIfNull(procMountsText);
        ArgumentNullException.ThrowIfNull(procSwapsText);
        ArgumentNullException.ThrowIfNull(readDmUuid);

        if (bootMode == SovereignBootMode.DesktopHost)
        {
            return;
        }

        // 1. Verify zero physical disk swap in /proc/swaps (only empty swap table or /dev/zram* compressed RAM swap is permitted).
        AssertZeroPhysicalDiskSwap(procSwapsText);

        // 2. Resolve the longest-prefix mountpoint covering stateDirectory in /proc/mounts.
        var normalizedTarget = NormalizeUnixPath(stateDirectory);
        var mounts = ParseProcMounts(procMountsText);
        if (mounts.Count == 0)
        {
            throw new InvalidOperationException("Cannot verify Sovereign OS state encryption: /proc/mounts is empty.");
        }

        MountEntry? covering = null;
        foreach (var entry in mounts)
        {
            if (IsPathCoveredByMount(normalizedTarget, entry.MountPoint))
            {
                if (covering is null || entry.MountPoint.Length > covering.MountPoint.Length)
                {
                    covering = entry;
                }
            }
        }

        if (covering is null)
        {
            throw new InvalidOperationException($"Cannot resolve mountpoint covering Sovereign OS state path '{normalizedTarget}' in /proc/mounts.");
        }

        if (bootMode is SovereignBootMode.Ephemeral or SovereignBootMode.Installer)
        {
            if (!IsVolatileRamFs(covering.FsType))
            {
                throw new InvalidOperationException(
                    $"Sovereign OS '{bootMode}' mode requires volatile tmpfs/ramfs for '{normalizedTarget}', but found '{covering.FsType}' on '{covering.Device}'.");
            }

            if (bootMode == SovereignBootMode.Ephemeral)
            {
                foreach (var entry in mounts)
                {
                    if (IsPhysicalBlockDevice(entry.Device) && HasReadWriteOption(entry.Options))
                    {
                        throw new InvalidOperationException(
                            $"Sovereign OS Ephemeral (Amnesic USB) mode forbids read-write physical disk mount '{entry.Device}' at '{entry.MountPoint}'.");
                    }
                }
            }

            return;
        }

        // SovereignBootMode.Installed or SovereignBootMode.Portable: must be backed by dm-crypt LUKS2 (CRYPT-LUKS2-*).
        var dmUuid = readDmUuid(covering.Device)?.Trim();
        if (string.IsNullOrWhiteSpace(dmUuid) || !dmUuid.StartsWith("CRYPT-LUKS2-", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Sovereign OS '{bootMode}' mode requires dm-crypt LUKS2 (CRYPT-LUKS2-*) backing '{normalizedTarget}', " +
                $"but mount '{covering.MountPoint}' on '{covering.Device}' ({covering.FsType}) reported dm/uuid='{dmUuid ?? "<none>"}'.");
        }
    }

    public static void AssertVolatileTmpfsMount(string targetDirectory, string procMountsText)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetDirectory);
        ArgumentNullException.ThrowIfNull(procMountsText);

        var normalizedTarget = NormalizeUnixPath(targetDirectory);
        var mounts = ParseProcMounts(procMountsText);
        MountEntry? covering = null;
        foreach (var entry in mounts)
        {
            if (IsPathCoveredByMount(normalizedTarget, entry.MountPoint)
                && (covering is null || entry.MountPoint.Length > covering.MountPoint.Length))
            {
                covering = entry;
            }
        }

        if (covering is null || !IsVolatileRamFs(covering.FsType))
        {
            throw new InvalidOperationException(
                $"Ephemeral RAM hydration requires volatile tmpfs/ramfs backing '{normalizedTarget}', but found '{covering?.FsType ?? "<unmounted>"}' on '{covering?.Device ?? "<none>"}'.");
        }
    }

    public static void AssertZeroPhysicalDiskSwap(string procSwapsText)
    {
        ArgumentNullException.ThrowIfNull(procSwapsText);
        var lines = procSwapsText.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("Filename", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var spaceIdx = line.IndexOfAny([' ', '\t']);
            var swapDevice = (spaceIdx > 0 ? line[..spaceIdx] : line).Trim();
            if (!swapDevice.StartsWith("/dev/zram", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Sovereign OS forbids unencrypted or physical disk swap device '{swapDevice}' in /proc/swaps; only ephemeral in-RAM /dev/zram* is permitted.");
            }
        }
    }

    private static string? ReadLiveDmUuid(string devicePath)
    {
        if (string.IsNullOrWhiteSpace(devicePath))
        {
            return null;
        }

        // Resolve /dev/mapper/<name> symlink -> /dev/dm-N -> /sys/block/dm-N/dm/uuid
        try
        {
            var resolved = devicePath;
            var fileInfo = new FileInfo(devicePath);
            if (fileInfo.LinkTarget is { Length: > 0 } target)
            {
                resolved = Path.GetFullPath(target, Path.GetDirectoryName(devicePath)!);
            }

            var devName = Path.GetFileName(resolved);
            if (devName.StartsWith("dm-", StringComparison.Ordinal))
            {
                var sysUuid = $"/sys/block/{devName}/dm/uuid";
                if (File.Exists(sysUuid))
                {
                    return File.ReadAllText(sysUuid).Trim();
                }
            }

            // Fallback: scan /sys/block/dm-*/dm/name matching mapper name
            if (devicePath.StartsWith("/dev/mapper/", StringComparison.Ordinal))
            {
                var mapperName = devicePath["/dev/mapper/".Length..];
                if (Directory.Exists("/sys/block"))
                {
                    foreach (var dmDir in Directory.GetDirectories("/sys/block", "dm-*"))
                    {
                        var nameFile = Path.Combine(dmDir, "dm", "name");
                        var uuidFile = Path.Combine(dmDir, "dm", "uuid");
                        if (File.Exists(nameFile)
                            && File.Exists(uuidFile)
                            && string.Equals(File.ReadAllText(nameFile).Trim(), mapperName, StringComparison.Ordinal))
                        {
                            return File.ReadAllText(uuidFile).Trim();
                        }
                    }
                }
            }
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }

        return null;
    }

    private static List<MountEntry> ParseProcMounts(string procMountsText)
    {
        var list = new List<MountEntry>();
        foreach (var rawLine in procMountsText.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4)
            {
                continue;
            }

            var mountPoint = NormalizeUnixPath(UnescapeOctalMountPath(parts[1]));
            list.Add(new MountEntry(parts[0], mountPoint, parts[2], parts[3]));
        }

        return list;
    }

    private static string UnescapeOctalMountPath(string path)
        => path.Replace("\\040", " ", StringComparison.Ordinal)
               .Replace("\\011", "\t", StringComparison.Ordinal);

    private static string NormalizeUnixPath(string path)
    {
        var p = path.Trim().Replace('\\', '/');
        if (!p.StartsWith('/'))
        {
            p = "/" + p;
        }

        return p.Length > 1 ? p.TrimEnd('/') : "/";
    }

    private static bool IsPathCoveredByMount(string targetPath, string mountPoint)
    {
        if (mountPoint == "/")
        {
            return true;
        }

        return string.Equals(targetPath, mountPoint, StringComparison.Ordinal)
            || targetPath.StartsWith(mountPoint + "/", StringComparison.Ordinal);
    }

    private static bool IsVolatileRamFs(string fsType)
        => string.Equals(fsType, "tmpfs", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fsType, "ramfs", StringComparison.OrdinalIgnoreCase);

    private static bool IsPhysicalBlockDevice(string device)
        => device.StartsWith("/dev/nvme", StringComparison.Ordinal)
            || device.StartsWith("/dev/sd", StringComparison.Ordinal)
            || device.StartsWith("/dev/vd", StringComparison.Ordinal)
            || device.StartsWith("/dev/mmcblk", StringComparison.Ordinal)
            || device.StartsWith("/dev/mapper/", StringComparison.Ordinal)
            || device.StartsWith("/dev/dm-", StringComparison.Ordinal);

    private static bool HasReadWriteOption(string optionsCsv)
    {
        foreach (var opt in optionsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (string.Equals(opt.Trim(), "rw", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private sealed record MountEntry(string Device, string MountPoint, string FsType, string Options);
}
