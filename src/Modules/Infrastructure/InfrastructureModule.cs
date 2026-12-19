using System.Reflection;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Modules;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Infrastructure.Storage;
using IntoChat.OS.Modules.Microsoft.Windows;
using IntoChat.OS.Modules.Postgres.Tables;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Infrastructure;

[Module(ManifestName)]
public sealed class InfrastructureModule : DigitalBrain.Modules.Module
{
    internal const string ManifestName = "infrastructure";

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [],
        Secrets: []);

    public static Assembly? Contracts => typeof(IHardwareProbe).Assembly;

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IHardwareProbe, HardwareProbe>();
        services.TryAddSingleton(sp =>
        {
            var home = sp.GetService<SovereignHome>() ?? SovereignHome.Resolve(configuration);
            return new AtomicSqliteNeuronStore(Path.Combine(home.RootPath, "neurons.atomic.db"));
        });
        services.TryAddSingleton<IGraphBCsrStore>(sp =>
            sp.GetService<SovereignGraphBCsrStore>()
            ?? new SovereignGraphBCsrStore(
                sp.GetService<SovereignHome>() ?? SovereignHome.Resolve(configuration),
                sp.GetService<IMasterKeyCustody>()));
        services.TryAddSingleton<ICompactableVectorStore>(sp =>
            sp.GetService<SlabBrainVectorStore>()
            ?? new SlabBrainVectorStore(
                sp.GetService<SovereignHome>() ?? SovereignHome.Resolve(configuration),
                sp.GetService<IMasterKeyCustody>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAppStorageHook, TableStorageHook>());
        services.TryAddSingleton<IConsentedFolderRootProvider, WindowsConsentedFolderRootProvider>();
    }
}
