using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace IntoChat.OS.Host.Devices;

public sealed partial class HardwareProbe : IHardwareProbe
{
    private const long GiB = 1024L * NvidiaSmi.MiB;
    private const string DisplayAdapterClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    private readonly ILogger _logger;
    private readonly Lazy<Hardware> _cached;
    private int _npuDetected;

    public HardwareProbe(ILogger<HardwareProbe> logger)
    {
        _logger = logger;
        _cached = new(() => ProbeOnce(_logger), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public Hardware Read()
    {
        var hw = _cached.Value;
        return Volatile.Read(ref _npuDetected) == 0 || hw.Accelerators.Contains(Accelerator.Npu)
            ? hw
            : hw with { Accelerators = [.. hw.Accelerators, Accelerator.Npu] };
    }

    public void ReportNpu() => _ = Interlocked.Exchange(ref _npuDetected, 1);

    private static Hardware ProbeOnce(ILogger logger)
    {
        var ramBytes = Math.Max(0L, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);
        var accelerators = new List<Accelerator> { Accelerator.Cpu };
        long vramBytes = 0;

        if (OperatingSystem.IsWindows())
        {
            vramBytes = ProbeWindowsAccelerators(accelerators, logger);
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
            AddUniqueAccelerators(accelerators, probe.Accelerators);
        }

        return new Hardware(ramBytes, vramBytes, [.. accelerators]);
    }

    [SupportedOSPlatform("windows")]
    private static long ProbeWindowsAccelerators(List<Accelerator> accelerators, ILogger logger)
    {
        var vramBytes = ProbeWindowsVram(logger);
        if (HasWindowsCuda()) { accelerators.Add(Accelerator.Cuda); }
        if (vramBytes >= GiB) { accelerators.Add(Accelerator.DirectML); }
        return vramBytes;
    }

    private static void AddUniqueAccelerators(List<Accelerator> target, Accelerator[] found)
    {
        foreach (var acc in found)
        {
            if (!target.Contains(acc)) { target.Add(acc); }
        }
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
        => LinuxHardwareProbe.ProbeAcceleratorsAndVram(
            ramBytes, logger, drmRoot, pciRoot, procNvidiaRoot, devAccelRoot, devKfdPath, hasVulkanLibraryOverride, architectureOverride);

    [SupportedOSPlatform("windows")]
    private static long ProbeWindowsVram(ILogger logger)
    {
        try
        {
            using var classKey = Registry.LocalMachine.OpenSubKey(DisplayAdapterClassKey, writable: false);
            return classKey is null ? 0 : ReadMaxAdapterVram(classKey, logger);
        }
        catch (Exception error) when (error is SecurityException or UnauthorizedAccessException or IOException)
        {
            WarnReadingWindowsDisplayRegistry(logger, error);
            return 0;
        }
    }

    [SupportedOSPlatform("windows")]
    private static long ReadMaxAdapterVram(RegistryKey classKey, ILogger logger)
    {
        long maxVram = 0;
        foreach (var subKeyName in classKey.GetSubKeyNames().Where(static n => n.Length == 4 && n.All(char.IsAsciiDigit)))
        {
            try
            {
                using var adapterKey = classKey.OpenSubKey(subKeyName, writable: false);
                var bytes = ParseRegistryVram(adapterKey?.GetValue("HardwareInformation.qwMemorySize"));
                if (bytes > maxVram) { maxVram = bytes; }
            }
            catch (Exception error) when (error is SecurityException or UnauthorizedAccessException or IOException)
            {
                LogAdapterRegistryKeyFailed(logger, error, subKeyName);
            }
        }
        return maxVram;
    }

    private static long ParseRegistryVram(object? value) => value switch
    {
        long qword when qword > 0 => qword,
        ulong uqword when uqword <= long.MaxValue => (long)uqword,
        int dword when dword > 0 => dword,
        uint udword => udword,
        byte[] raw when raw.Length >= 8 => BitConverter.ToInt64(raw, 0),
        _ => 0L,
    };

    private static bool HasWindowsCuda()
    {
        if (!NativeLibrary.TryLoad("nvcuda.dll", out var handle)) { return false; }
        NativeLibrary.Free(handle);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure reading display adapter registry key {SubKeyName}")]
    private static partial void LogAdapterRegistryKeyFailed(ILogger logger, Exception error, string subKeyName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading Windows display adapter registry key failed.")]
    private static partial void WarnReadingWindowsDisplayRegistry(ILogger logger, Exception exception);
}
