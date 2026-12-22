using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Host.Devices;

internal static partial class LinuxHardwareProbe
{
    internal static (long VramBytes, Accelerator[] Accelerators) ProbeAcceleratorsAndVram(
        long ramBytes,
        ILogger logger,
        string drmRoot = "/sys/class/drm",
        string pciRoot = "/sys/bus/pci/devices",
        string procNvidiaRoot = "/proc/driver/nvidia/gpus",
        string devAccelRoot = "/dev/accel",
        string devKfdPath = "/dev/kfd",
        bool? hasVulkanLibraryOverride = null,
        Architecture? architectureOverride = null)
    {
        var accs = new List<Accelerator>();
        var vramBytes = ProbeNvidia(pciRoot, procNvidiaRoot, accs, logger);
        var (drmVram, hasRenderNode) = ProbeDrmSysfs(drmRoot, vramBytes, logger);
        vramBytes = drmVram;
        if ((hasRenderNode && (hasVulkanLibraryOverride ?? HasVulkanLoader())) || File.Exists(devKfdPath))
        {
            accs.Add(Accelerator.Vulkan);
        }
        if (HasNpuDevice(devAccelRoot)) { accs.Add(Accelerator.Npu); }
        var arch = architectureOverride ?? RuntimeInformation.ProcessArchitecture;
        if (vramBytes == 0 && ramBytes > 0 && (arch == Architecture.Arm64 || accs.Contains(Accelerator.Vulkan)))
        {
            vramBytes = ramBytes * 3 / 4;
        }
        return (vramBytes, [.. accs]);
    }

    private static long ProbeNvidia(string pciRoot, string procNvidiaRoot, List<Accelerator> accs, ILogger logger)
    {
        if (NvmlAndPowerTelemetryProbe.TryDetectSleepingLinuxNvidiaD3Cold(pciRoot, procNvidiaRoot, out _))
        {
            accs.Add(Accelerator.Cuda);
            return 0;
        }
        if (!System.IO.Directory.Exists(procNvidiaRoot) || !System.IO.Directory.EnumerateDirectories(procNvidiaRoot).Any()) { return 0; }
        accs.Add(Accelerator.Cuda);
        var nvml = new NvmlAndPowerTelemetryProbe().ReadGpuTelemetry(pciRoot, procNvidiaRoot);
        if (nvml is { TotalVramBytes: > 0 }) { return nvml.TotalVramBytes; }
        var nvidiaBytes = NvidiaSmi.Query(TimeSpan.FromMilliseconds(1_500), logger).Sum(static gpu => gpu.MemoryBytes);
        return nvidiaBytes > 0 ? nvidiaBytes : 0;
    }

    private static (long VramBytes, bool HasRenderNode) ProbeDrmSysfs(string drmRoot, long initialVram, ILogger logger)
    {
        var vramBytes = initialVram;
        var hasRenderNode = false;
        if (!System.IO.Directory.Exists(drmRoot)) { return (vramBytes, false); }
        try
        {
            foreach (var entry in System.IO.Directory.EnumerateDirectories(drmRoot))
            {
                var name = Path.GetFileName(entry);
                if (name.StartsWith("renderD", StringComparison.Ordinal)) { hasRenderNode = true; }
                if (name.StartsWith("card", StringComparison.Ordinal)) { vramBytes = ReadCardDrmMemory(entry, vramBytes); }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { WarnReadingDrmSysfs(logger, error); }
        return (vramBytes, hasRenderNode);
    }

    private static long ReadCardDrmMemory(string cardEntry, long currentVram)
    {
        var vramFile = Path.Combine(cardEntry, "device", "mem_info_vram_total");
        if (File.Exists(vramFile)
            && long.TryParse(File.ReadAllText(vramFile).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cardVram)
            && cardVram > currentVram)
        {
            return cardVram;
        }
        var gttFile = Path.Combine(cardEntry, "device", "mem_info_gtt_total");
        if (currentVram == 0
            && File.Exists(gttFile)
            && long.TryParse(File.ReadAllText(gttFile).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var gttBytes)
            && gttBytes > currentVram)
        {
            return gttBytes;
        }
        return currentVram;
    }

    private static bool HasNpuDevice(string devAccelRoot)
        => (System.IO.Directory.Exists(devAccelRoot) && System.IO.Directory.EnumerateFileSystemEntries(devAccelRoot, "accel*").Any())
            || (System.IO.Directory.Exists("/sys/class/accel") && System.IO.Directory.EnumerateFileSystemEntries("/sys/class/accel").Any());

    private static bool HasVulkanLoader()
    {
        if (!NativeLibrary.TryLoad("libvulkan.so.1", out var handle)) { return false; }
        NativeLibrary.Free(handle);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading Linux DRM VRAM/renderD sysfs files failed.")]
    private static partial void WarnReadingDrmSysfs(ILogger logger, Exception exception);
}
