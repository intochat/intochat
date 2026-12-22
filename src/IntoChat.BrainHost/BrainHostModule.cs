using IntoChat.Apps;
using IntoChat.Host.Observability;
using IntoChat.Host.Runtime;
using IntoChat.Modules;
using IntoChat.Modules.AI;
using IntoChat.Modules.AI.Media;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Configuration;
using IntoChat.Modules.Devices;
using IntoChat.Modules.Flutter;
using IntoChat.Modules.Options;
using IntoChat.Studios;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.BrainHost;

[Module(ManifestName)]
public sealed partial class BrainHostModule : IModule
{
    public const string ManifestName = "brain-host";

    private static ModuleDescriptor ConfigureDescriptor(ModuleDescriptor descriptor)
        => descriptor with
        {
            ContractsAssembly = AIModule.Contracts,
            Integrations = AIModule.Integrations,
            Connectors = AIModule.Connectors,
            SubModuleIds =
            [
                AIModule.ModuleName,
                DevicesHosting.ManifestName,
                MediaModule.ManifestName,
                WorkspaceModule.ManifestName,
                ShellModule.ManifestName,
                StudiosModule.ManifestName,
                "apps", "flutter", "ui", "os-apps", "creative-studio", "markdraw", "software-engineering",
            ],
            Settings =
            [
                Setting.Of<AIOptions>(ModuleConfiguration.ModuleOptionsSection(new ModuleId(AIModule.ModuleName))),
                Setting.Of<DevicesOptions>(ModuleConfiguration.ModuleOptionsSection(DevicesHosting.ManifestName)),
                Setting.Of<AppsOptions>(ModuleConfiguration.ModuleOptionsSection(new ModuleId("apps"))),
                Setting.Of<FlutterModuleOptions>(ModuleConfiguration.ModuleOptionsSection(new ModuleId("flutter"))),
            ],
        };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton(sp =>
        {
            var home = sp.GetService<IntoChat.Host.Strategies.SovereignHome>()
                ?? IntoChat.Host.Strategies.SovereignHome.Resolve(configuration);
            return new LocalFlightRecorder(Path.Combine(home.RootPath, "logs"));
        });
        services.TryAddSingleton<SignalCircuitBreaker>();

        AIModule.ConfigureServices(services, configuration);
        MediaModule.ConfigureServices(services, configuration);
        WorkspaceModule.ConfigureServices(services, configuration);
        ShellModule.ConfigureServices(services, configuration);
        StudiosModule.ConfigureServices(services, configuration);
    }
}
