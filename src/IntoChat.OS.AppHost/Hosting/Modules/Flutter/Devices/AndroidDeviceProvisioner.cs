using DigitalBrain.Log;
using IntoChat.OS.Host.Execution;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Flutter.Aspire.Hosting;

internal sealed class AndroidDeviceProvisioner(ILogger<AndroidDeviceProvisioner> logger)
{
    public static string? ResolveAdbPath()
    {
        var adbFile = OperatingSystem.IsWindows() ? "adb.exe" : "adb";

        if (FlutterHostLaunch.TryResolveCommandOnPath("adb", out var onPath))
        {
            return onPath;
        }

        string?[] sdkRoots =
        [
            Environment.GetEnvironmentVariable("ANDROID_HOME"),
            Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk"),
        ];

        foreach (var root in sdkRoots)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            var candidate = Path.Combine(root.Trim().Trim('"'), "platform-tools", adbFile);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public async Task<string?> PrepareAsync(
        AndroidDebugTransport transport,
        string? explicitDevice,
        int kernelPort,
        CancellationToken cancellationToken)
    {
        var adbPath = ResolveAdbPath();
        if (adbPath is null)
        {
            logger.LogWarning("ADB was not found; skipping wireless connect and adb reverse setup.");
            return explicitDevice;
        }

        if (transport is AndroidDebugTransport.Wireless or AndroidDebugTransport.Auto)
        {
            await TryConnectWirelessDevicesAsync(adbPath, explicitDevice, cancellationToken).ConfigureAwait(false);
        }

        var selected = await ResolveTargetDeviceAsync(adbPath, transport, explicitDevice, cancellationToken)
            .ConfigureAwait(false);

        if (selected is not null)
        {
            logger.LogInformation("Selected Android target '{Device}' (transport: {Transport}).", selected, transport);
            await TryConfigureAdbReverseAsync(adbPath, selected, kernelPort, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            logger.LogWarning(
                "No online Android device matched transport '{Transport}'. Falling back to default Flutter Android target.",
                transport);
            await TryConfigureAdbReverseAsync(adbPath, null, kernelPort, cancellationToken).ConfigureAwait(false);
        }

        return selected;
    }

    public async Task<(string? Device, string Message)> ConnectWirelessAndReverseAsync(
        string? explicitDevice,
        int kernelPort,
        CancellationToken cancellationToken)
    {
        var adbPath = ResolveAdbPath();
        if (adbPath is null)
        {
            return (null, "ADB executable was not found in PATH or Android SDK platform-tools.");
        }

        var connected = await TryConnectWirelessDevicesAsync(adbPath, explicitDevice, cancellationToken)
            .ConfigureAwait(false);
        var selected = connected.FirstOrDefault()
            ?? await ResolveTargetDeviceAsync(adbPath, AndroidDebugTransport.Wireless, explicitDevice, cancellationToken)
                .ConfigureAwait(false);

        if (selected is null)
        {
            return (null, "No paired wireless Android devices found via ADB mDNS (_adb-tls-connect._tcp).");
        }

        await TryConfigureAdbReverseAsync(adbPath, selected, kernelPort, cancellationToken).ConfigureAwait(false);
        logger.LogInformation(
            "Connected wireless Android device '{Device}' and configured adb reverse tcp:{Port}.",
            selected,
            kernelPort);
        return (selected, $"Connected to {selected} (adb reverse tcp:{kernelPort}).");
    }

    private async Task<IReadOnlyList<string>> TryConnectWirelessDevicesAsync(
        string adbPath,
        string? explicitDevice,
        CancellationToken cancellationToken)
    {
        var connected = new List<string>();
        var targets = new List<string>();

        if (!string.IsNullOrWhiteSpace(explicitDevice) && IsWirelessSerial(explicitDevice))
        {
            targets.Add(explicitDevice.Trim());
        }
        else
        {
            var mdns = await RunAdbAsync(adbPath, ["mdns", "services"], TimeSpan.FromSeconds(4), cancellationToken)
                .ConfigureAwait(false);
            if (mdns.ExitCode == 0)
            {
                targets.AddRange(ParseMdnsConnectEndpoints(mdns.StdOut));
            }
        }

        foreach (var target in targets.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var result = await RunAdbAsync(adbPath, ["connect", target], TimeSpan.FromSeconds(5), cancellationToken)
                .ConfigureAwait(false);
            if (result.ExitCode == 0
                && (result.StdOut.Contains("connected to", StringComparison.OrdinalIgnoreCase)
                    || result.StdOut.Contains("already connected", StringComparison.OrdinalIgnoreCase)))
            {
                connected.Add(target);
                logger.LogInformation("ADB wireless connect succeeded for {Target}.", target);
            }
            else
            {
                logger.LogDebug("ADB wireless connect for {Target} returned: {Output}", target, result.StdOut.Trim());
            }
        }

        return connected;
    }

    private async Task<string?> ResolveTargetDeviceAsync(
        string adbPath,
        AndroidDebugTransport transport,
        string? explicitDevice,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(explicitDevice))
        {
            return explicitDevice.Trim();
        }

        var devices = await RunAdbAsync(adbPath, ["devices", "-l"], TimeSpan.FromSeconds(4), cancellationToken)
            .ConfigureAwait(false);
        if (devices.ExitCode != 0)
        {
            return null;
        }

        var online = ParseOnlineDeviceSerials(devices.StdOut);
        if (online.Count == 0)
        {
            return null;
        }

        return transport switch
        {
            AndroidDebugTransport.Wireless => online.FirstOrDefault(IsWirelessSerial),
            AndroidDebugTransport.Usb => online.FirstOrDefault(static s => !IsWirelessSerial(s)),
            AndroidDebugTransport.Auto => online.FirstOrDefault(IsWirelessSerial) ?? online[0],
            _ => online[0],
        };
    }

    private async Task TryConfigureAdbReverseAsync(
        string adbPath,
        string? deviceSerial,
        int kernelPort,
        CancellationToken cancellationToken)
    {
        try
        {
            List<string> args = string.IsNullOrWhiteSpace(deviceSerial)
                ? ["reverse", $"tcp:{kernelPort}", $"tcp:{kernelPort}"]
                : ["-s", deviceSerial, "reverse", $"tcp:{kernelPort}", $"tcp:{kernelPort}"];

            await RunAdbAsync(adbPath, args, TimeSpan.FromSeconds(4), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Skipped adb reverse tcp:{Port} setup for Android client.", kernelPort);
        }
    }

    private async Task<(int ExitCode, string StdOut, string StdErr)> RunAdbAsync(
        string adbPath,
        IReadOnlyList<string> args,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await HostProcess.RunAsync(new HostProcessRequest(adbPath, args) { Timeout = timeout }, cancellationToken).ConfigureAwait(false);
            return (result.ExitCode, result.Output, result.Error);
        }
        catch (Exception ex)
        {
            logger.LogSwallowed(ex, $"running adb '{adbPath}'");
            return (-1, string.Empty, ex.Message);
        }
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
}
