using System.Globalization;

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

internal static class SysfsTelemetryProbe
{
    public static bool TryDetectSleepingLinuxNvidiaD3Cold(
        string pciDevicesRoot,
        string procNvidiaGpusRoot,
        out GpuLiveTelemetry? sleepingTelemetry)
    {
        sleepingTelemetry = null;
        if (!System.IO.Directory.Exists(pciDevicesRoot)) { return false; }
        try { return TryScanNvidiaPciDevices(pciDevicesRoot, procNvidiaGpusRoot, out sleepingTelemetry); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    public static PowerSupplyTelemetry ReadLinuxSysfsPowerSupply(string powerSupplyRoot)
    {
        if (!System.IO.Directory.Exists(powerSupplyRoot)) { return new PowerSupplyTelemetry(OnAcPower: true, BatteryPercent: null, IsDischarging: false); }
        bool? acOnline = null;
        int? batteryCapacity = null;
        var discharging = false;
        try
        {
            foreach (var dir in System.IO.Directory.EnumerateDirectories(powerSupplyRoot))
            {
                ReadPowerSupplyDirectory(dir, ref acOnline, ref batteryCapacity, ref discharging);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new PowerSupplyTelemetry(OnAcPower: true, BatteryPercent: null, IsDischarging: false);
        }

        var effectiveAc = acOnline ?? !discharging;
        return new PowerSupplyTelemetry(effectiveAc, batteryCapacity, discharging && !effectiveAc);
    }

    private static bool TryScanNvidiaPciDevices(string pciDevicesRoot, string procNvidiaGpusRoot, out GpuLiveTelemetry? sleepingTelemetry)
    {
        var foundAnyNvidia = false;
        var allNvidiaSuspended = true;
        var gpuName = "NVIDIA Discrete GPU";
        foreach (var devDir in System.IO.Directory.EnumerateDirectories(pciDevicesRoot))
        {
            if (!IsNvidiaGpuDirectory(devDir)) { continue; }
            foundAnyNvidia = true;
            gpuName = ReadNvidiaGpuModel(procNvidiaGpusRoot, Path.GetFileName(devDir)) ?? gpuName;
            if (!IsPciDeviceSuspended(devDir)) { allNvidiaSuspended = false; }
        }

        sleepingTelemetry = foundAnyNvidia && allNvidiaSuspended
            ? new GpuLiveTelemetry(gpuName, 0, 0, 0, 0.0, IsSleepingD3Cold: true)
            : null;
        return sleepingTelemetry is not null;
    }

    private static bool IsNvidiaGpuDirectory(string devDir)
    {
        var vendorPath = Path.Combine(devDir, "vendor");
        var classPath = Path.Combine(devDir, "class");
        if (!File.Exists(vendorPath) || !File.Exists(classPath)) { return false; }
        var vendorHex = File.ReadAllText(vendorPath).Trim();
        var classHex = File.ReadAllText(classPath).Trim();
        return vendorHex.Equals("0x10de", StringComparison.OrdinalIgnoreCase)
            && (classHex.StartsWith("0x0300", StringComparison.OrdinalIgnoreCase)
                || classHex.StartsWith("0x0302", StringComparison.OrdinalIgnoreCase));
    }

    private static string? ReadNvidiaGpuModel(string procNvidiaGpusRoot, string bdf)
    {
        var infoFile = Path.Combine(procNvidiaGpusRoot, bdf, "information");
        if (!File.Exists(infoFile)) { return null; }
        foreach (var line in File.ReadLines(infoFile))
        {
            if (line.StartsWith("Model:", StringComparison.OrdinalIgnoreCase))
            {
                var parsedModel = line["Model:".Length..].Trim();
                if (parsedModel.Length > 0) { return parsedModel; }
            }
        }
        return null;
    }

    private static bool IsPciDeviceSuspended(string devDir)
    {
        var runtimeStatusPath = Path.Combine(devDir, "power", "runtime_status");
        var powerStatePath = Path.Combine(devDir, "power_state");
        var runtimeStatus = File.Exists(runtimeStatusPath) ? File.ReadAllText(runtimeStatusPath).Trim() : string.Empty;
        var powerState = File.Exists(powerStatePath) ? File.ReadAllText(powerStatePath).Trim() : string.Empty;
        return string.Equals(runtimeStatus, "suspended", StringComparison.OrdinalIgnoreCase)
            || string.Equals(powerState, "D3cold", StringComparison.OrdinalIgnoreCase);
    }

    private static void ReadPowerSupplyDirectory(string dir, ref bool? acOnline, ref int? batteryCapacity, ref bool discharging)
    {
        var dirName = Path.GetFileName(dir);
        var typePath = Path.Combine(dir, "type");
        var supplyType = File.Exists(typePath) ? File.ReadAllText(typePath).Trim() : dirName;

        if (supplyType.Equals("Mains", StringComparison.OrdinalIgnoreCase)
            || supplyType.Equals("USB", StringComparison.OrdinalIgnoreCase)
            || dirName.StartsWith("AC", StringComparison.OrdinalIgnoreCase)
            || dirName.StartsWith("ADP", StringComparison.OrdinalIgnoreCase))
        {
            var onlinePath = Path.Combine(dir, "online");
            if (File.Exists(onlinePath)) { acOnline = File.ReadAllText(onlinePath).Trim() == "1" || (acOnline ?? false); }
            return;
        }

        if (supplyType.Equals("Battery", StringComparison.OrdinalIgnoreCase)
            || dirName.StartsWith("BAT", StringComparison.OrdinalIgnoreCase))
        {
            ReadBatteryState(dir, ref batteryCapacity, ref discharging);
        }
    }

    private static void ReadBatteryState(string dir, ref int? batteryCapacity, ref bool discharging)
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
