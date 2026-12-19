using DigitalBrain.Capabilities.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.LocalDisk;

internal sealed partial record VolumeRow(
    string Name,
    string DriveFormat,
    bool IsReady,
    DriveType DriveType,
    long AvailableFreeSpace,
    long TotalSize);

internal static partial class LocalVolumes
{
    public static readonly IReadOnlyList<string> ExcludedFormats =
    [
        "proc", "sysfs", "tmpfs", "devtmpfs", "overlay", "cgroup", "cgroup2", "devpts", "mqueue",
        "securityfs", "debugfs", "tracefs", "fusectl", "configfs", "pstore", "bpf", "autofs", "squashfs", "nsfs",
    ];

    private static readonly HashSet<string> ExcludedFormatSet = new(ExcludedFormats, StringComparer.OrdinalIgnoreCase);

    private static readonly string[] ExcludedMacVolumes =
    [
        "/System/Volumes/VM", "/System/Volumes/Preboot", "/System/Volumes/Update",
        "/System/Volumes/xarts", "/System/Volumes/iSCPreboot", "/System/Volumes/Hardware",
    ];

    public static bool Include(VolumeRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (ExcludedFormatSet.Contains(row.DriveFormat))
        {
            return false;
        }

        var name = row.Name.Replace('\\', '/').TrimEnd('/');
        return !ExcludedMacVolumes.Contains(name, StringComparer.Ordinal);
    }

    public static Quota QuotaFor(IReadOnlyList<string> roots, Func<string, VolumeRow?>? forPath = null)
    {
        ArgumentNullException.ThrowIfNull(roots);
        if (roots.Count == 0)
        {
            return Quota.Unknown;
        }

        var resolver = forPath ?? DriveVolumeSource.Instance.ForPath;
        var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        long used = 0, total = 0;
        foreach (var root in roots)
        {
            if (!TryAccumulateRootQuota(root, resolver, seen, ref used, ref total))
            {
                return Quota.Unknown;
            }
        }

        return Quota.Known(used, total);
    }

    public static Quota QuotaFor(string root, Func<string, VolumeRow?>? forPath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        var resolver = forPath ?? DriveVolumeSource.Instance.ForPath;
        try
        {
            return QuotaOf(resolver(root));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            return Quota.Unknown;
        }
    }

    private static bool TryAccumulateRootQuota(string root, Func<string, VolumeRow?> resolver, HashSet<string> seen, ref long used, ref long total)
    {
        VolumeRow? volume;
        try { volume = resolver(root); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException) { return false; }
        if (volume is null) { return false; }
        if (!seen.Add(volume.Name)) { return true; }
        var one = QuotaOf(volume);
        if (one.State != QuotaState.Known || one.Used is not { } u || one.Total is not { } t) { return false; }
        try { checked { used += u; total += t; } return true; }
        catch (OverflowException) { return false; }
    }

    private static Quota QuotaOf(VolumeRow? volume)
    {
        if (volume is null || !Include(volume) || !volume.IsReady || volume.DriveType == DriveType.Network)
        {
            return Quota.Unknown;
        }

        if (volume.TotalSize <= 0 || volume.AvailableFreeSpace < 0 || volume.AvailableFreeSpace > volume.TotalSize)
        {
            return Quota.Unknown;
        }

        return Quota.Known(volume.TotalSize - volume.AvailableFreeSpace, volume.TotalSize);
    }
}

internal sealed partial class DriveVolumeSource(ILogger? logger = null)
{
    private readonly ILogger _logger = logger ?? NullLogger<DriveVolumeSource>.Instance;

    internal static DriveVolumeSource Instance { get; } = new();

    public IReadOnlyList<VolumeRow> Drives()
    {
        var rows = new List<VolumeRow>();
        DriveInfo[] drives;
        try
        {
            drives = DriveInfo.GetDrives();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return rows;
        }

        foreach (var drive in drives)
        {
            rows.Add(ReadDriveRow(drive));
        }

        return rows;
    }

    public VolumeRow? ForPath(string path)
    {
        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
        {
            Warn_resolving_local_volume_path(_logger, error);
            return null;
        }

        VolumeRow? best = null;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var drive in Drives().Where(LocalVolumes.Include))
        {
            if (drive.Name.Length > 0 && full.StartsWith(drive.Name, comparison) && (best is null || drive.Name.Length > best.Name.Length))
            {
                best = drive;
            }
        }

        return best;
    }

    private static VolumeRow ReadDriveRow(DriveInfo drive)
    {
        try
        {
            var ready = drive.IsReady;
            return new VolumeRow(
                drive.Name,
                ready ? drive.DriveFormat : "",
                ready,
                drive.DriveType,
                ready ? drive.AvailableFreeSpace : 0,
                ready ? drive.TotalSize : 0);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new VolumeRow(drive.Name, "", false, DriveType.Unknown, 0, 0);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "resolving local volume path")]
    private static partial void Warn_resolving_local_volume_path(ILogger logger, Exception exception);
}
