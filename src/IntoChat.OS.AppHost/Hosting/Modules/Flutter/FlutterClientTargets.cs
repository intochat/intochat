using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Release;
using IntoChat.OS.Release.Devices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using IntoChat.OS.Boot.Contracts;

namespace IntoChat.OS.Modules.Flutter.Aspire.Hosting;

/// <summary>
/// Registers explicit-start Flutter client targets under <c>flutter</c>
/// (<c>flutter-windows</c>, <c>flutter-linux</c>, <c>flutter-macos</c>, <c>flutter-android</c>, <c>flutter-ios</c>, <c>flutter-web</c>)
/// for local development so every platform appears in the Aspire Dashboard with native Start, Stop, and Console Logs.
/// </summary>
internal static class FlutterClientTargets
{
    public static string WindowsResourceName => ShellNames.WindowsResourceName;
    public static string LinuxResourceName => ShellNames.LinuxResourceName;
    public static string MacOsResourceName => ShellNames.MacOsResourceName;
    public static string AndroidResourceName => ShellNames.AndroidResourceName;
    public static string IosResourceName => ShellNames.IosResourceName;
    public static string WebResourceName => ShellNames.WebResourceName;

    private const int DefaultKernelPort = 5080;

    // Returns the explicit-start web target when this call registered one, so the kernel can admit its origin.
    internal static IResourceBuilder<ExecutableResource>? AddExplicitClientTargets(
        IDistributedApplicationBuilder appHost,
        string uiDir,
        IResource parentResource,
        string? primaryResourceName = null,
        FlutterHostOptions? options = null,
        // The --dart-define-from-file argument naming the presence defines file; never the token itself.
        string? presenceDefines = null,
        Func<EndpointReference?>? getKernelEndpoint = null)
    {
        ArgumentNullException.ThrowIfNull(appHost);
        ArgumentException.ThrowIfNullOrWhiteSpace(uiDir);
        ArgumentNullException.ThrowIfNull(parentResource);

        if (!appHost.ExecutionContext.IsRunMode)
        {
            return null;
        }

        appHost.Services.TryAddSingleton<AndroidDeviceProvisioner>();
        appHost.Services.TryAddSingleton<IosDeviceProvisioner>();
        appHost.Services.TryAddSingleton<IDeviceProvisioner>(sp => new DeviceProvisioner(
            sp.GetRequiredService<AndroidDeviceProvisioner>(),
            sp.GetRequiredService<IosDeviceProvisioner>()));

        var effectiveOptions = options ?? new FlutterHostOptions();
        var flutterCommand = FlutterHostLaunch.ResolveFlutterCommand(effectiveOptions, appHost.Configuration);

        bool HasTarget(string name)
            => string.Equals(primaryResourceName, name, StringComparison.OrdinalIgnoreCase)
                || appHost.Resources.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));

        if (!HasTarget(WindowsResourceName))
        {
            AddSimpleFlutterTarget(appHost, WindowsResourceName, "windows", uiDir, parentResource, flutterCommand, effectiveOptions, presenceDefines, getKernelEndpoint);
        }

        if (!HasTarget(LinuxResourceName))
        {
            if (OperatingSystem.IsWindows())
            {
                appHost
                    .AddExecutable(
                        LinuxResourceName,
                        "wsl",
                        uiDir,
                        "-d",
                        "Ubuntu-24.04",
                        "--",
                        "env",
                        "INTOCHATOS_DESKTOP_PORT=5080",
                        "/home/vlad/.intochat/bin/intochat")
                    .WithExplicitStart()
                    .ExcludeFromManifest()
                    .WithParentRelationship(parentResource);
            }
            else
            {
                AddSimpleFlutterTarget(appHost, LinuxResourceName, "linux", uiDir, parentResource, flutterCommand, effectiveOptions, presenceDefines, getKernelEndpoint);
            }
        }

        if (!HasTarget(MacOsResourceName))
        {
            AddSimpleFlutterTarget(appHost, MacOsResourceName, "macos", uiDir, parentResource, flutterCommand, effectiveOptions, presenceDefines, getKernelEndpoint);
        }

        IResourceBuilder<ExecutableResource>? web = null;
        if (!HasTarget(WebResourceName))
        {
            web = AddWebClientTarget(appHost, uiDir, parentResource, flutterCommand, effectiveOptions, getKernelEndpoint);
        }

        string? resolvedDevice = null;

        if (!HasTarget(AndroidResourceName))
        {
            var android = appHost
                .AddExecutable(AndroidResourceName, flutterCommand, uiDir)
                .WithEnvironment(static context => ChildEnvironmentPolicy.ScrubObjects(context.EnvironmentVariables))
                .WithExplicitStart()
                .ExcludeFromManifest()
                .WithParentRelationship(parentResource)
                .OnBeforeResourceStarted(async (_, evt, ct) =>
                {
                    var provisioner = evt.Services.GetRequiredService<IDeviceProvisioner>();
                    var kernelPort = ResolveKernelPort(getKernelEndpoint);
                    resolvedDevice = await provisioner.PrepareAndroidAsync(
                        effectiveOptions.AndroidTransport,
                        effectiveOptions.AndroidDevice,
                        kernelPort,
                        ct).ConfigureAwait(false);
                })
                .WithArgs(context =>
                {
                    context.Args.Add("run");
                    context.Args.Add("-d");
                    context.Args.Add(string.IsNullOrWhiteSpace(resolvedDevice) ? "android" : resolvedDevice);

                    if (effectiveOptions.ReleaseBuild)
                    {
                        context.Args.Add("--release");
                    }

                    var kernelPort = ResolveKernelPort(getKernelEndpoint);
                    context.Args.Add($"--dart-define={ShellNames.UIBaseEnvironmentVariable}=http://127.0.0.1:{kernelPort}");

                    var shell = string.IsNullOrWhiteSpace(effectiveOptions.ShellName)
                        ? ShellNames.DefaultShellName
                        : effectiveOptions.ShellName;
                    var chat = string.IsNullOrWhiteSpace(effectiveOptions.ChatName)
                        ? ShellNames.DefaultChatName
                        : effectiveOptions.ChatName;
                    context.Args.Add($"--dart-define={ShellNames.ShellEnvironmentVariable}={shell}");
                    context.Args.Add($"--dart-define={ShellNames.ChatEnvironmentVariable}={chat}");

                    if (!string.IsNullOrWhiteSpace(presenceDefines))
                    {
                        context.Args.Add(presenceDefines);
                    }
                })
                .WithGovernedCommand(
                    "adb-wireless-connect",
                    "Connect Wireless ADB",
                    CommandAudience.GuardedConfirmation,
                    async context =>
                    {
                        var provisioner = context.Services.GetRequiredService<IDeviceProvisioner>();
                        var kernelPort = ResolveKernelPort(getKernelEndpoint);
                        var (connected, message) = await provisioner.ConnectAndroidWirelessAsync(
                            effectiveOptions.AndroidDevice,
                            kernelPort,
                            context.CancellationToken).ConfigureAwait(false);
                        if (connected is not null)
                        {
                            resolvedDevice = connected;
                            return CommandResults.Success();
                        }

                        return CommandResults.Failure(message);
                    },
                    new CommandOptions
                    {
                        IconName = "Wifi1",
                        Description = "Discover paired Android devices via ADB mDNS, connect wirelessly, and configure adb reverse.",
                    });

            if (getKernelEndpoint is not null)
            {
                android.WithEnvironment(context =>
                {
                    if (getKernelEndpoint() is { } kernel)
                    {
                        context.EnvironmentVariables[ShellNames.UIBaseEnvironmentVariable] = kernel;
                    }
                });
            }
        }

        if (!HasTarget(IosResourceName))
        {
            AddIosClientTarget(appHost, uiDir, parentResource, flutterCommand, effectiveOptions, presenceDefines, getKernelEndpoint);
        }

        return web;
    }

    // A browser reads no process environment, so the web target gets what RunWebApp gives its host: a fixed
    // Aspire endpoint the server binds, and web/config.json carrying the kernel URL, written before each start.
    // The kernel's CORS origin for this endpoint is added by ShellHostingExtensions. It never gets the presence defines: a
    // web build compiles every define into main.dart.js, which any local process can read from the loopback port. The
    // person signs in through the kernel instead, as on any browser.
    private static IResourceBuilder<ExecutableResource> AddWebClientTarget(
        IDistributedApplicationBuilder appHost,
        string uiDir,
        IResource parentResource,
        string flutterCommand,
        FlutterHostOptions options,
        Func<EndpointReference?>? getKernelEndpoint)
    {
        var webDirectory = FlutterHostLaunch.ResolveWebPackageDirectory(uiDir) ?? uiDir;
        var configPath = Path.Combine(webDirectory, ShellNames.WebPlatformDirectoryName, "config.json");
        var shell = string.IsNullOrWhiteSpace(options.ShellName) ? ShellNames.DefaultShellName : options.ShellName;
        var chat = string.IsNullOrWhiteSpace(options.ChatName) ? ShellNames.DefaultChatName : options.ChatName;

        var target = appHost
            .AddExecutable(WebResourceName, flutterCommand, webDirectory)
            .WithEnvironment(static context => ChildEnvironmentPolicy.ScrubObjects(context.EnvironmentVariables))
            .WithExplicitStart()
            .ExcludeFromManifest()
            .WithParentRelationship(parentResource)
            .WithHttpEndpoint(name: ShellNames.HttpEndpointName, isProxied: false)
            .WithEndpoint(
                ShellNames.HttpEndpointName,
                static endpoint => endpoint.TargetHost = ShellNames.FlutterWebHostname,
                createIfNotExists: false);

        var endpoint = target.GetEndpoint(ShellNames.HttpEndpointName);
        target
            .WithArgs(context =>
            {
                context.Args.Add("run");
                context.Args.Add("-d");
                context.Args.Add(ShellNames.DefaultWebDeviceTarget);
                // The headless web-server device runs --release; see FlutterHostLaunch.ResolveWeb.
                context.Args.Add("--release");
                context.Args.Add($"--web-hostname={ShellNames.FlutterWebHostname}");
                context.Args.Add(ReferenceExpression.Create($"--web-port={endpoint.Property(EndpointProperty.TargetPort)}"));
            })
            .OnBeforeResourceStarted((_, _, ct) => File.WriteAllTextAsync(
                configPath,
                ShellServedConfig.Payload(getKernelEndpoint?.Invoke()?.Url ?? $"http://127.0.0.1:{DefaultKernelPort}", shell, chat),
                ct));

        return target;
    }

    private static void AddSimpleFlutterTarget(
        IDistributedApplicationBuilder appHost,
        string resourceName,
        string deviceTarget,
        string uiDir,
        IResource parentResource,
        string flutterCommand,
        FlutterHostOptions options,
        string? presenceDefines,
        Func<EndpointReference?>? getKernelEndpoint)
    {
        var target = appHost
            .AddExecutable(resourceName, flutterCommand, uiDir)
            .WithEnvironment(static context => ChildEnvironmentPolicy.ScrubObjects(context.EnvironmentVariables))
            .WithExplicitStart()
            .ExcludeFromManifest()
            .WithParentRelationship(parentResource)
            .WithArgs(context =>
            {
                context.Args.Add("run");
                context.Args.Add("-d");
                context.Args.Add(deviceTarget);
                if (options.ReleaseBuild)
                {
                    context.Args.Add("--release");
                }

                if (!string.IsNullOrWhiteSpace(presenceDefines))
                {
                    context.Args.Add(presenceDefines);
                }
            });

        if (getKernelEndpoint is not null)
        {
            target.WithEnvironment(context =>
            {
                if (getKernelEndpoint() is { } kernel)
                {
                    context.EnvironmentVariables[ShellNames.UIBaseEnvironmentVariable] = kernel;
                }
            });
        }
    }

    private static void AddIosClientTarget(
        IDistributedApplicationBuilder appHost,
        string uiDir,
        IResource parentResource,
        string flutterCommand,
        FlutterHostOptions options,
        string? presenceDefines,
        Func<EndpointReference?>? getKernelEndpoint)
    {
        IosDeviceCandidate? resolvedIosDevice = null;

        var ios = appHost
            .AddExecutable(IosResourceName, flutterCommand, uiDir)
            .WithEnvironment(static context => ChildEnvironmentPolicy.ScrubObjects(context.EnvironmentVariables))
            .WithExplicitStart()
            .ExcludeFromManifest()
            .WithParentRelationship(parentResource)
            .OnBeforeResourceStarted(async (_, evt, ct) =>
            {
                var provisioner = evt.Services.GetRequiredService<IDeviceProvisioner>();
                resolvedIosDevice = await provisioner.ResolveIosDeviceAsync(
                    options.IosTransport,
                    options.IosDevice,
                    ct).ConfigureAwait(false);
            })
            .WithArgs(context =>
            {
                context.Args.Add("run");
                context.Args.Add("-d");
                var deviceId = resolvedIosDevice?.Id
                    ?? (!string.IsNullOrWhiteSpace(options.IosDevice) ? options.IosDevice.Trim() : "ios");
                context.Args.Add(deviceId);

                if (options.ReleaseBuild)
                {
                    context.Args.Add("--release");
                }

                var kernelPort = ResolveKernelPort(getKernelEndpoint);
                var isSimulator = resolvedIosDevice?.Transport == IosDebugTransport.Simulator;
                var uiBase = ResolveIosUiBase(options.IosUiBase, kernelPort, isSimulator);
                context.Args.Add($"--dart-define={ShellNames.UIBaseEnvironmentVariable}={uiBase}");

                var shell = string.IsNullOrWhiteSpace(options.ShellName)
                    ? ShellNames.DefaultShellName
                    : options.ShellName;
                var chat = string.IsNullOrWhiteSpace(options.ChatName)
                    ? ShellNames.DefaultChatName
                    : options.ChatName;
                context.Args.Add($"--dart-define={ShellNames.ShellEnvironmentVariable}={shell}");
                context.Args.Add($"--dart-define={ShellNames.ChatEnvironmentVariable}={chat}");

                if (!string.IsNullOrWhiteSpace(presenceDefines))
                {
                    context.Args.Add(presenceDefines);
                }
            })
            .WithGovernedCommand(
                "ios-wireless-discover",
                "Discover Wireless iOS",
                CommandAudience.GuardedConfirmation,
                async context =>
                {
                    var provisioner = context.Services.GetRequiredService<IDeviceProvisioner>();
                    var selected = await provisioner.ResolveIosDeviceAsync(
                        IosDebugTransport.Wireless,
                        options.IosDevice,
                        context.CancellationToken).ConfigureAwait(false);
                    if (selected is not null)
                    {
                        resolvedIosDevice = selected;
                        var logger = context.Services
                            .GetRequiredService<ILoggerFactory>()
                            .CreateLogger<IosDeviceProvisioner>();
                        logger.LogInformation(
                            "Discovered wireless iOS device '{Name}' ({Id}).",
                            selected.Name,
                            selected.Id);
                        return CommandResults.Success();
                    }

                    return CommandResults.Failure(
                        "No paired wireless iOS devices found via xcrun devicectl. Pair once over USB in Xcode (Devices and Simulators -> Connect via network).");
                },
                new CommandOptions
                {
                    IconName = "Wifi1",
                    Description = "Discover paired iOS devices available over Wi-Fi via Xcode CoreDevice (xcrun devicectl).",
                });

        if (getKernelEndpoint is not null)
        {
            ios.WithEnvironment(context =>
            {
                if (getKernelEndpoint() is { } kernel)
                {
                    context.EnvironmentVariables[ShellNames.UIBaseEnvironmentVariable] = kernel;
                }
            });
        }
    }

    private static int ResolveKernelPort(Func<EndpointReference?>? getKernelEndpoint)
    {
        var endpoint = getKernelEndpoint?.Invoke();
        return endpoint is { IsAllocated: true, Port: > 0 }
            ? endpoint.Port
            : DefaultKernelPort;
    }

    internal static string? ResolveAdbPath()
        => AndroidDeviceProvisioner.ResolveAdbPath();

    internal static IReadOnlyList<string> ParseMdnsConnectEndpoints(string output)
        => AndroidDeviceProvisioner.ParseMdnsConnectEndpoints(output);

    internal static IReadOnlyList<string> ParseOnlineDeviceSerials(string output)
        => AndroidDeviceProvisioner.ParseOnlineDeviceSerials(output);

    internal static bool IsWirelessSerial(string serial)
        => AndroidDeviceProvisioner.IsWirelessSerial(serial);

    internal static IReadOnlyList<IosDeviceCandidate> ParseDevicectlDevices(string json)
        => IosDeviceProvisioner.ParseDevicectlDevices(json);

    internal static IReadOnlyList<IosDeviceCandidate> ParseSimctlBootedDevices(string json)
        => IosDeviceProvisioner.ParseSimctlBootedDevices(json);

    internal static IosDeviceCandidate? SelectIosDevice(
        IReadOnlyList<IosDeviceCandidate> candidates,
        IosDebugTransport transport)
        => IosDeviceProvisioner.SelectIosDevice(candidates, transport);

    internal static string ResolveIosUiBase(string? configuredUiBase, int kernelPort, bool isSimulator)
        => IosDeviceProvisioner.ResolveIosUiBase(configuredUiBase, kernelPort, isSimulator);
}
