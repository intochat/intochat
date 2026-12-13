using DigitalBrain.Hosting;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Modules;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Azure;
using DigitalBrain.State;
using IntoChat.OS.Host.Cluster;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.Infrastructure.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Orleans;
using Orleans.Hosting;
using Orleans.Journaling;
using Orleans.Storage;

namespace IntoChat.OS.Kernel.Composition.Kernel;

/// <summary>
/// Wires the 4-port <see cref="IBrainStorageSuite"/> (<c>EmbeddedSovereign</c>, <c>AmnesicRam</c>, or <c>CloudProfile</c>)
/// into Orleans grain storage, durable <see cref="IJournalStorageProvider"/> WAL, reminders, and <see cref="IDigitalBrainBuilder"/>
/// without any Azurite emulator hijack or <c>VolatileJournalStorage</c> data loss.
/// </summary>
internal static class SovereignStorageHosting
{
    public static bool IsCloud(IServiceCollection services)
        => services.Any(descriptor => !descriptor.IsKeyedService && descriptor.ImplementationInstance is CloudProfile);

    public static void PreConfigureSiloJournaling(ISiloBuilder silo)
    {
        ArgumentNullException.ThrowIfNull(silo);
        if (IsCloud(silo.Services)
            || silo.Services.Any(static d => d.ServiceType == typeof(SovereignJournalingPreConfigured)))
        {
            return;
        }

        var home = ResolveOrRegisterHome(silo.Services, silo.Configuration);
        var suite = SovereignStorageSuites.ForHome(home);
        silo.Services.AddDigitalBrain().UseStorageSuite(suite);
        silo.Services.TryAddSingleton<IBrainGraphStore, RelateDbBrainGraphStore>();

        silo.Services.AddSingleton(new SovereignJournalingPreConfigured());
        silo.AddJournalStorage<SqliteJournalStorageProvider>(
            "Default",
            static sp => new SqliteJournalStorageProvider(
                sp.GetRequiredService<SqliteBrainStateStore>(),
                sp.GetService<IOptions<JournaledStateManagerOptions>>()));
    }

    public static void ConfigureSovereignOrleansStores(IServiceCollection services, IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (IsCloud(services))
        {
            BindCloudBlobClients(services);
            return;
        }

        var home = ResolveOrRegisterHome(services, configuration);
        if (services.All(static d => d.ServiceType != typeof(SqliteBrainStateStore)))
        {
            var suite = SovereignStorageSuites.ForHome(home);
            services.AddDigitalBrain().UseStorageSuite(suite);
            services.TryAddSingleton<IBrainGraphStore, RelateDbBrainGraphStore>();
        }

        var context = services.LastOrDefault(d => d.ServiceType == typeof(TopologyContext) && !d.IsKeyedService)?.ImplementationInstance as TopologyContext;
        var stores = new HashSet<string>(StringComparer.Ordinal) { IntoChatOSNames.PlatformGrainStorage };
        if (context is not null)
        {
            foreach (var need in context.Modules.SelectMany(static m => m.Needs)
                .Where(static n => n.Kind == NeedKind.State && !string.IsNullOrWhiteSpace(n.Name) && n.Name != IntoChatOSNames.ClusterGrainStorage))
            {
                stores.Add(need.Name!);
            }
        }

        foreach (var descriptor in services.Where(d => d.ServiceType == typeof(IGrainStorage) && d.ServiceKey is string key && stores.Contains(key)).ToArray())
        {
            services.Remove(descriptor);
        }

        foreach (var name in stores)
        {
            var captured = name;
            services.AddKeyedSingleton<IGrainStorage>(captured, (sp, _) => new SqliteGrainStorage(
                captured,
                sp.GetRequiredService<SqliteBrainStateStore>(),
                sp.GetRequiredService<IGrainStorageSerializer>()));
        }

        services.RemoveAll<IReminderTable>();
        services.AddSingleton<IReminderTable>(static sp => new SqliteReminderTable(sp.GetRequiredService<SqliteBrainStateStore>()));
    }

    private static SovereignHome ResolveOrRegisterHome(IServiceCollection services, IConfiguration? configuration)
    {
        if (services.LastOrDefault(static d => d.ServiceType == typeof(SovereignHome) && !d.IsKeyedService)?.ImplementationInstance is SovereignHome existing)
        {
            return existing;
        }

        var home = SovereignHome.Resolve(configuration ?? new ConfigurationBuilder().Build());
        services.AddSingleton(home);
        return home;
    }

    private static void BindCloudBlobClients(IServiceCollection services)
    {
        services.AddOptions<Orleans.Configuration.AzureBlobStorageOptions>(IntoChatOSNames.PlatformGrainStorage)
            .Configure<IOptions<OrleansOptions>>(static (options, module) => options.ContainerName = module.Value.GrainStateContainer);
        services.AddKeyedSingleton(IntoChatOSNames.GrainState, static (sp, _) =>
            sp.GetRequiredService<CloudStorageAccount>().Blobs());
        services.AddKeyedSingleton<Azure.Storage.Blobs.BlobContainerClient>(IntoChatOSNames.GrainState, static (sp, _) =>
            sp.GetRequiredKeyedService<Azure.Storage.Blobs.BlobServiceClient>(IntoChatOSNames.GrainState).GetBlobContainerClient(
                sp.GetRequiredService<IOptions<OrleansOptions>>().Value.GrainStateContainer));
    }

    private sealed class SovereignJournalingPreConfigured;
}
