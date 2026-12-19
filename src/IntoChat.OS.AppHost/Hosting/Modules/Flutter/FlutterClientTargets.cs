using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Boot.Contracts;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Release;
using IntoChat.OS.Release.Devices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Flutter.Aspire.Hosting;

internal static partial class FlutterClientTargets
{
    public static string WindowsResourceName => ShellNames.WindowsResourceName;
    public static string LinuxResourceName => ShellNames.LinuxResourceName;
    public static string MacOsResourceName => ShellNames.MacOsResourceName;
    public static string AndroidResourceName => ShellNames.AndroidResourceName;
    public static string IosResourceName => ShellNames.IosResourceName;
    public static string WebResourceName => ShellNames.WebResourceName;

    private const int DefaultKernelPort = 5080;

    internal static IResourceBuilder<ExecutableResource>? AddExplicitClientTargets(IDistributedApplicationBuilder appHost, string uiDir, IResource parentResource, string? primaryResourceName = null, FlutterHostOptions? options = null, string? presenceDefines = null, Func<EndpointReference?>? getKernelEndpoint = null)
    {
        ArgumentNullException.ThrowIfNull(appHost);
        ArgumentException.ThrowIfNullOrWhiteSpace(uiDir);
        ArgumentNullException.ThrowIfNull(parentResource);
        if (!appHost.ExecutionContext.IsRunMode) { return null; }

        RegisterDeviceProvisioners(appHost);
        var effectiveOptions = options ?? new FlutterHostOptions();
        var flutterCommand = FlutterHostLaunch.ResolveFlutterCommand(effectiveOptions, appHost.Configuration);
        AddDesktopTargets(appHost, uiDir, parentResource, primaryResourceName, flutterCommand, effectiveOptions, presenceDefines, getKernelEndpoint);
        var web = HasTarget(appHost, primaryResourceName, WebResourceName) ? null : AddWebClientTarget(appHost, uiDir, parentResource, flutterCommand, effectiveOptions, getKernelEndpoint);
        if (!HasTarget(appHost, primaryResourceName, AndroidResourceName)) { AddAndroidClientTarget(appHost, uiDir, parentResource, flutterCommand, effectiveOptions, presenceDefines, getKernelEndpoint); }
        if (!HasTarget(appHost, primaryResourceName, IosResourceName)) { AddIosClientTarget(appHost, uiDir, parentResource, flutterCommand, effectiveOptions, presenceDefines, getKernelEndpoint); }
        return web;
    }

    private static bool HasTarget(IDistributedApplicationBuilder appHost, string? primaryResourceName, string name)
        => string.Equals(primaryResourceName, name, StringComparison.OrdinalIgnoreCase) || appHost.Resources.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));

    private static void AddDesktopTargets(IDistributedApplicationBuilder appHost, string uiDir, IResource parentResource, string? primaryResourceName, string flutterCommand, FlutterHostOptions effectiveOptions, string? presenceDefines, Func<EndpointReference?>? getKernelEndpoint)
    {
        if (!HasTarget(appHost, primaryResourceName, WindowsResourceName)) { AddSimpleFlutterTarget(appHost, WindowsResourceName, "windows", uiDir, parentResource, flutterCommand, effectiveOptions, presenceDefines, getKernelEndpoint); }
        if (!HasTarget(appHost, primaryResourceName, LinuxResourceName)) { AddLinuxClientTarget(appHost, uiDir, parentResource, flutterCommand, effectiveOptions, presenceDefines, getKernelEndpoint); }
        if (!HasTarget(appHost, primaryResourceName, MacOsResourceName)) { AddSimpleFlutterTarget(appHost, MacOsResourceName, "macos", uiDir, parentResource, flutterCommand, effectiveOptions, presenceDefines, getKernelEndpoint); }
    }

    private static void RegisterDeviceProvisioners(IDistributedApplicationBuilder appHost)
    {
        appHost.Services.TryAddSingleton<AndroidDeviceProvisioner>();
        appHost.Services.TryAddSingleton<IosDeviceProvisioner>();
        appHost.Services.TryAddSingleton<IDeviceProvisioner>(sp => new DeviceProvisioner(
            sp.GetRequiredService<AndroidDeviceProvisioner>(),
            sp.GetRequiredService<IosDeviceProvisioner>()));
    }

    private static void AddLinuxClientTarget(
        IDistributedApplicationBuilder appHost,
        string uiDir,
        IResource parentResource,
        string flutterCommand,
        FlutterHostOptions options,
        string? presenceDefines,
        Func<EndpointReference?>? getKernelEndpoint)
    {
        if (!OperatingSystem.IsWindows())
        {
            AddSimpleFlutterTarget(appHost, LinuxResourceName, "linux", uiDir, parentResource, flutterCommand, options, presenceDefines, getKernelEndpoint);
            return;
        }

        var linuxBin = Environment.GetEnvironmentVariable("INTOCHAT_LINUX_BIN");
        string[] args = !string.IsNullOrWhiteSpace(linuxBin)
            ? ["-d", "Ubuntu-24.04", "--", "env", "INTOCHATOS_DESKTOP_PORT=5080", linuxBin.Trim()]
            : ["-d", "Ubuntu-24.04", "--", "env", "INTOCHATOS_DESKTOP_PORT=5080", "sh", "-lc", "exec \"${INTOCHAT_LINUX_BIN:-$HOME/.intochat/bin/intochat}\""];
        appHost.AddExecutable(LinuxResourceName, "wsl", uiDir, args)
            .WithExplicitStart()
            .ExcludeFromManifest()
            .WithParentRelationship(parentResource);
    }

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
        var (shell, chat) = ResolveShellAndChat(options);
        var target = CreateBaseTarget(appHost, WebResourceName, flutterCommand, webDirectory, parentResource)
            .WithHttpEndpoint(name: ShellNames.HttpEndpointName, isProxied: false)
            .WithEndpoint(ShellNames.HttpEndpointName, static endpoint => endpoint.TargetHost = ShellNames.FlutterWebHostname, createIfNotExists: false);
        var endpoint = target.GetEndpoint(ShellNames.HttpEndpointName);
        target.WithArgs(context =>
            {
                context.Args.Add("run");
                context.Args.Add("-d");
                context.Args.Add(ShellNames.DefaultWebDeviceTarget);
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
        var target = CreateBaseTarget(appHost, resourceName, flutterCommand, uiDir, parentResource)
            .WithArgs(context => AddFlutterRunArgs(context.Args, deviceTarget, options.ReleaseBuild, presenceDefines));
        BindKernelEndpoint(target, getKernelEndpoint);
    }

    private static IResourceBuilder<ExecutableResource> CreateBaseTarget(
        IDistributedApplicationBuilder appHost,
        string resourceName,
        string command,
        string workingDirectory,
        IResource parentResource)
        => appHost.AddExecutable(resourceName, command, workingDirectory)
            .WithEnvironment(static context => ChildEnvironmentPolicy.ScrubObjects(context.EnvironmentVariables))
            .WithExplicitStart()
            .ExcludeFromManifest()
            .WithParentRelationship(parentResource);

    private static void AddFlutterRunArgs(IList<object> args, string deviceTarget, bool releaseBuild, string? presenceDefines)
    {
        args.Add("run");
        args.Add("-d");
        args.Add(deviceTarget);
        if (releaseBuild)
        {
            args.Add("--release");
        }

        if (!string.IsNullOrWhiteSpace(presenceDefines))
        {
            args.Add(presenceDefines);
        }
    }

    private static (string Shell, string Chat) ResolveShellAndChat(FlutterHostOptions options)
        => (string.IsNullOrWhiteSpace(options.ShellName) ? ShellNames.DefaultShellName : options.ShellName,
            string.IsNullOrWhiteSpace(options.ChatName) ? ShellNames.DefaultChatName : options.ChatName);

    private static void BindKernelEndpoint(IResourceBuilder<ExecutableResource> target, Func<EndpointReference?>? getKernelEndpoint)
    {
        if (getKernelEndpoint is null)
        {
            return;
        }

        target.WithEnvironment(context =>
        {
            if (getKernelEndpoint() is { } kernel)
            {
                context.EnvironmentVariables[ShellNames.UIBaseEnvironmentVariable] = kernel;
            }
        });
    }

    private static int ResolveKernelPort(Func<EndpointReference?>? getKernelEndpoint)
        => getKernelEndpoint?.Invoke() is { IsAllocated: true, Port: > 0 } endpoint ? endpoint.Port : DefaultKernelPort;
}
