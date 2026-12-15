using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;

namespace IntoChat.OS.Host.Devices;

// Probes this machine's RAM, VRAM, and accelerators once per process without WMI (AOT-safe).
public sealed partial class HardwareProbe : IHardwareProbe
{
    private const long GiB = 1024L * NvidiaSmi.MiB;
    private const string DisplayAdapterClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    private readonly ILogger _logger;
    private readonly Lazy<Hardware> _cached;
    private int _npuDetected;

    public HardwareProbe(ILogger<HardwareProbe>? logger = null)
    {
        _logger = (ILogger?)logger ?? NullLogger<HardwareProbe>.Instance;
        _cached = new(() => ProbeOnce(_logger), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public Hardware Read()
    {
        var hw = _cached.Value;
        if (Volatile.Read(ref _npuDetected) == 0 || hw.Accelerators.Contains(Accelerator.Npu))
        {
            return hw;
        }
        return hw with { Accelerators = [.. hw.Accelerators, Accelerator.Npu] };
    }

    public void ReportNpu() => Interlocked.Exchange(ref _npuDetected, 1);

    private static Hardware ProbeOnce(ILogger logger)
    {
        var ramBytes = Math.Max(0L, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);
        var accelerators = new List<Accelerator> { Accelerator.Cpu };
        long vramBytes = 0;

        if (OperatingSystem.IsWindows())
        {
            vramBytes = ProbeWindowsVram(logger);
            if (HasWindowsCuda())
            {
                accelerators.Add(Accelerator.Cuda);
            }
            if (vramBytes >= GiB)
            {
                accelerators.Add(Accelerator.DirectML);
            }
        }
        else if (OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
        {
            vramBytes = ramBytes;
            accelerators.Add(Accelerator.Metal);
        }
        else if (OperatingSystem.IsLinux())
        {
            var probe = ProbeLinuxAcceleratorsAndVram(ramBytes, logger);
            vramBytes = probe.VramBytes;
            foreach (var acc in probe.Accelerators)
            {
                if (!accelerators.Contains(acc))
                {
                    accelerators.Add(acc);
                }
            }
        }

        return new Hardware(ramBytes, vramBytes, [.. accelerators]);
    }

    internal static (long VramBytes, Accelerator[] Accelerators) ProbeLinuxAcceleratorsAndVram(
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
        long vramBytes = 0;

        // 1. Check sleeping NVIDIA D3cold first so HardwareProbe never wakes a suspended laptop dGPU unnecessarily
        if (NvmlAndPowerTelemetryProbe.TryDetectSleepingLinuxNvidiaD3Cold(pciRoot, procNvidiaRoot, out _))
        {
            accs.Add(Accelerator.Cuda);
        }
        else if (Directory.Exists(procNvidiaRoot) && Directory.EnumerateDirectories(procNvidiaRoot).Any())
        {
            accs.Add(Accelerator.Cuda);
            var nvml = new NvmlAndPowerTelemetryProbe().ReadGpuTelemetry(pciRoot, procNvidiaRoot);
            if (nvml is { TotalVramBytes: > 0 })
            {
                vramBytes = nvml.TotalVramBytes;
            }
            else
            {
                var nvidiaBytes = NvidiaSmi.Query(TimeSpan.FromMilliseconds(1_500), logger).Sum(static gpu => gpu.MemoryBytes);
                if (nvidiaBytes > 0)
                {
                    vramBytes = nvidiaBytes;
                }
            }
        }

        // 2. Check Linux DRM sysfs (discrete AMD amdgpu, Intel Arc/xe/i915, or unified memory iGPU/SoC)
        var hasRenderNode = false;
        if (Directory.Exists(drmRoot))
        {
            try
            {
                foreach (var entry in Directory.EnumerateDirectories(drmRoot))
                {
                    var name = Path.GetFileName(entry);
                    if (name.StartsWith("renderD", StringComparison.Ordinal))
                    {
                        hasRenderNode = true;
                    }

                    if (name.StartsWith("card", StringComparison.Ordinal))
                    {
                        var vramFile = Path.Combine(entry, "device", "mem_info_vram_total");
                        var gttFile = Path.Combine(entry, "device", "mem_info_gtt_total");
                        if (File.Exists(vramFile)
                            && long.TryParse(File.ReadAllText(vramFile).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cardVram)
                            && cardVram > vramBytes)
                        {
                            vramBytes = cardVram;
                        }
                        else if (vramBytes == 0
                            && File.Exists(gttFile)
                            && long.TryParse(File.ReadAllText(gttFile).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var gttBytes)
                            && gttBytes > vramBytes)
                        {
                            vramBytes = gttBytes;
                        }
                    }
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Warn_reading_Linux_DRM_VRAM_renderD_sysfs(logger, error);
            }
        }

        // 3. Detect Vulkan 1.3 capable renderD* nodes (AMD ROCm /dev/kfd, Intel xe/i915, Qualcomm Adreno / Mali / Immortalis)
        var vulkanPresent = hasVulkanLibraryOverride ?? HasLinuxVulkanLoader();
        if ((hasRenderNode && vulkanPresent) || File.Exists(devKfdPath))
        {
            accs.Add(Accelerator.Vulkan);
        }

        // 4. Detect Linux NPU accelerators (/dev/accel/accel* Intel NPU / AMD XDNA / Qualcomm Hexagon / Google Tensor TPU)
        if ((Directory.Exists(devAccelRoot) && Directory.EnumerateFileSystemEntries(devAccelRoot, "accel*").Any())
            || Directory.Exists("/sys/class/accel") && Directory.EnumerateFileSystemEntries("/sys/class/accel").Any())
        {
            accs.Add(Accelerator.Npu);
        }

        // 5. On unified-memory ARM64 SoCs or x86_64 iGPUs with Vulkan/NPU and 0 discrete VRAM bar, allocate 75% unified DRAM budget
        var arch = architectureOverride ?? RuntimeInformation.ProcessArchitecture;
        if (vramBytes == 0 && ramBytes > 0 && (arch == Architecture.Arm64 || accs.Contains(Accelerator.Vulkan)))
        {
            vramBytes = ramBytes * 3 / 4;
        }

        return (vramBytes, [.. accs]);
    }

    private static bool HasLinuxVulkanLoader()
    {
        if (!NativeLibrary.TryLoad("libvulkan.so.1", out var handle))
        {
            return false;
        }

        NativeLibrary.Free(handle);
        return true;
    }

    [SupportedOSPlatform("windows")]
    private static long ProbeWindowsVram(ILogger logger)
    {
        try
        {
            using var classKey = Registry.LocalMachine.OpenSubKey(DisplayAdapterClassKey, writable: false);
            if (classKey is null)
            {
                return 0;
            }

            long maxVram = 0;
            foreach (var subKeyName in classKey.GetSubKeyNames())
            {
                if (subKeyName.Length != 4 || !subKeyName.All(char.IsAsciiDigit))
                {
                    continue;
                }

                try
                {
                    using var adapterKey = classKey.OpenSubKey(subKeyName, writable: false);
                    var value = adapterKey?.GetValue("HardwareInformation.qwMemorySize");
                    var bytes = value switch
                    {
                        long qword when qword > 0 => qword,
                        ulong uqword when uqword <= long.MaxValue => (long)uqword,
                        int dword when dword > 0 => dword,
                        uint udword => udword,
                        byte[] raw when raw.Length >= 8 => BitConverter.ToInt64(raw, 0),
                        _ => 0L,
                    };
                    if (bytes > maxVram)
                    {
                        maxVram = bytes;
                    }
                }
                catch (Exception error) when (error is SecurityException or UnauthorizedAccessException or IOException)
                {
                    LogAdapterRegistryKeyFailed(logger, error, subKeyName);
                }
            }
            return maxVram;
        }
        catch (Exception error) when (error is SecurityException or UnauthorizedAccessException or IOException)
        {
            Warn_reading_Windows_display_adapter_clas(logger, error);
            return 0;
        }
    }

    private static bool HasWindowsCuda()
    {
        if (!NativeLibrary.TryLoad("nvcuda.dll", out var handle))
        {
            return false;
        }
        NativeLibrary.Free(handle);
        return true;
    }

    private static long ProbeLinuxDrmVram(ILogger logger)
    {
        const string drmRoot = "/sys/class/drm";
        if (!Directory.Exists(drmRoot))
        {
            return 0;
        }

        long maxVram = 0;
        try
        {
            foreach (var cardDir in Directory.EnumerateDirectories(drmRoot, "card*"))
            {
                var path = Path.Combine(cardDir, "device", "mem_info_vram_total");
                if (!File.Exists(path))
                {
                    continue;
                }
                if (long.TryParse(File.ReadAllText(path).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var bytes) && bytes > maxVram)
                {
                    maxVram = bytes;
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Warn_reading_Linux_DRM_VRAM_sysfs_files(logger, error);
        }
        return maxVram;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure reading display adapter registry key {SubKeyName}")]
    private static partial void LogAdapterRegistryKeyFailed(ILogger logger, Exception error, string subKeyName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "reading Linux DRM VRAM/renderD sysfs files")]
    private static partial void Warn_reading_Linux_DRM_VRAM_renderD_sysfs(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "reading Windows display adapter partial class registry key")]
    private static partial void Warn_reading_Windows_display_adapter_clas(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "reading Linux DRM VRAM sysfs files")]
    private static partial void Warn_reading_Linux_DRM_VRAM_sysfs_files(ILogger logger, Exception exception);
}
