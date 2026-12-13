using System.Globalization;
using System.Runtime.InteropServices;

namespace IntoChat.OS.Host.Devices;

public sealed record GpuLiveTelemetry(
    string Name,
    long TotalVramBytes,
    long UsedVramBytes,
    int TemperatureCelsius,
    double PowerDrawWatts,
    bool IsSleepingD3Cold);

public sealed record PowerSupplyTelemetry(
    bool OnAcPower,
    int? BatteryPercent,
    bool IsDischarging);

/// <summary>
/// Zero-wakeup, Native AOT-safe GPU &amp; battery telemetry probe:
/// <list type="bullet">
/// <item>Checks Linux PCIe sysfs <c>/sys/bus/pci/devices/*/power/runtime_status</c> (<c>suspended</c> / <c>D3cold</c>)
/// BEFORE touching <c>libnvidia-ml.so.1</c> so background telemetry polling NEVER wakes a sleeping laptop RTX dGPU on battery!</item>
/// <item>Reads live VRAM used/total, core temperature (°C), and power draw (Watts) via <c>[LibraryImport("libnvidia-ml.so.1")]</c> (or <c>nvml.dll</c> on Windows).</item>
/// <item>Reads <c>/sys/class/power_supply/AC*/online</c> and <c>BAT*/capacity</c> on Linux and <c>GetSystemPowerStatus</c> on Windows.</item>
/// </list>
/// </summary>
public sealed partial class NvmlAndPowerTelemetryProbe
{
    private const ushort NvidiaPciVendorId = 0x10DE;
    private const int NvmlTemperatureGpu = 0;

    private readonly Func<GpuLiveTelemetry?>? _gpuOverride;
    private readonly Func<PowerSupplyTelemetry>? _powerOverride;

    public NvmlAndPowerTelemetryProbe(
        Func<GpuLiveTelemetry?>? gpuOverride = null,
        Func<PowerSupplyTelemetry>? powerOverride = null)
    {
        _gpuOverride = gpuOverride;
        _powerOverride = powerOverride;
    }

    public GpuLiveTelemetry? ReadGpuTelemetry(
        string linuxPciDevicesRoot = "/sys/bus/pci/devices",
        string linuxProcNvidiaGpusRoot = "/proc/driver/nvidia/gpus")
    {
        if (_gpuOverride is not null)
        {
            return _gpuOverride();
        }

        if (OperatingSystem.IsLinux() && TryDetectSleepingLinuxNvidiaD3Cold(linuxPciDevicesRoot, linuxProcNvidiaGpusRoot, out var sleepingGpu))
        {
            // CRITICAL BATTERY INVARIANT: never call nvmlInit_v2 or nvidia-smi when PCIe runtime_status == "suspended"!
            return sleepingGpu;
        }

        return TryQueryLiveNvml();
    }

    public PowerSupplyTelemetry ReadPowerSupplyTelemetry(string linuxPowerSupplyRoot = "/sys/class/power_supply")
    {
        if (_powerOverride is not null)
        {
            return _powerOverride();
        }

        if (OperatingSystem.IsLinux())
        {
            return ReadLinuxSysfsPowerSupply(linuxPowerSupplyRoot);
        }

        if (OperatingSystem.IsWindows())
        {
            return ReadWindowsPowerStatus();
        }

        return new PowerSupplyTelemetry(OnAcPower: true, BatteryPercent: null, IsDischarging: false);
    }

    public static bool TryDetectSleepingLinuxNvidiaD3Cold(
        string pciDevicesRoot,
        string procNvidiaGpusRoot,
        out GpuLiveTelemetry? sleepingTelemetry)
    {
        sleepingTelemetry = null;
        if (!Directory.Exists(pciDevicesRoot))
        {
            return false;
        }

        try
        {
            var foundAnyNvidia = false;
            var allNvidiaSuspended = true;
            var gpuName = "NVIDIA Discrete GPU";

            foreach (var devDir in Directory.EnumerateDirectories(pciDevicesRoot))
            {
                var vendorPath = Path.Combine(devDir, "vendor");
                var classPath = Path.Combine(devDir, "class");
                if (!File.Exists(vendorPath) || !File.Exists(classPath))
                {
                    continue;
                }

                var vendorHex = File.ReadAllText(vendorPath).Trim();
                var classHex = File.ReadAllText(classPath).Trim();
                // PCI class 0x0300xx (VGA) or 0x0302xx (3D Controller) with vendor 0x10de (NVIDIA)
                if (!vendorHex.Equals("0x10de", StringComparison.OrdinalIgnoreCase)
                    || (!classHex.StartsWith("0x0300", StringComparison.OrdinalIgnoreCase)
                        && !classHex.StartsWith("0x0302", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                foundAnyNvidia = true;
                var bdf = Path.GetFileName(devDir);
                var infoFile = Path.Combine(procNvidiaGpusRoot, bdf, "information");
                if (File.Exists(infoFile))
                {
                    foreach (var line in File.ReadLines(infoFile))
                    {
                        if (line.StartsWith("Model:", StringComparison.OrdinalIgnoreCase))
                        {
                            var parsedModel = line["Model:".Length..].Trim();
                            if (parsedModel.Length > 0)
                            {
                                gpuName = parsedModel;
                            }
                        }
                    }
                }

                var runtimeStatusPath = Path.Combine(devDir, "power", "runtime_status");
                var powerStatePath = Path.Combine(devDir, "power_state");
                var runtimeStatus = File.Exists(runtimeStatusPath) ? File.ReadAllText(runtimeStatusPath).Trim() : string.Empty;
                var powerState = File.Exists(powerStatePath) ? File.ReadAllText(powerStatePath).Trim() : string.Empty;

                var isSuspended = string.Equals(runtimeStatus, "suspended", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(powerState, "D3cold", StringComparison.OrdinalIgnoreCase);
                if (!isSuspended)
                {
                    allNvidiaSuspended = false;
                }
            }

            if (foundAnyNvidia && allNvidiaSuspended)
            {
                sleepingTelemetry = new GpuLiveTelemetry(
                    Name: gpuName,
                    TotalVramBytes: 0,
                    UsedVramBytes: 0,
                    TemperatureCelsius: 0,
                    PowerDrawWatts: 0.0,
                    IsSleepingD3Cold: true);
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        return false;
    }

    public static PowerSupplyTelemetry ReadLinuxSysfsPowerSupply(string powerSupplyRoot)
    {
        if (!Directory.Exists(powerSupplyRoot))
        {
            return new PowerSupplyTelemetry(OnAcPower: true, BatteryPercent: null, IsDischarging: false);
        }

        bool? acOnline = null;
        int? batteryCapacity = null;
        var discharging = false;

        try
        {
            foreach (var dir in Directory.EnumerateDirectories(powerSupplyRoot))
            {
                var typePath = Path.Combine(dir, "type");
                var supplyType = File.Exists(typePath) ? File.ReadAllText(typePath).Trim() : Path.GetFileName(dir);

                if (supplyType.Equals("Mains", StringComparison.OrdinalIgnoreCase)
                    || supplyType.Equals("USB", StringComparison.OrdinalIgnoreCase)
                    || Path.GetFileName(dir).StartsWith("AC", StringComparison.OrdinalIgnoreCase)
                    || Path.GetFileName(dir).StartsWith("ADP", StringComparison.OrdinalIgnoreCase))
                {
                    var onlinePath = Path.Combine(dir, "online");
                    if (File.Exists(onlinePath) && File.ReadAllText(onlinePath).Trim() == "1")
                    {
                        acOnline = true;
                    }
                    else if (acOnline is null && File.Exists(onlinePath))
                    {
                        acOnline = false;
                    }
                }
                else if (supplyType.Equals("Battery", StringComparison.OrdinalIgnoreCase)
                    || Path.GetFileName(dir).StartsWith("BAT", StringComparison.OrdinalIgnoreCase))
                {
                    var capPath = Path.Combine(dir, "capacity");
                    if (File.Exists(capPath)
                        && int.TryParse(File.ReadAllText(capPath).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var pct))
                    {
                        batteryCapacity = Math.Clamp(pct, 0, 100);
                    }

                    var statusPath = Path.Combine(dir, "status");
                    if (File.Exists(statusPath)
                        && File.ReadAllText(statusPath).Trim().Equals("Discharging", StringComparison.OrdinalIgnoreCase))
                    {
                        discharging = true;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new PowerSupplyTelemetry(OnAcPower: true, BatteryPercent: null, IsDischarging: false);
        }

        var effectiveAc = acOnline ?? (!discharging);
        return new PowerSupplyTelemetry(OnAcPower: effectiveAc, BatteryPercent: batteryCapacity, IsDischarging: discharging && !effectiveAc);
    }

    private static unsafe GpuLiveTelemetry? TryQueryLiveNvml()
    {
        var libName = OperatingSystem.IsWindows() ? "nvml.dll" : "libnvidia-ml.so.1";
        if (!NativeLibrary.TryLoad(libName, out var lib))
        {
            return null;
        }

        try
        {
            if (!NativeLibrary.TryGetExport(lib, "nvmlInit_v2", out var initPtr)
                || !NativeLibrary.TryGetExport(lib, "nvmlShutdown", out var shutdownPtr)
                || !NativeLibrary.TryGetExport(lib, "nvmlDeviceGetHandleByIndex_v2", out var getHandlePtr)
                || !NativeLibrary.TryGetExport(lib, "nvmlDeviceGetName", out var getNamePtr)
                || !NativeLibrary.TryGetExport(lib, "nvmlDeviceGetMemoryInfo", out var getMemPtr)
                || !NativeLibrary.TryGetExport(lib, "nvmlDeviceGetTemperature", out var getTempPtr)
                || !NativeLibrary.TryGetExport(lib, "nvmlDeviceGetPowerUsage", out var getPowerPtr))
            {
                return null;
            }

            var nvmlInit = (delegate* unmanaged[Cdecl]<int>)initPtr;
            var nvmlShutdown = (delegate* unmanaged[Cdecl]<int>)shutdownPtr;
            var getHandle = (delegate* unmanaged[Cdecl]<uint, nint*, int>)getHandlePtr;
            var getName = (delegate* unmanaged[Cdecl]<nint, byte*, uint, int>)getNamePtr;
            var getMem = (delegate* unmanaged[Cdecl]<nint, NvmlMemory*, int>)getMemPtr;
            var getTemp = (delegate* unmanaged[Cdecl]<nint, int, uint*, int>)getTempPtr;
            var getPower = (delegate* unmanaged[Cdecl]<nint, uint*, int>)getPowerPtr;

            if (nvmlInit() != 0)
            {
                return null;
            }

            try
            {
                nint device = 0;
                if (getHandle(0, &device) != 0 || device == 0)
                {
                    return null;
                }

                Span<byte> nameBuf = stackalloc byte[96];
                nameBuf.Clear();
                string name = "NVIDIA GPU";
                fixed (byte* pName = nameBuf)
                {
                    if (getName(device, pName, (uint)nameBuf.Length) == 0)
                    {
                        var nul = nameBuf.IndexOf((byte)0);
                        name = System.Text.Encoding.UTF8.GetString(nul >= 0 ? nameBuf[..nul] : nameBuf);
                    }
                }

                NvmlMemory mem = default;
                _ = getMem(device, &mem);

                uint tempC = 0;
                _ = getTemp(device, NvmlTemperatureGpu, &tempC);

                uint milliwatts = 0;
                _ = getPower(device, &milliwatts);

                return new GpuLiveTelemetry(
                    Name: name,
                    TotalVramBytes: (long)mem.Total,
                    UsedVramBytes: (long)mem.Used,
                    TemperatureCelsius: (int)tempC,
                    PowerDrawWatts: Math.Round(milliwatts / 1000.0, 1),
                    IsSleepingD3Cold: false);
            }
            finally
            {
                _ = nvmlShutdown();
            }
        }
        finally
        {
            NativeLibrary.Free(lib);
        }
    }

    private static PowerSupplyTelemetry ReadWindowsPowerStatus()
    {
        if (!OperatingSystem.IsWindows() || !GetSystemPowerStatus(out var status))
        {
            return new PowerSupplyTelemetry(OnAcPower: true, BatteryPercent: null, IsDischarging: false);
        }

        // BatteryFlag 128 = No system battery; BatteryLifePercent 255 = Unknown
        var hasBattery = (status.BatteryFlag & 128) == 0 && status.BatteryLifePercent <= 100;
        var onAc = status.ACLineStatus == 1 || !hasBattery;
        int? pct = hasBattery ? status.BatteryLifePercent : null;
        return new PowerSupplyTelemetry(OnAcPower: onAc, BatteryPercent: pct, IsDischarging: hasBattery && !onAc);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NvmlMemory
    {
        public ulong Total;
        public ulong Free;
        public ulong Used;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowsSystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemPowerStatus(out WindowsSystemPowerStatus lpSystemPowerStatus);
}
