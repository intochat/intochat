using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Operations;
using IntoChat.OS.Host.Boot;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.LocalDisk;

public sealed record RemovableBlockPartition(
    string DeviceNodePath,
    string VolumeUuid,
    string? FilesystemLabel,
    string FilesystemType,
    bool IsRemovableUsbOrSd);

public sealed record MountedRemovableVolume(
    string VolumeUuid,
    string MountDirectory,
    ulong MountFlags,
    bool ReadOnly,
    IStorage Storage);

/// <summary>
/// Confined external USB/SD removable media mounter for Sovereign OS:
/// <list type="bullet">
/// <item>Mounts external data drives strictly under <c>/run/intochat/media/{uuid}</c> with <c>MS_NOSUID | MS_NODEV | MS_NOEXEC | MS_SYNCHRONOUS</c> (and <c>MS_RDONLY</c> by default in <see cref="SovereignBootMode.Ephemeral"/>).</item>
/// <item>Refuses any partition carrying <c>INTOCHAT-*</c> host internal NVMe labels in <see cref="SovereignBootMode.Ephemeral"/> mode so Amnesic Live USB boots touch zero sectors of the host computer's NVMe.</item>
/// <item>Exposes file access exclusively through <see cref="ConfinedDiskStorage"/> + <see cref="PathConfinement"/> (<c>RequireNoLinks</c>), rejecting any evil-USB relative or absolute symlink escape.</item>
/// </list>
/// </summary>
public sealed partial class ConfinedRemovableMediaMounter
{
    public const ulong MsRdonly = 1UL;
    public const ulong MsNosuid = 2UL;
    public const ulong MsNodev = 4UL;
    public const ulong MsNoexec = 8UL;
    public const ulong MsSynchronous = 16UL;

    public const ulong HardenedBaseMountFlags = MsNosuid | MsNodev | MsNoexec | MsSynchronous;
    public const string DefaultMediaBaseDirectory = "/run/intochat/media";

    private readonly string _mediaBaseDirectory;
    private readonly Action<string, string, string, ulong>? _mountSyscallOverride;
    private readonly Action<string>? _umountSyscallOverride;

    public ConfinedRemovableMediaMounter(
        string mediaBaseDirectory = DefaultMediaBaseDirectory,
        Action<string, string, string, ulong>? mountSyscallOverride = null,
        Action<string>? umountSyscallOverride = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaBaseDirectory);
        _mediaBaseDirectory = PathConfinement.Normalize(mediaBaseDirectory);
        _mountSyscallOverride = mountSyscallOverride;
        _umountSyscallOverride = umountSyscallOverride;
    }

    public static bool CanMountPartition(
        RemovableBlockPartition partition,
        SovereignBootMode bootMode,
        out string? denialReason)
    {
        ArgumentNullException.ThrowIfNull(partition);

        if (string.IsNullOrWhiteSpace(partition.DeviceNodePath) || !partition.DeviceNodePath.StartsWith("/dev/", StringComparison.Ordinal))
        {
            denialReason = "Removable partition device path must reside under /dev/.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(partition.VolumeUuid) || !SafeVolumeUuidRegex().IsMatch(partition.VolumeUuid))
        {
            denialReason = "Removable partition UUID contains unsafe characters.";
            return false;
        }

        var label = partition.FilesystemLabel?.Trim() ?? string.Empty;
        if (label.StartsWith("INTOCHAT-", StringComparison.OrdinalIgnoreCase)
            || label.StartsWith("INTOCHAT_", StringComparison.OrdinalIgnoreCase))
        {
            if (bootMode == SovereignBootMode.Ephemeral || !partition.IsRemovableUsbOrSd)
            {
                denialReason = $"Sovereign OS refuses auto-mounting IntoChat system/state partition '{label}' ('{partition.DeviceNodePath}') as external removable media.";
                return false;
            }
        }

        if (bootMode == SovereignBootMode.Ephemeral && !partition.IsRemovableUsbOrSd)
        {
            denialReason = $"Amnesic Ephemeral mode forbids mounting internal non-removable host drive '{partition.DeviceNodePath}'.";
            return false;
        }

        if (!IsSupportedDataFilesystem(partition.FilesystemType))
        {
            denialReason = $"Unsupported removable media filesystem '{partition.FilesystemType}'.";
            return false;
        }

        denialReason = null;
        return true;
    }

    public static ulong ComputeMountFlags(SovereignBootMode bootMode, bool explicitOwnerReadWriteConsent = false)
    {
        var flags = HardenedBaseMountFlags;
        if (bootMode == SovereignBootMode.Ephemeral && !explicitOwnerReadWriteConsent)
        {
            flags |= MsRdonly;
        }

        return flags;
    }

    public MountedRemovableVolume MountPartition(
        RemovableBlockPartition partition,
        SovereignBootMode bootMode,
        bool explicitOwnerReadWriteConsent = false,
        IOperations? operations = null,
        ILogger? logger = null)
    {
        if (!CanMountPartition(partition, bootMode, out var reason))
        {
            throw new UnauthorizedAccessException(reason);
        }

        Directory.CreateDirectory(_mediaBaseDirectory);
        PathConfinement.RequireNoLinks(_mediaBaseDirectory);

        var targetMountDir = PathConfinement.Resolve([_mediaBaseDirectory], Path.Combine(_mediaBaseDirectory, partition.VolumeUuid));
        Directory.CreateDirectory(targetMountDir);
        PathConfinement.RequireNoLinks(targetMountDir);

        var flags = ComputeMountFlags(bootMode, explicitOwnerReadWriteConsent);
        var isReadOnly = (flags & MsRdonly) != 0;

        if (_mountSyscallOverride is not null)
        {
            _mountSyscallOverride(partition.DeviceNodePath, targetMountDir, partition.FilesystemType, flags);
        }
        else if (OperatingSystem.IsLinux())
        {
            var rc = LinuxMount(partition.DeviceNodePath, targetMountDir, partition.FilesystemType, (nuint)flags, nint.Zero);
            if (rc != 0)
            {
                var errno = Marshal.GetLastPInvokeError();
                throw new IOException($"Linux mount('{partition.DeviceNodePath}', '{targetMountDir}', flags=0x{flags:X}) failed with errno={errno}.");
            }
        }

        var preparedRoot = LocalDiskRoots.Prepare(targetMountDir);
        var storage = CreateConfinedStorageForDirectory(preparedRoot, partition.FilesystemLabel ?? partition.VolumeUuid, operations, logger);
        return new MountedRemovableVolume(partition.VolumeUuid, preparedRoot, flags, isReadOnly, storage);
    }

    public static IStorage CreateConfinedStorageForDirectory(
        string mountedDirectory,
        string displayLabel = "Removable USB",
        IOperations? operations = null,
        ILogger? logger = null)
    {
        var preparedRoot = LocalDiskRoots.Prepare(mountedDirectory);
        var rootId = Path.GetFileName(preparedRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrWhiteSpace(rootId) || rootId.Contains(':', StringComparison.Ordinal))
        {
            rootId = "usb";
        }

        var shape = new ConfinedDiskShape(
            Label: string.IsNullOrWhiteSpace(displayLabel) ? "Removable USB" : displayLabel.Trim(),
            Kind: "removable-usb");
        return new ConfinedDiskStorage([new LocalRoot(rootId, preparedRoot)], operations, shape: shape, logger: logger);
    }

    public static string ResolveSafeEntryPath(string mountedDirectory, string relativeOrChildPath)
    {
        var preparedRoot = LocalDiskRoots.Prepare(mountedDirectory);
        var combined = Path.IsPathFullyQualified(relativeOrChildPath)
            ? relativeOrChildPath
            : Path.Combine(preparedRoot, relativeOrChildPath);
        var resolved = PathConfinement.Resolve([preparedRoot], combined);
        PathConfinement.RequireNoLinks(resolved);
        return resolved;
    }

    public void UnmountVolume(string volumeUuid)
    {
        if (string.IsNullOrWhiteSpace(volumeUuid) || !SafeVolumeUuidRegex().IsMatch(volumeUuid))
        {
            throw new ArgumentException("Invalid volume UUID.", nameof(volumeUuid));
        }

        var targetMountDir = PathConfinement.Resolve([_mediaBaseDirectory], Path.Combine(_mediaBaseDirectory, volumeUuid));
        if (_umountSyscallOverride is not null)
        {
            _umountSyscallOverride(targetMountDir);
        }
        else if (OperatingSystem.IsLinux())
        {
            const int MntDetach = 2;
            var rc = LinuxUmount2(targetMountDir, MntDetach);
            if (rc != 0)
            {
                var errno = Marshal.GetLastPInvokeError();
                throw new IOException($"Linux umount2('{targetMountDir}') failed with errno={errno}.");
            }
        }
    }

    private static bool IsSupportedDataFilesystem(string fsType)
        => fsType is "exfat" or "vfat" or "fat32" or "ext4" or "btrfs" or "xfs" or "iso9660" or "udf";

    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,128}\z", RegexOptions.CultureInvariant)]
    private static partial Regex SafeVolumeUuidRegex();

    [LibraryImport("libc", EntryPoint = "mount", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int LinuxMount(string source, string target, string filesystemtype, nuint mountflags, nint data);

    [LibraryImport("libc", EntryPoint = "umount2", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int LinuxUmount2(string target, int flags);
}
