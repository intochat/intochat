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
using Orleans.Configuration;
using Orleans.Hosting;
using Orleans.Journaling;
using Orleans.Storage;

namespace IntoChat.OS.Kernel.Composition.Kernel;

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
        var suite = SovereignLocalStorageSuite.ForHome(home);
        _ = silo.Services.AddDigitalBrain().UseStorageSuite(suite);
        silo.Services.TryAddSingleton<IBrainGraphStore, RelateDbBrainGraphStore>();
        silo.Services.TryAddSingleton<Microsoft.AspNetCore.DataProtection.Repositories.IXmlRepository>(static sp =>
            new BrainStateDataProtectionRepository(sp.GetRequiredService<SqliteBrainStateStore>()));

        _ = silo.Services.AddSingleton(new SovereignJournalingPreConfigured());
        _ = silo.AddJournalStorage<SqliteJournalStorageProvider>(
            "Default",
            static sp => new SqliteJournalStorageProvider(
                sp.GetRequiredService<SqliteBrainStateStore>(),
                sp.GetService<IOptions<JournaledStateManagerOptions>>()));
    }

    public static void ConfigureSovereignOrleansStores(IServiceCollection services, IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (IsCloud(services)) { BindCloudBlobClients(services); return; }

        var home = ResolveOrRegisterHome(services, configuration);
        if (services.All(static d => d.ServiceType != typeof(SqliteBrainStateStore)))
        {
            var suite = SovereignLocalStorageSuite.ForHome(home);
            _ = services.AddDigitalBrain().UseStorageSuite(suite);
            services.TryAddSingleton<IBrainGraphStore, RelateDbBrainGraphStore>();
            services.TryAddSingleton<Microsoft.AspNetCore.DataProtection.Repositories.IXmlRepository>(static sp =>
                new BrainStateDataProtectionRepository(sp.GetRequiredService<SqliteBrainStateStore>()));
        }

        RegisterSqliteGrainStores(services, ResolvePlatformStoreNames(services));
        _ = services.RemoveAll<IReminderTable>();
        _ = services.AddSingleton<IReminderTable>(static sp => new SqliteReminderTable(sp.GetRequiredService<SqliteBrainStateStore>()));
        AddSqliteClusterMembership(services, configuration);
    }

    public static void AddSqliteClusterMembership(IServiceCollection services, IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (IsCloud(services) || IsAspireDevelopmentClustering(services, configuration))
        {
            return;
        }

        _ = services.RemoveAll<IMembershipTable>();
        _ = services.AddSingleton<IMembershipTable>(static sp => new SqliteMembershipTable(
            sp.GetRequiredService<SqliteBrainStateStore>(),
            sp.GetService<IOptions<ClusterOptions>>()));
    }

    private static bool IsAspireDevelopmentClustering(IServiceCollection services, IConfiguration? configuration)
        => string.Equals(configuration?["Orleans:Clustering:ProviderType"], "Development", StringComparison.OrdinalIgnoreCase)
            || services.Any(static d => d.ServiceType == typeof(IMembershipTable)
                && d.ImplementationType?.Name.Contains("Development", StringComparison.OrdinalIgnoreCase) == true);

    private static HashSet<string> ResolvePlatformStoreNames(IServiceCollection services)
    {
        var stores = new HashSet<string>(StringComparer.Ordinal) { IntoChatOSNames.PlatformGrainStorage };
        if (services.LastOrDefault(d => d.ServiceType == typeof(TopologyContext) && !d.IsKeyedService)?.ImplementationInstance is not TopologyContext context)
        {
            return stores;
        }

        foreach (var need in context.Modules.SelectMany(static m => m.Needs)
            .Where(static n => n.Kind == NeedKind.State && !string.IsNullOrWhiteSpace(n.Name) && n.Name != IntoChatOSNames.ClusterGrainStorage))
        {
            _ = stores.Add(need.Name!);
        }

        return stores;
    }

    private static void RegisterSqliteGrainStores(IServiceCollection services, HashSet<string> stores)
    {
        foreach (var descriptor in services.Where(d => d.ServiceType == typeof(IGrainStorage) && d.ServiceKey is string key && stores.Contains(key)).ToArray())
        {
            _ = services.Remove(descriptor);
        }

        foreach (var name in stores)
        {
            var captured = name;
            _ = services.AddKeyedSingleton<IGrainStorage>(captured, (sp, _) => new SqliteGrainStorage(
                captured, sp.GetRequiredService<SqliteBrainStateStore>(), sp.GetRequiredService<IGrainStorageSerializer>()));
        }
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
#if INTOCHAT_OS_AZURE_STORAGE
        services.AddOptions<Orleans.Configuration.AzureBlobStorageOptions>(IntoChatOSNames.PlatformGrainStorage)
            .Configure<IOptions<OrleansOptions>>(static (options, module) => options.ContainerName = module.Value.GrainStateContainer);
        services.AddKeyedSingleton(IntoChatOSNames.GrainState, static (sp, _) =>
            sp.GetRequiredService<CloudStorageAccount>().Blobs());
        services.AddKeyedSingleton<Azure.Storage.Blobs.BlobContainerClient>(IntoChatOSNames.GrainState, static (sp, _) =>
            sp.GetRequiredKeyedService<Azure.Storage.Blobs.BlobServiceClient>(IntoChatOSNames.GrainState).GetBlobContainerClient(
                sp.GetRequiredService<IOptions<OrleansOptions>>().Value.GrainStateContainer));
#else
        _ = services;
        throw new PlatformNotSupportedException("Azure cloud storage is excluded from this build (IntoChatOSBundleAzureStorage=false).");
#endif
    }

    private sealed class SovereignJournalingPreConfigured;
}
