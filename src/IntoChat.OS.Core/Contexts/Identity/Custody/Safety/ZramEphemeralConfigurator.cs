using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using IntoChat.OS.Host.Custody;

namespace IntoChat.OS.Host.Boot;

public sealed record ZramConfigurationPlan(
    string DevicePath,
    string CompressionAlgorithm,
    ulong DiskSizeBytes,
    int Swappiness);

/// <summary>
/// Configures bounded in-RAM <c>/dev/zram0</c> (<c>25%</c> of physical DRAM with <c>lz4</c> compression, zero NVMe/flash backing)
/// and sets <c>/proc/sys/vm/swappiness</c> conservatively (<c>10</c>) while asserting zero physical block swap devices exist in <c>/proc/swaps</c>.
/// Note: <c>mlock()</c>ed <see cref="Custody.Ephemeral.PinnedSecretBuffer"/> pages remain strictly locked out of <c>zram0</c>.
/// </summary>
public static partial class ZramEphemeralConfigurator
{
    public const string DefaultAlgorithm = "lz4";
    public const int DefaultSwappiness = 10;
    private const ulong MinZramBytes = 64UL * 1024 * 1024; // 64 MiB

    public static ZramConfigurationPlan BuildPlan(ulong physicalRamBytes, string devicePath = "/dev/zram0")
    {
        ArgumentOutOfRangeException.ThrowIfZero(physicalRamBytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(devicePath);
        var quarterRam = Math.Max(MinZramBytes, physicalRamBytes / 4);
        // Page-align to 4 KiB
        var aligned = quarterRam / 4096UL * 4096UL;
        return new ZramConfigurationPlan(devicePath, DefaultAlgorithm, aligned, DefaultSwappiness);
    }

    /// <summary>
    /// Formats a valid Linux v1 swap header (<c>SWAPSPACE2</c> signature at page end) directly into <paramref name="firstPage4096"/>
    /// without invoking any external shell or <c>mkswap</c> binary (zero-shell PID 1 invariant).
    /// </summary>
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
        // struct swap_header_v1_2 starts at offset 1024 (after 1024-byte bootbits):
        // uint32 version = 1 (native endian)
        // uint32 last_page = (uint)(totalPages - 1)
        // uint32 nr_badpages = 0
        // unsigned char sws_uuid[16]
        BinaryPrimitives.WriteUInt32LittleEndian(firstPage4096.Slice(1024, 4), 1u);
        BinaryPrimitives.WriteUInt32LittleEndian(firstPage4096.Slice(1028, 4), (uint)Math.Min(uint.MaxValue, totalPages - 1));
        BinaryPrimitives.WriteUInt32LittleEndian(firstPage4096.Slice(1032, 4), 0u);
        (swapUuid ?? Guid.NewGuid()).TryWriteBytes(firstPage4096.Slice(1036, 16));
        Encoding.ASCII.GetBytes("INTOCHAT-ZRAM0").CopyTo(firstPage4096.Slice(1052, 16));

        // Magic signature "SWAPSPACE2" occupies the final 10 bytes of the 4096-byte page (offset 4086..4096).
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
        if (File.Exists(procSwapsPath))
        {
            StorageEncryptionVerifier.AssertZeroPhysicalDiskSwap(File.ReadAllText(procSwapsPath));
        }

        var algPath = Path.Combine(sysfsZramDir, "comp_algorithm");
        var sizePath = Path.Combine(sysfsZramDir, "disksize");
        if (File.Exists(algPath))
        {
            File.WriteAllText(algPath, plan.CompressionAlgorithm);
        }

        if (File.Exists(sizePath))
        {
            File.WriteAllText(sizePath, plan.DiskSizeBytes.ToString(CultureInfo.InvariantCulture));
        }

        if (File.Exists(devicePath))
        {
            Span<byte> swapHeader = stackalloc byte[4096];
            FormatLinuxSwapHeaderPage(swapHeader, plan.DiskSizeBytes);
            using var devStream = new FileStream(devicePath, FileMode.Open, FileAccess.Write, FileShare.None);
            devStream.Write(swapHeader);
            devStream.Flush();

            if (enableSwaponSyscall && OperatingSystem.IsLinux())
            {
                // SWAP_FLAG_PREFER = 0x8000, priority = 100
                var rc = LinuxSwapon(devicePath, 0x8000 | 100);
                if (rc != 0)
                {
                    var errno = Marshal.GetLastPInvokeError();
                    throw new IOException($"Linux swapon('{devicePath}') failed with errno={errno}.");
                }
            }
        }

        if (File.Exists(procSwappinessPath))
        {
            File.WriteAllText(procSwappinessPath, plan.Swappiness.ToString(CultureInfo.InvariantCulture));
        }

        if (File.Exists(procSwapsPath))
        {
            StorageEncryptionVerifier.AssertZeroPhysicalDiskSwap(File.ReadAllText(procSwapsPath));
        }

        return plan;
    }

    [LibraryImport("libc", EntryPoint = "swapon", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int LinuxSwapon(string path, int swapflags);
}
