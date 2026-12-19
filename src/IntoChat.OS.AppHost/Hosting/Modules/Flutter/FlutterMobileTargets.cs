using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Release;
using IntoChat.OS.Release.Devices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Flutter.Aspire.Hosting;

internal static partial class FlutterClientTargets
{
    private static void AddAndroidClientTarget(
        IDistributedApplicationBuilder appHost,
        string uiDir,
        IResource parentResource,
        string flutterCommand,
        FlutterHostOptions options,
        string? presenceDefines,
        Func<EndpointReference?>? getKernelEndpoint)
    {
        string? resolvedDevice = null;
        var android = CreateBaseTarget(appHost, AndroidResourceName, flutterCommand, uiDir, parentResource)
            .OnBeforeResourceStarted(async (_, evt, ct) =>
            {
                var provisioner = evt.Services.GetRequiredService<IDeviceProvisioner>();
                resolvedDevice = await provisioner.PrepareAndroidAsync(options.AndroidTransport, options.AndroidDevice, ResolveKernelPort(getKernelEndpoint), ct).ConfigureAwait(false);
            })
            .WithArgs(context =>
            {
                AddFlutterRunArgs(context.Args, string.IsNullOrWhiteSpace(resolvedDevice) ? "android" : resolvedDevice, options.ReleaseBuild, presenceDefines);
                AddMobileDefines(context.Args, $"http://127.0.0.1:{ResolveKernelPort(getKernelEndpoint)}", options);
            })
            .WithGovernedCommand(
                "adb-wireless-connect",
                "Connect Wireless ADB",
                CommandAudience.GuardedConfirmation,
                context => ConnectAndroidWirelessAsync(context, options, ResolveKernelPort(getKernelEndpoint), id => resolvedDevice = id),
                new CommandOptions { IconName = "Wifi1", Description = "Discover paired Android devices via ADB mDNS, connect wirelessly, and configure adb reverse." });
        BindKernelEndpoint(android, getKernelEndpoint);
    }

    private static async Task<ExecuteCommandResult> ConnectAndroidWirelessAsync(
        ExecuteCommandContext context,
        FlutterHostOptions options,
        int kernelPort,
        Action<string> onConnected)
    {
        var provisioner = context.Services.GetRequiredService<IDeviceProvisioner>();
        var (connected, message) = await provisioner.ConnectAndroidWirelessAsync(options.AndroidDevice, kernelPort, context.CancellationToken).ConfigureAwait(false);
        if (connected is null)
        {
            return CommandResults.Failure(message);
        }

        onConnected(connected);
        return CommandResults.Success();
    }

    private static void AddIosClientTarget(IDistributedApplicationBuilder appHost, string uiDir, IResource parentResource, string flutterCommand, FlutterHostOptions options, string? presenceDefines, Func<EndpointReference?>? getKernelEndpoint)
    {
        IosDeviceCandidate? resolvedIosDevice = null;
        var ios = CreateBaseTarget(appHost, IosResourceName, flutterCommand, uiDir, parentResource)
            .OnBeforeResourceStarted(async (_, evt, ct) =>
            {
                var provisioner = evt.Services.GetRequiredService<IDeviceProvisioner>();
                resolvedIosDevice = await provisioner.ResolveIosDeviceAsync(options.IosTransport, options.IosDevice, ct).ConfigureAwait(false);
            })
            .WithArgs(context =>
            {
                var deviceId = resolvedIosDevice?.Id ?? (!string.IsNullOrWhiteSpace(options.IosDevice) ? options.IosDevice.Trim() : "ios");
                AddFlutterRunArgs(context.Args, deviceId, options.ReleaseBuild, presenceDefines);
                var uiBase = ResolveIosUiBase(options.IosUiBase, ResolveKernelPort(getKernelEndpoint), resolvedIosDevice?.Transport == IosDebugTransport.Simulator);
                AddMobileDefines(context.Args, uiBase, options);
            })
            .WithGovernedCommand(
                "ios-wireless-discover",
                "Discover Wireless iOS",
                CommandAudience.GuardedConfirmation,
                context => DiscoverIosWirelessAsync(context, options, selected => resolvedIosDevice = selected),
                new CommandOptions { IconName = "Wifi1", Description = "Discover paired iOS devices available over Wi-Fi via Xcode CoreDevice (xcrun devicectl)." });
        BindKernelEndpoint(ios, getKernelEndpoint);
    }

    private static async Task<ExecuteCommandResult> DiscoverIosWirelessAsync(
        ExecuteCommandContext context,
        FlutterHostOptions options,
        Action<IosDeviceCandidate> onSelected)
    {
        var provisioner = context.Services.GetRequiredService<IDeviceProvisioner>();
        var selected = await provisioner.ResolveIosDeviceAsync(IosDebugTransport.Wireless, options.IosDevice, context.CancellationToken).ConfigureAwait(false);
        if (selected is null)
        {
            return CommandResults.Failure("No paired wireless iOS devices found via xcrun devicectl. Pair once over USB in Xcode (Devices and Simulators -> Connect via network).");
        }

        onSelected(selected);
        context.Services.GetRequiredService<ILoggerFactory>().CreateLogger<IosDeviceProvisioner>()
            .LogInformation("Discovered wireless iOS device '{Name}' ({Id}).", selected.Name, selected.Id);
        return CommandResults.Success();
    }

    private static void AddMobileDefines(IList<object> args, string uiBase, FlutterHostOptions options)
    {
        var (shell, chat) = ResolveShellAndChat(options);
        args.Add($"--dart-define={ShellNames.UIBaseEnvironmentVariable}={uiBase}");
        args.Add($"--dart-define={ShellNames.ShellEnvironmentVariable}={shell}");
        args.Add($"--dart-define={ShellNames.ChatEnvironmentVariable}={chat}");
    }

    internal static string? ResolveAdbPath() => AndroidDeviceProvisioner.ResolveAdbPath();
    internal static IReadOnlyList<string> ParseMdnsConnectEndpoints(string output) => AndroidDeviceProvisioner.ParseMdnsConnectEndpoints(output);
    internal static IReadOnlyList<string> ParseOnlineDeviceSerials(string output) => AndroidDeviceProvisioner.ParseOnlineDeviceSerials(output);
    internal static bool IsWirelessSerial(string serial) => AndroidDeviceProvisioner.IsWirelessSerial(serial);
    internal static IReadOnlyList<IosDeviceCandidate> ParseDevicectlDevices(string json) => IosDeviceProvisioner.ParseDevicectlDevices(json);
    internal static IReadOnlyList<IosDeviceCandidate> ParseSimctlBootedDevices(string json) => IosDeviceProvisioner.ParseSimctlBootedDevices(json);
    internal static IosDeviceCandidate? SelectIosDevice(IReadOnlyList<IosDeviceCandidate> candidates, IosDebugTransport transport) => IosDeviceProvisioner.SelectIosDevice(candidates, transport);
    internal static string ResolveIosUiBase(string? configuredUiBase, int kernelPort, bool isSimulator) => IosDeviceProvisioner.ResolveIosUiBase(configuredUiBase, kernelPort, isSimulator);
}
