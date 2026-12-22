using System.Reflection;
using IntoChat.OS.Capabilities.Connections.Connectors;
using IntoChat.OS.Capabilities.Storage;
using IntoChat.OS.Modules;
using IntoChat.OS.Modules.Configuration;
using IntoChat.OS.Modules.Options;
using IntoChat.OS.Host.Http.Surface;
using IntoChat.OS.Modules.LocalDisk;
using IntoChat.Sdk;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Microsoft.Windows;

[Module(ManifestName)]
public sealed class WindowsModule : IntoChat.OS.Modules.Module, IHttpModule
{
    internal const string ManifestName = "windows";

    public static ModuleManifest Manifest { get; } = new(
        Provides: [IntoChat.OS.Capabilities.Capability.Storage.V1],
        Requires: [],
        Needs: [],
        Settings: [Setting.Of<WindowsOptions>(ModuleConfiguration.ModuleOptionsSection(ManifestName))],
        Secrets: []);

    public static ConnectorDefinition Connector { get; } = new("windows", "Windows", ["device"], [])
    {
        Neurons = [typeof(IWindows), typeof(IStorage), typeof(IFileSystem), typeof(IConsole), typeof(IWindowsFolderGateway)],
        Signals = [typeof(FileChanged)],
    };

    public static Assembly? Contracts => typeof(IWindows).Assembly;

    public void Configure(IEndpointRouteBuilder endpoints) => WindowsEndpoints.Map(endpoints);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        _ = configuration;
        IntoChat.OS.Invocation.RuntimeProtocol.Register(InfrastructureJsonContext.Default);
        services.TryAddSingleton<ConfinedDiskCoordinator>();
        services.TryAddSingleton<WindowsFolderWatcher>();
        services.AddHostedService(static sp => sp.GetRequiredService<WindowsFolderWatcher>());
        services.TryAddSingleton<LocalWindowsDeviceBootstrap>();
        services.AddHostedService(static sp => sp.GetRequiredService<LocalWindowsDeviceBootstrap>());
    }
}

public sealed class WindowsOptions : IModuleOptions
{
    public bool AutoEnrollThisPc { get; set; } = true;
    public string DefaultDownloadsPath { get; set; } = string.Empty;

    public string ResolveDefaultDownloadsPath()
    {
        if (!string.IsNullOrWhiteSpace(DefaultDownloadsPath)) { return Path.GetFullPath(DefaultDownloadsPath); }
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return string.IsNullOrWhiteSpace(profile) ? string.Empty : Path.Combine(profile, "Downloads");
    }

    public void Validate() { }
}
