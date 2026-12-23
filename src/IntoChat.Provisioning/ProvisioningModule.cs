using IntoChat.Browser;
using IntoChat.CiRunners;
using IntoChat.ComputeFabric;
using IntoChat.Host.Configuration;
using IntoChat.Host.Devices;
using IntoChat.Host.Http.Surface;
using IntoChat.Host.Provisioning;
using IntoChat.Modules;
using IntoChat.Modules.Configuration;
using IntoChat.Modules.Devices;
using IntoChat.Modules.Infrastructure.HostEdge;
using IntoChat.Modules.Microsoft.Windows;
using IntoChat.Modules.Plugins;
using IntoChat.SystemLifecycle;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Provisioning;

[Module(ManifestName)]
public sealed partial class ProvisioningModule : IModule
{
    public const string ManifestName = "provisioning";

    private static ModuleDescriptor ConfigureDescriptor(ModuleDescriptor descriptor)
        => PluginsModule.AppendTo(descriptor with
        {
            SubModuleIds =
            [
                PluginsModule.ManifestName,
                ComputeFabricModule.ManifestName,
                CiRunnersModule.ManifestName,
                SystemLifecycleModule.ManifestName,
                BrowserModule.ManifestName,
                "host-edge",
                "windows",
            ],
            Settings =
            [
                Setting.Of<ComputeFabricOptions>(ModuleConfiguration.ModuleOptionsSection(ComputeFabricModule.ManifestName)),
                Setting.Of<CiRunnerOptions>(ModuleConfiguration.ModuleOptionsSection(CiRunnersModule.ManifestName)),
                Setting.Of<SystemLifecycleOptions>(ModuleConfiguration.ModuleOptionsSection(SystemLifecycleModule.ManifestName)),
                Setting.Of<WindowsOptions>(ModuleConfiguration.ModuleOptionsSection(WindowsHosting.ManifestName)),
            ],
            Connectors = [WindowsHosting.Connector],
        });

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton<IHardwareProbe, HardwareProbe>();
        services.TryAddSingleton<IConsentedFolderRootProvider, WindowsConsentedFolderRootProvider>();
        services.TryAddSingleton<IntoChat.Host.Execution.IProcessRunner, IntoChat.Host.Execution.SystemProcessRunner>();
        services.TryAddSingleton<IntoChat.Host.Execution.IConfinedProcessRunner>(static sp =>
            IntoChat.Host.Execution.ConfinedProcessRunners.ForCurrentPlatform(sp.GetService<Microsoft.Extensions.Logging.ILoggerFactory>()));
        services.TryAddSingleton<ISandboxProvider, TieredSandboxProvider>();
        services.TryAddSingleton<ISandboxRuntime, TieredSandboxRuntime>();
        services.TryAddSingleton<SoftwareProvisioner>();

        HostEdgeHosting.ConfigureServices(services, configuration);
        ComputeFabricModule.ConfigureServices(services, configuration);
        CiRunnersModule.ConfigureServices(services, configuration);
        SystemLifecycleModule.ConfigureServices(services, configuration);
        PluginsModule.ConfigureServices(services, configuration);
        BrowserModule.ConfigureServices(services, configuration);
        ConfigureWindowsIfEnabled(services, configuration);
    }

    private static void ConfigureWindowsIfEnabled(IServiceCollection services, IConfiguration configuration)
    {
        var enabled = (OperatingSystem.IsWindows()
            || string.Equals(configuration[LocalRunDefaults.EnabledKey(WindowsHosting.ManifestName)], "true", StringComparison.OrdinalIgnoreCase))
            && LocalRunDefaults.IsEnabled(configuration, WindowsHosting.ManifestName);
        if (!enabled)
        {
            return;
        }

        WindowsHosting.ConfigureServices(services, configuration);
        _ = services.AddModuleEndpoints(WindowsEndpoints.Map);
    }
}
