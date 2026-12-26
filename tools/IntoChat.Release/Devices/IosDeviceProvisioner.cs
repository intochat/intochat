using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host.Protocol;
using IntoChat.Sdk.UI.Host.Protocol.Shared;
using IntoChat.Sdk.UI.Protocol;
using Microsoft.Extensions.Logging;

namespace IntoChat.Release.Devices;

public sealed record IosDeviceCandidate(string Id, string Name, IosDebugTransport Transport);

public sealed partial class IosDeviceProvisioner(ILogger<IosDeviceProvisioner> logger)
    : MobileDeviceProvisionerBase(logger)
{
    public async Task<IosDeviceCandidate?> ResolveTargetDeviceAsync(IosDebugTransport transport, string? explicitDevice, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(explicitDevice)) { return new IosDeviceCandidate(explicitDevice.Trim(), explicitDevice.Trim(), transport); }
        var candidates = new List<IosDeviceCandidate>();
        if (transport is IosDebugTransport.Auto or IosDebugTransport.Wireless or IosDebugTransport.Usb
            && await TryRunDevicectlListAsync(cancellationToken).ConfigureAwait(false) is { Length: > 0 } devicectlJson)
        {
            candidates.AddRange(ParseDevicectlDevices(devicectlJson, Logger));
        }

        if (transport is IosDebugTransport.Auto or IosDebugTransport.Simulator)
        {
            var simctl = await RunCliAsync("xcrun", ["simctl", "list", "devices", "booted", "--json"], TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
            if (simctl.ExitCode == 0 && !string.IsNullOrWhiteSpace(simctl.StdOut)) { candidates.AddRange(ParseSimctlBootedDevices(simctl.StdOut, Logger)); }
        }

        var selected = SelectIosDevice(candidates, transport);
        if (selected is not null) { InfoIosTargetSelected(Logger, selected.Name, selected.Id, selected.Transport); }
        return selected;
    }

    public static IReadOnlyList<IosDeviceCandidate> ParseDevicectlDevices(string json, ILogger? logger = null)
    {
        try
        {
            var parsed = JsonSerializer.Deserialize(json, ReleaseJsonContext.Default.DevicectlOutput);
            return parsed?.Result?.Devices is { Length: > 0 } list
                ? [.. list.Select(TryMapDevicectlDevice).Where(static d => d is not null)!]
                : [];
        }
        catch (JsonException ex)
        {
            if (logger is not null) { DebugDevicectlParseFailed(logger, ex); }
            return [];
        }
    }

    public static IReadOnlyList<IosDeviceCandidate> ParseSimctlBootedDevices(string json, ILogger? logger = null)
    {
        try
        {
            var parsed = JsonSerializer.Deserialize(json, ReleaseJsonContext.Default.SimctlOutput);
            if (parsed?.Devices is null)
            {
                return [];
            }

            return
            [
                .. parsed.Devices
                    .Where(static kv => kv.Key.Contains("iOS", StringComparison.OrdinalIgnoreCase))
                    .SelectMany(static kv => kv.Value)
                    .Where(static sim => string.Equals(sim.State, "Booted", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(sim.Udid))
                    .Select(static sim => new IosDeviceCandidate(sim.Udid!, sim.Name ?? sim.Udid!, IosDebugTransport.Simulator)),
            ];
        }
        catch (JsonException ex)
        {
            if (logger is not null) { DebugSimctlParseFailed(logger, ex); }
            return [];
        }
    }

    public static IosDeviceCandidate? SelectIosDevice(IReadOnlyList<IosDeviceCandidate> candidates, IosDebugTransport transport)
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
        return lanIp is not null ? $"http://{lanIp}:{kernelPort}" : $"http://127.0.0.1:{kernelPort}";
    }

    private async Task<string?> TryRunDevicectlListAsync(CancellationToken cancellationToken)
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"intochat-devicectl-{Guid.NewGuid():N}.json");
        try
        {
            var result = await RunCliAsync("xcrun", ["devicectl", "list", "devices", "--json-output", tempFile], TimeSpan.FromSeconds(8), cancellationToken).ConfigureAwait(false);
            return result.ExitCode == 0 && File.Exists(tempFile)
                ? await File.ReadAllTextAsync(tempFile, cancellationToken).ConfigureAwait(false)
                : null;
        }
        catch (IOException ex)
        {
            DebugDevicectlSkipped(Logger, ex);
            return null;
        }
        finally
        {
            TryDeleteTempFile(tempFile);
        }
    }

    private void TryDeleteTempFile(string path)
    {
        try
        {
            if (File.Exists(path)) { File.Delete(path); }
        }
        catch (IOException ex)
        {
            DebugTempDeleteFailed(Logger, ex, path);
        }
    }

    private static IosDeviceCandidate? TryMapDevicectlDevice(DevicectlDevice item)
    {
        var udid = item.HardwareProperties?.Udid;
        if (string.IsNullOrWhiteSpace(udid)) { return null; }

        var platform = item.HardwareProperties?.Platform;
        if (!string.IsNullOrWhiteSpace(platform) && !platform.Contains("iOS", StringComparison.OrdinalIgnoreCase)) { return null; }

        var pairingState = item.ConnectionProperties?.PairingState;
        if (!string.IsNullOrWhiteSpace(pairingState) && !string.Equals(pairingState, "paired", StringComparison.OrdinalIgnoreCase)) { return null; }

        var transport = string.Equals(item.ConnectionProperties?.TransportType, "localNetwork", StringComparison.OrdinalIgnoreCase)
            ? IosDebugTransport.Wireless
            : IosDebugTransport.Usb;
        return new IosDeviceCandidate(udid, item.DeviceProperties?.Name ?? udid, transport);
    }

    private static string? TryGetHostLanIpv4(ILogger? logger)
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(static nic => nic.OperationalStatus == OperationalStatus.Up
                    && nic.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .SelectMany(static nic => nic.GetIPProperties().UnicastAddresses)
                .Where(static addr => addr.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(addr.Address))
                .Select(static addr => addr.Address.ToString())
                .FirstOrDefault();
        }
        catch (Exception ex) when (ex is NetworkInformationException or SocketException)
        {
            if (logger is not null) { DebugLanIpv4Failed(logger, ex); }
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Selected iOS target '{Name}' ({Id}, transport: {Transport}).")]
    private static partial void InfoIosTargetSelected(ILogger logger, string name, string id, IosDebugTransport transport);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipped xcrun devicectl iOS device discovery.")]
    private static partial void DebugDevicectlSkipped(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Failed to delete temporary devicectl output '{Path}'.")]
    private static partial void DebugTempDeleteFailed(ILogger logger, Exception exception, string path);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Failed to parse xcrun devicectl JSON output.")]
    private static partial void DebugDevicectlParseFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Failed to parse xcrun simctl JSON output.")]
    private static partial void DebugSimctlParseFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Could not determine host LAN IPv4 address for iOS client.")]
    private static partial void DebugLanIpv4Failed(ILogger logger, Exception exception);
}
