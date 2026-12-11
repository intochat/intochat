using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using DigitalBrain.Log;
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
            var nvidiaBytes = NvidiaSmi.Query(TimeSpan.FromMilliseconds(1_500), logger).Sum(static gpu => gpu.MemoryBytes);
            if (nvidiaBytes > 0)
            {
                vramBytes = nvidiaBytes;
                accelerators.Add(Accelerator.Cuda);
            }
            else
            {
                vramBytes = ProbeLinuxDrmVram(logger);
            }
        }

        return new Hardware(ramBytes, vramBytes, [.. accelerators]);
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
            logger.LogSwallowed(error, "reading Windows display adapter class registry key");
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
            logger.LogSwallowed(error, "reading Linux DRM VRAM sysfs files");
        }
        return maxVram;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure reading display adapter registry key {SubKeyName}")]
    private static partial void LogAdapterRegistryKeyFailed(ILogger logger, Exception error, string subKeyName);
}
