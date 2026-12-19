using System.Runtime.InteropServices;
using System.Text;

namespace IntoChat.OS.Host.Devices;

public sealed class NvmlAndPowerTelemetryProbe(
    Func<GpuLiveTelemetry?>? gpuOverride = null,
    Func<PowerSupplyTelemetry>? powerOverride = null)
{
    public GpuLiveTelemetry? ReadGpuTelemetry(
        string linuxPciDevicesRoot = "/sys/bus/pci/devices",
        string linuxProcNvidiaGpusRoot = "/proc/driver/nvidia/gpus")
    {
        if (gpuOverride is not null) { return gpuOverride(); }
        if (OperatingSystem.IsLinux()
            && TryDetectSleepingLinuxNvidiaD3Cold(linuxPciDevicesRoot, linuxProcNvidiaGpusRoot, out var sleepingGpu))
        {
            return sleepingGpu;
        }
        return NvmlNativeProbe.TryQueryLiveNvml();
    }

    public PowerSupplyTelemetry ReadPowerSupplyTelemetry(string linuxPowerSupplyRoot = "/sys/class/power_supply")
    {
        if (powerOverride is not null) { return powerOverride(); }
        if (OperatingSystem.IsLinux()) { return ReadLinuxSysfsPowerSupply(linuxPowerSupplyRoot); }
        return OperatingSystem.IsWindows()
            ? NvmlNativeProbe.ReadWindowsPowerStatus()
            : new PowerSupplyTelemetry(OnAcPower: true, BatteryPercent: null, IsDischarging: false);
    }

    public static bool TryDetectSleepingLinuxNvidiaD3Cold(string pciDevicesRoot, string procNvidiaGpusRoot, out GpuLiveTelemetry? sleepingTelemetry)
        => SysfsTelemetryProbe.TryDetectSleepingLinuxNvidiaD3Cold(pciDevicesRoot, procNvidiaGpusRoot, out sleepingTelemetry);

    public static PowerSupplyTelemetry ReadLinuxSysfsPowerSupply(string powerSupplyRoot)
        => SysfsTelemetryProbe.ReadLinuxSysfsPowerSupply(powerSupplyRoot);
}

internal static unsafe partial class NvmlNativeProbe
{
    private const int NvmlTemperatureGpu = 0;

    public static GpuLiveTelemetry? TryQueryLiveNvml()
    {
        var libName = OperatingSystem.IsWindows() ? "nvml.dll" : "libnvidia-ml.so.1";
        if (!NativeLibrary.TryLoad(libName, out var lib)) { return null; }
        try { return TryResolveExports(lib, out var exports) ? QueryWithExports(exports) : null; }
        finally { NativeLibrary.Free(lib); }
    }

    public static PowerSupplyTelemetry ReadWindowsPowerStatus()
    {
        if (!OperatingSystem.IsWindows() || !GetSystemPowerStatus(out var status))
        {
            return new PowerSupplyTelemetry(OnAcPower: true, BatteryPercent: null, IsDischarging: false);
        }
        var hasBattery = (status.BatteryFlag & 128) == 0 && status.BatteryLifePercent <= 100;
        var onAc = status.ACLineStatus == 1 || !hasBattery;
        return new PowerSupplyTelemetry(onAc, hasBattery ? status.BatteryLifePercent : null, hasBattery && !onAc);
    }

    private static bool TryResolveExports(nint lib, out NvmlExports exports)
    {
        exports = default;
        if (!NativeLibrary.TryGetExport(lib, "nvmlInit_v2", out var initPtr)
            || !NativeLibrary.TryGetExport(lib, "nvmlShutdown", out var shutdownPtr)
            || !NativeLibrary.TryGetExport(lib, "nvmlDeviceGetHandleByIndex_v2", out var getHandlePtr)
            || !NativeLibrary.TryGetExport(lib, "nvmlDeviceGetName", out var getNamePtr)
            || !NativeLibrary.TryGetExport(lib, "nvmlDeviceGetMemoryInfo", out var getMemPtr)
            || !NativeLibrary.TryGetExport(lib, "nvmlDeviceGetTemperature", out var getTempPtr)
            || !NativeLibrary.TryGetExport(lib, "nvmlDeviceGetPowerUsage", out var getPowerPtr))
        {
            return false;
        }
        exports = new NvmlExports(initPtr, shutdownPtr, getHandlePtr, getNamePtr, getMemPtr, getTempPtr, getPowerPtr);
        return true;
    }

    private static GpuLiveTelemetry? QueryWithExports(in NvmlExports exports)
    {
        var nvmlInit = (delegate* unmanaged[Cdecl]<int>)exports.Init;
        var nvmlShutdown = (delegate* unmanaged[Cdecl]<int>)exports.Shutdown;
        if (nvmlInit() != 0) { return null; }
        try
        {
            var getHandle = (delegate* unmanaged[Cdecl]<uint, nint*, int>)exports.GetHandle;
            nint device = 0;
            return getHandle(0, &device) == 0 && device != 0 ? ReadDeviceTelemetry(exports, device) : null;
        }
        finally { _ = nvmlShutdown(); }
    }

    private static GpuLiveTelemetry ReadDeviceTelemetry(in NvmlExports exports, nint device)
    {
        var getName = (delegate* unmanaged[Cdecl]<nint, byte*, uint, int>)exports.GetName;
        var getMem = (delegate* unmanaged[Cdecl]<nint, NvmlMemory*, int>)exports.GetMem;
        var getTemp = (delegate* unmanaged[Cdecl]<nint, int, uint*, int>)exports.GetTemp;
        var getPower = (delegate* unmanaged[Cdecl]<nint, uint*, int>)exports.GetPower;
        NvmlMemory mem = default;
        _ = getMem(device, &mem);
        uint tempC = 0, milliwatts = 0;
        _ = getTemp(device, NvmlTemperatureGpu, &tempC);
        _ = getPower(device, &milliwatts);
        return new GpuLiveTelemetry(ReadDeviceName(getName, device), (long)mem.Total, (long)mem.Used, (int)tempC, Math.Round(milliwatts / 1000.0, 1), false);
    }

    private static string ReadDeviceName(delegate* unmanaged[Cdecl]<nint, byte*, uint, int> getName, nint device)
    {
        Span<byte> nameBuf = stackalloc byte[96];
        nameBuf.Clear();
        fixed (byte* pName = nameBuf)
        {
            if (getName(device, pName, (uint)nameBuf.Length) == 0)
            {
                var nul = nameBuf.IndexOf((byte)0);
                return Encoding.UTF8.GetString(nul >= 0 ? nameBuf[..nul] : nameBuf);
            }
        }
        return "NVIDIA GPU";
    }

    private readonly record struct NvmlExports(nint Init, nint Shutdown, nint GetHandle, nint GetName, nint GetMem, nint GetTemp, nint GetPower);

    [StructLayout(LayoutKind.Sequential)]
    private struct NvmlMemory { public ulong Total; public ulong Free; public ulong Used; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowsSystemPowerStatus { public byte ACLineStatus; public byte BatteryFlag; public byte BatteryLifePercent; public byte SystemStatusFlag; public int BatteryLifeTime; public int BatteryFullLifeTime; }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemPowerStatus(out WindowsSystemPowerStatus lpSystemPowerStatus);
}
