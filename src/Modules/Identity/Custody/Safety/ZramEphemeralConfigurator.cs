using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace IntoChat.OS.Host.Boot;

public sealed record ZramConfigurationPlan(
    string DevicePath,
    string CompressionAlgorithm,
    ulong DiskSizeBytes,
    int Swappiness);

public static partial class ZramEphemeralConfigurator
{
    public const string DefaultAlgorithm = "lz4";
    public const int DefaultSwappiness = 10;
    private const ulong MinZramBytes = 64UL * 1024 * 1024;

    public static ZramConfigurationPlan BuildPlan(ulong physicalRamBytes, string devicePath = "/dev/zram0")
    {
        ArgumentOutOfRangeException.ThrowIfZero(physicalRamBytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(devicePath);
        var quarterRam = Math.Max(MinZramBytes, physicalRamBytes / 4);
        var aligned = quarterRam / 4096UL * 4096UL;
        return new ZramConfigurationPlan(devicePath, DefaultAlgorithm, aligned, DefaultSwappiness);
    }

    public static void FormatLinuxSwapHeaderPage(Span<byte> firstPage4096, ulong totalSizeBytes, Guid? swapUuid = null)
    {
        if (firstPage4096.Length < 4096)
        {
            throw new ArgumentException("Linux swap header requires a 4096-byte page buffer.", nameof(firstPage4096));
        }

        var totalPages = totalSizeBytes / 4096UL;
        if (totalPages < 10)
        {
            throw new ArgumentOutOfRangeException(nameof(totalSizeBytes), "Swap space must contain at least 10 4KiB pages.");
        }

        firstPage4096[..4096].Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(firstPage4096.Slice(1024, 4), 1u);
        BinaryPrimitives.WriteUInt32LittleEndian(firstPage4096.Slice(1028, 4), (uint)Math.Min(uint.MaxValue, totalPages - 1));
        BinaryPrimitives.WriteUInt32LittleEndian(firstPage4096.Slice(1032, 4), 0u);
        (swapUuid ?? Guid.NewGuid()).TryWriteBytes(firstPage4096.Slice(1036, 16));
        Encoding.ASCII.GetBytes("INTOCHAT-ZRAM0").CopyTo(firstPage4096.Slice(1052, 16));
        "SWAPSPACE2"u8.CopyTo(firstPage4096.Slice(4096 - 10, 10));
    }

    public static ZramConfigurationPlan ConfigureLiveLinuxZram0(
        ulong physicalRamBytes,
        string sysfsZramDir = "/sys/block/zram0",
        string devicePath = "/dev/zram0",
        string procSwapsPath = "/proc/swaps",
        string procSwappinessPath = "/proc/sys/vm/swappiness",
        bool enableSwaponSyscall = true)
    {
        var plan = BuildPlan(physicalRamBytes, devicePath);
        AssertNoDiskSwapIfPresent(procSwapsPath);
        WriteSysfsZramSettings(sysfsZramDir, plan);
        FormatAndActivateZramDevice(devicePath, plan.DiskSizeBytes, enableSwaponSyscall);
        if (File.Exists(procSwappinessPath))
        {
            File.WriteAllText(procSwappinessPath, plan.Swappiness.ToString(CultureInfo.InvariantCulture));
        }

        AssertNoDiskSwapIfPresent(procSwapsPath);
        return plan;
    }

    private static void WriteSysfsZramSettings(string sysfsZramDir, ZramConfigurationPlan plan)
    {
        var algPath = Path.Combine(sysfsZramDir, "comp_algorithm");
        if (File.Exists(algPath))
        {
            File.WriteAllText(algPath, plan.CompressionAlgorithm);
        }

        var sizePath = Path.Combine(sysfsZramDir, "disksize");
        if (File.Exists(sizePath))
        {
            File.WriteAllText(sizePath, plan.DiskSizeBytes.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static void FormatAndActivateZramDevice(string devicePath, ulong diskSizeBytes, bool enableSwaponSyscall)
    {
        if (!File.Exists(devicePath))
        {
            return;
        }

        Span<byte> swapHeader = stackalloc byte[4096];
        FormatLinuxSwapHeaderPage(swapHeader, diskSizeBytes);
        using var devStream = new FileStream(devicePath, FileMode.Open, FileAccess.Write, FileShare.None);
        devStream.Write(swapHeader);
        devStream.Flush();

        if (enableSwaponSyscall && OperatingSystem.IsLinux())
        {
            var rc = LinuxSwapon(devicePath, 0x8000 | 100);
            if (rc != 0)
            {
                var errno = Marshal.GetLastPInvokeError();
                throw new IOException($"Linux swapon('{devicePath}') failed with errno={errno}.");
            }
        }
    }

    private static void AssertNoDiskSwapIfPresent(string procSwapsPath)
    {
        if (!File.Exists(procSwapsPath))
        {
            return;
        }

        foreach (var rawLine in File.ReadAllText(procSwapsPath).Split('\n', StringSplitOptions.RemoveEmptyEntries))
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

    [LibraryImport("libc", EntryPoint = "swapon", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int LinuxSwapon(string path, int swapflags);
}
