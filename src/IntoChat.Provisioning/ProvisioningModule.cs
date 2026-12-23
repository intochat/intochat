using IntoChat.Browser;
using IntoChat.CiRunners;
using IntoChat.ComputeFabric;
using IntoChat.Host.Devices;
using IntoChat.Host.Provisioning;
using IntoChat.Modules;
using IntoChat.Modules.Configuration;
using IntoChat.Modules.Devices;
using IntoChat.Modules.Infrastructure.HostEdge;
using IntoChat.Modules.Plugins;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Provisioning;

[Module(ManifestName)]
public sealed class ProvisioningModule : IModule
{
    public const string ManifestName = "provisioning";

    public static ModuleDescriptor Descriptor { get; } = PluginsModule.AppendTo(
        new ModuleDescriptor(new IntoChat.Modules.Options.ModuleId(ManifestName), typeof(ProvisioningModule), ConfigureServices)
        {
            SubModuleIds =
            [
                PluginsModule.ManifestName,
                ComputeFabricModule.ManifestName,
                CiRunnersModule.ManifestName,
                BrowserModule.ManifestName,
                "host-edge",
            ],
            Settings =
            [
                Setting.Of<ComputeFabricOptions>(ModuleConfiguration.ModuleOptionsSection(ComputeFabricModule.ManifestName)),
                Setting.Of<CiRunnerOptions>(ModuleConfiguration.ModuleOptionsSection(CiRunnersModule.ManifestName)),
            ],
        });

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton<IHardwareProbe, HardwareProbe>();
        services.TryAddSingleton<IConsentedFolderRootProvider, HostAccessRootProvider>();
        services.TryAddSingleton<IntoChat.Host.Execution.IProcessRunner, IntoChat.Host.Execution.SystemProcessRunner>();
        services.TryAddSingleton<IntoChat.Host.Execution.IConfinedProcessRunner>(static sp =>
            IntoChat.Host.Execution.ConfinedProcessRunners.ForCurrentPlatform(sp.GetService<Microsoft.Extensions.Logging.ILoggerFactory>()));
        services.TryAddSingleton<ISandboxProvider, TieredSandboxProvider>();
        services.TryAddSingleton<ISandboxRuntime, TieredSandboxRuntime>();
        services.TryAddSingleton<SoftwareProvisioner>();

        HostEdgeHosting.ConfigureServices(services, configuration);
        ComputeFabricModule.ConfigureServices(services, configuration);
        CiRunnersModule.ConfigureServices(services, configuration);
        PluginsModule.ConfigureServices(services, configuration);
        BrowserModule.ConfigureServices(services, configuration);
    }
}
