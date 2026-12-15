using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using IntoChat.OS.Host.Execution;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Flutter.Aspire.Hosting;

internal sealed partial class IosDeviceProvisioner(ILogger<IosDeviceProvisioner> logger)
{
    public async Task<FlutterClientTargets.IosDeviceCandidate?> ResolveTargetDeviceAsync(
        IosDebugTransport transport,
        string? explicitDevice,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(explicitDevice))
        {
            return new FlutterClientTargets.IosDeviceCandidate(explicitDevice.Trim(), explicitDevice.Trim(), transport);
        }

        var candidates = new List<FlutterClientTargets.IosDeviceCandidate>();

        if (transport is IosDebugTransport.Auto or IosDebugTransport.Wireless or IosDebugTransport.Usb)
        {
            var devicectlJson = await TryRunDevicectlListAsync(cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(devicectlJson))
            {
                candidates.AddRange(ParseDevicectlDevices(devicectlJson, logger));
            }
        }

        if (transport is IosDebugTransport.Auto or IosDebugTransport.Simulator)
        {
            var simctl = await RunProcessAsync(
                "xcrun",
                ["simctl", "list", "devices", "booted", "--json"],
                TimeSpan.FromSeconds(5),
                cancellationToken).ConfigureAwait(false);
            if (simctl.ExitCode == 0 && !string.IsNullOrWhiteSpace(simctl.StdOut))
            {
                candidates.AddRange(ParseSimctlBootedDevices(simctl.StdOut, logger));
            }
        }

        var selected = SelectIosDevice(candidates, transport);
        if (selected is not null)
        {
            logger.LogInformation(
                "Selected iOS target '{Name}' ({Id}, transport: {Transport}).",
                selected.Name,
                selected.Id,
                selected.Transport);
        }

        return selected;
    }

    private async Task<string?> TryRunDevicectlListAsync(CancellationToken cancellationToken)
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"intochat-devicectl-{Guid.NewGuid():N}.json");
        try
        {
            var result = await RunProcessAsync(
                "xcrun",
                ["devicectl", "list", "devices", "--json-output", tempFile],
                TimeSpan.FromSeconds(8),
                cancellationToken).ConfigureAwait(false);
            if (result.ExitCode == 0 && File.Exists(tempFile))
            {
                return await File.ReadAllTextAsync(tempFile, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Skipped xcrun devicectl iOS device discovery.");
        }
        finally
        {
            try
            {
                if (File.Exists(tempFile))
                {
                    File.Delete(tempFile);
                }
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Failed to delete temporary devicectl output '{Path}'.", tempFile);
            }
        }

        return null;
    }

    private async Task<(int ExitCode, string StdOut, string StdErr)> RunProcessAsync(
        string command,
        IReadOnlyList<string> args,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await HostProcess.RunAsync(new HostProcessRequest(command, args) { Timeout = timeout }, cancellationToken, logger).ConfigureAwait(false);
            return (result.ExitCode, result.Output, result.Error);
        }
        catch (Exception ex)
        {
            Warn_running(logger, ex, command);
            return (-1, string.Empty, ex.Message);
        }
    }

    public static IReadOnlyList<FlutterClientTargets.IosDeviceCandidate> ParseDevicectlDevices(string json, ILogger? logger = null)
    {
        var devices = new List<FlutterClientTargets.IosDeviceCandidate>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("result", out var result)
                || !result.TryGetProperty("devices", out var list)
                || list.ValueKind != JsonValueKind.Array)
            {
                return devices;
            }

            foreach (var item in list.EnumerateArray())
            {
                if (!item.TryGetProperty("hardwareProperties", out var hw)
                    || !hw.TryGetProperty("udid", out var udidEl))
                {
                    continue;
                }

                var udid = udidEl.GetString();
                if (string.IsNullOrWhiteSpace(udid))
                {
                    continue;
                }

                var platform = hw.TryGetProperty("platform", out var platEl) ? platEl.GetString() : null;
                if (!string.IsNullOrWhiteSpace(platform)
                    && !platform.Contains("iOS", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var name = item.TryGetProperty("deviceProperties", out var dp)
                    && dp.TryGetProperty("name", out var nameEl)
                    ? nameEl.GetString() ?? udid
                    : udid;

                var transportType = item.TryGetProperty("connectionProperties", out var cp)
                    && cp.TryGetProperty("transportType", out var ttEl)
                    ? ttEl.GetString()
                    : null;

                var pairingState = item.TryGetProperty("connectionProperties", out var cp2)
                    && cp2.TryGetProperty("pairingState", out var psEl)
                    ? psEl.GetString()
                    : null;
                if (!string.IsNullOrWhiteSpace(pairingState)
                    && !string.Equals(pairingState, "paired", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var transport = string.Equals(transportType, "localNetwork", StringComparison.OrdinalIgnoreCase)
                    ? IosDebugTransport.Wireless
                    : IosDebugTransport.Usb;

                devices.Add(new FlutterClientTargets.IosDeviceCandidate(udid, name, transport));
            }
        }
        catch (JsonException ex)
        {
            logger?.LogDebug(ex, "Failed to parse xcrun devicectl JSON output.");
        }

        return devices;
    }

    public static IReadOnlyList<FlutterClientTargets.IosDeviceCandidate> ParseSimctlBootedDevices(string json, ILogger? logger = null)
    {
        var devices = new List<FlutterClientTargets.IosDeviceCandidate>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("devices", out var runtimeMap)
                || runtimeMap.ValueKind != JsonValueKind.Object)
            {
                return devices;
            }

            foreach (var runtime in runtimeMap.EnumerateObject())
            {
                if (!runtime.Name.Contains("iOS", StringComparison.OrdinalIgnoreCase)
                    || runtime.Value.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var sim in runtime.Value.EnumerateArray())
                {
                    var state = sim.TryGetProperty("state", out var stateEl) ? stateEl.GetString() : null;
                    if (!string.Equals(state, "Booted", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var udid = sim.TryGetProperty("udid", out var udidEl) ? udidEl.GetString() : null;
                    var name = sim.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : udid;
                    if (!string.IsNullOrWhiteSpace(udid))
                    {
                        devices.Add(new FlutterClientTargets.IosDeviceCandidate(udid, name ?? udid, IosDebugTransport.Simulator));
                    }
                }
            }
        }
        catch (JsonException ex)
        {
            logger?.LogDebug(ex, "Failed to parse xcrun simctl JSON output.");
        }

        return devices;
    }

    public static FlutterClientTargets.IosDeviceCandidate? SelectIosDevice(
        IReadOnlyList<FlutterClientTargets.IosDeviceCandidate> candidates,
        IosDebugTransport transport)
    {
        if (candidates.Count == 0)
        {
            return null;
        }

        return transport switch
        {
            IosDebugTransport.Wireless => candidates.FirstOrDefault(static d => d.Transport == IosDebugTransport.Wireless),
            IosDebugTransport.Usb => candidates.FirstOrDefault(static d => d.Transport == IosDebugTransport.Usb),
            IosDebugTransport.Simulator => candidates.FirstOrDefault(static d => d.Transport == IosDebugTransport.Simulator),
            IosDebugTransport.Auto =>
                candidates.FirstOrDefault(static d => d.Transport == IosDebugTransport.Wireless)
                ?? candidates.FirstOrDefault(static d => d.Transport == IosDebugTransport.Usb)
                ?? candidates.FirstOrDefault(static d => d.Transport == IosDebugTransport.Simulator),
            _ => candidates[0],
        };
    }

    public static string ResolveIosUiBase(string? configuredUiBase, int kernelPort, bool isSimulator, ILogger? logger = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredUiBase))
        {
            return configuredUiBase.Trim();
        }

        if (isSimulator)
        {
            return $"http://127.0.0.1:{kernelPort}";
        }

        var lanIp = TryGetHostLanIpv4(logger);
        return lanIp is not null
            ? $"http://{lanIp}:{kernelPort}"
            : $"http://127.0.0.1:{kernelPort}";
    }

    private static string? TryGetHostLanIpv4(ILogger? logger)
    {
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up
                    || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                foreach (var addr in nic.GetIPProperties().UnicastAddresses)
                {
                    if (addr.Address.AddressFamily == AddressFamily.InterNetwork
                        && !System.Net.IPAddress.IsLoopback(addr.Address))
                    {
                        return addr.Address.ToString();
                    }
                }
            }
        }
        catch (Exception ex)
        {
            logger?.LogDebug(ex, "Could not determine host LAN IPv4 address for iOS client.");
        }

        return null;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "running '{command}'")]
    private static partial void Warn_running(ILogger logger, Exception exception, string command);
}
