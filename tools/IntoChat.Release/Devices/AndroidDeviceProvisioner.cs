using IntoChat.Host.Execution;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host.Protocol;
using IntoChat.Sdk.UI.Host.Protocol.Shared;
using IntoChat.Sdk.UI.Protocol;
using Microsoft.Extensions.Logging;

namespace IntoChat.Release.Devices;

public sealed partial class AndroidDeviceProvisioner(ILogger<AndroidDeviceProvisioner> logger)
    : MobileDeviceProvisionerBase(logger)
{
    public static string? ResolveAdbPath()
    {
        var platformTools = new[]
        {
            Environment.GetEnvironmentVariable("ANDROID_HOME"),
            Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk"),
        }
        .Where(static r => !string.IsNullOrWhiteSpace(r))
        .Select(static r => Path.Combine(r!.Trim().Trim('"'), "platform-tools"))
        .ToArray();

        return ExecutableLocator.TryResolve("adb", out var adbPath, platformTools) ? adbPath : null;
    }

    public async Task<string?> PrepareAsync(
        AndroidDebugTransport transport,
        string? explicitDevice,
        int kernelPort,
        CancellationToken cancellationToken)
    {
        if (ResolveAdbPath() is not { } adbPath)
        {
            WarnAdbMissing(Logger);
            return explicitDevice;
        }

        if (transport is AndroidDebugTransport.Wireless or AndroidDebugTransport.Auto)
        {
            await TryConnectWirelessDevicesAsync(adbPath, explicitDevice, cancellationToken).ConfigureAwait(false);
        }

        var selected = await ResolveTargetDeviceAsync(adbPath, transport, explicitDevice, cancellationToken).ConfigureAwait(false);
        if (selected is not null)
        {
            InfoAndroidTargetSelected(Logger, selected, transport);
        }
        else
        {
            WarnNoMatchingAndroidDevice(Logger, transport);
        }

        await TryConfigureAdbReverseAsync(adbPath, selected, kernelPort, cancellationToken).ConfigureAwait(false);
        return selected;
    }

    public async Task<(string? Device, string Message)> ConnectWirelessAndReverseAsync(
        string? explicitDevice,
        int kernelPort,
        CancellationToken cancellationToken)
    {
        if (ResolveAdbPath() is not { } adbPath)
        {
            return (null, "ADB executable was not found in PATH or Android SDK platform-tools.");
        }

        var connected = await TryConnectWirelessDevicesAsync(adbPath, explicitDevice, cancellationToken).ConfigureAwait(false);
        var selected = connected.FirstOrDefault()
            ?? await ResolveTargetDeviceAsync(adbPath, AndroidDebugTransport.Wireless, explicitDevice, cancellationToken).ConfigureAwait(false);

        if (selected is null)
        {
            return (null, "No paired wireless Android devices found via ADB mDNS (_adb-tls-connect._tcp).");
        }

        await TryConfigureAdbReverseAsync(adbPath, selected, kernelPort, cancellationToken).ConfigureAwait(false);
        InfoWirelessConnected(Logger, selected, kernelPort);
        return (selected, $"Connected to {selected} (adb reverse tcp:{kernelPort}).");
    }

    public static IReadOnlyList<string> ParseMdnsConnectEndpoints(string output)
    {
        var endpoints = new List<string>();
        foreach (var rawLine in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (!line.Contains("_adb-tls-connect._tcp", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 3)
            {
                endpoints.Add(parts[^1]);
            }
        }

        return endpoints;
    }

    public static IReadOnlyList<string> ParseOnlineDeviceSerials(string output)
    {
        var serials = new List<string>();
        foreach (var rawLine in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && string.Equals(parts[1], "device", StringComparison.OrdinalIgnoreCase))
            {
                serials.Add(parts[0]);
            }
        }

        return serials;
    }

    public static bool IsWirelessSerial(string serial)
        => serial.Contains(':', StringComparison.Ordinal)
            || serial.Contains("_adb-tls-connect._tcp", StringComparison.OrdinalIgnoreCase);

    private async Task<IReadOnlyList<string>> TryConnectWirelessDevicesAsync(
        string adbPath,
        string? explicitDevice,
        CancellationToken cancellationToken)
    {
        var targets = await ResolveWirelessTargetsAsync(adbPath, explicitDevice, cancellationToken).ConfigureAwait(false);
        var connected = new List<string>();
        foreach (var target in targets.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var result = await RunCliAsync(adbPath, ["connect", target], TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
            if (result.ExitCode == 0 && (result.StdOut.Contains("connected to", StringComparison.OrdinalIgnoreCase) || result.StdOut.Contains("already connected", StringComparison.OrdinalIgnoreCase)))
            {
                connected.Add(target);
                InfoAdbConnectSucceeded(Logger, target);
            }
            else
            {
                DebugAdbConnectResult(Logger, target, result.StdOut.Trim());
            }
        }

        return connected;
    }

    private async Task<List<string>> ResolveWirelessTargetsAsync(string adbPath, string? explicitDevice, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(explicitDevice) && IsWirelessSerial(explicitDevice))
        {
            return [explicitDevice.Trim()];
        }

        var mdns = await RunCliAsync(adbPath, ["mdns", "services"], TimeSpan.FromSeconds(4), cancellationToken).ConfigureAwait(false);
        return mdns.ExitCode == 0 ? [.. ParseMdnsConnectEndpoints(mdns.StdOut)] : [];
    }

    private async Task<string?> ResolveTargetDeviceAsync(string adbPath, AndroidDebugTransport transport, string? explicitDevice, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(explicitDevice)) { return explicitDevice.Trim(); }
        var devices = await RunCliAsync(adbPath, ["devices", "-l"], TimeSpan.FromSeconds(4), cancellationToken).ConfigureAwait(false);
        if (devices.ExitCode != 0) { return null; }
        var online = ParseOnlineDeviceSerials(devices.StdOut);
        if (online.Count == 0) { return null; }
        return transport switch
        {
            AndroidDebugTransport.Wireless => online.FirstOrDefault(IsWirelessSerial),
            AndroidDebugTransport.Usb => online.FirstOrDefault(static s => !IsWirelessSerial(s)),
            AndroidDebugTransport.Auto => online.FirstOrDefault(IsWirelessSerial) ?? online[0],
            _ => online[0],
        };
    }

    private async Task TryConfigureAdbReverseAsync(string adbPath, string? deviceSerial, int kernelPort, CancellationToken cancellationToken)
    {
        try
        {
            List<string> args = string.IsNullOrWhiteSpace(deviceSerial)
                ? ["reverse", $"tcp:{kernelPort}", $"tcp:{kernelPort}"]
                : ["-s", deviceSerial, "reverse", $"tcp:{kernelPort}", $"tcp:{kernelPort}"];
            _ = await RunCliAsync(adbPath, args, TimeSpan.FromSeconds(4), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            DebugAdbReverseSkipped(Logger, ex, kernelPort);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "ADB was not found; skipping wireless connect and adb reverse setup.")]
    private static partial void WarnAdbMissing(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Selected Android target '{Device}' (transport: {Transport}).")]
    private static partial void InfoAndroidTargetSelected(ILogger logger, string device, AndroidDebugTransport transport);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No online Android device matched transport '{Transport}'. Falling back to default Flutter Android target.")]
    private static partial void WarnNoMatchingAndroidDevice(ILogger logger, AndroidDebugTransport transport);

    [LoggerMessage(Level = LogLevel.Information, Message = "Connected wireless Android device '{Device}' and configured adb reverse tcp:{Port}.")]
    private static partial void InfoWirelessConnected(ILogger logger, string device, int port);

    [LoggerMessage(Level = LogLevel.Information, Message = "ADB wireless connect succeeded for {Target}.")]
    private static partial void InfoAdbConnectSucceeded(ILogger logger, string target);

    [LoggerMessage(Level = LogLevel.Debug, Message = "ADB wireless connect for {Target} returned: {Output}")]
    private static partial void DebugAdbConnectResult(ILogger logger, string target, string output);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipped adb reverse tcp:{Port} setup for Android client.")]
    private static partial void DebugAdbReverseSkipped(ILogger logger, Exception exception, int port);
}
