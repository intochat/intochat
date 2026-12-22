using IntoChat.Hosting;
using IntoChat.State;
using IntoChat.Host.Configuration;
using IntoChat.Host.Persistence;
using IntoChat.Host.Storage;
using IntoChat.Host.Strategies;
using IntoChat.Modules.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Orleans.Journaling;
using Orleans.Storage;

namespace IntoChat.Kernel.Composition.Kernel;

internal static class SovereignStorageHosting
{
    public static bool IsCloud(IServiceCollection services)
    {
        _ = services;
        return false;
    }

    public static void PreConfigureSiloJournaling(ISiloBuilder silo)
    {
        ArgumentNullException.ThrowIfNull(silo);
        if (silo.Services.Any(static d => d.ServiceType == typeof(SovereignJournalingPreConfigured)))
        {
            return;
        }

        var home = ResolveOrRegisterHome(silo.Services, silo.Configuration);
        var suite = SovereignLocalStorageSuite.ForHome(home);
        _ = silo.Services.AddDigitalBrain().UseStorageSuite(suite);
        silo.Services.TryAddSingleton<IBrainGraphStore, RelateDbBrainGraphStore>();
        silo.Services.TryAddSingleton<Microsoft.AspNetCore.DataProtection.Repositories.IXmlRepository>(static sp =>
            new BrainStateDataProtectionRepository(sp.GetRequiredService<IBrainStateStore>()));

        _ = silo.Services.AddSingleton(new SovereignJournalingPreConfigured());
        _ = silo.AddJournalStorage<PostgresJournalStorageProvider>(
            "Default",
            static sp =>
            {
                var stateStore = sp.GetRequiredService<IBrainStateStore>();
                var metaStore = stateStore as IBrainJournalMetadataStore ?? sp.GetRequiredService<InMemoryBrainStateStore>();
                return new PostgresJournalStorageProvider(stateStore, metaStore, sp.GetService<IOptions<JournaledStateManagerOptions>>());
            });
    }

    public static void ConfigureSovereignOrleansStores(IServiceCollection services, IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var home = ResolveOrRegisterHome(services, configuration);
        if (services.All(static d => d.ServiceType != typeof(IBrainStateStore)))
        {
            var suite = SovereignLocalStorageSuite.ForHome(home);
            _ = services.AddDigitalBrain().UseStorageSuite(suite);
            services.TryAddSingleton<IBrainGraphStore, RelateDbBrainGraphStore>();
            services.TryAddSingleton<Microsoft.AspNetCore.DataProtection.Repositories.IXmlRepository>(static sp =>
                new BrainStateDataProtectionRepository(sp.GetRequiredService<IBrainStateStore>()));
        }

        if ((configuration is not null && !string.IsNullOrWhiteSpace(BrainHosting.ResolvePostgresConnectionString(configuration)))
            || (!home.IsInMemory && !string.Equals(configuration?["IntoChatOS:Storage:UseInMemory"], "true", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        RegisterBrainStateGrainStores(services, new HashSet<string>(StringComparer.Ordinal)
        {
            "Default",
            IntoChatOSNames.PlatformGrainStorage,
            IntoChatOSNames.ClusterGrainStorage,
            IntoChatOSNames.GrainState,
            HostOrleansPostgresExtensions.BrainStateStorageName,
        });
        _ = services.RemoveAll<IReminderTable>();
        _ = services.AddSingleton<IReminderTable, InMemoryReminderTable>();
    }

    private static void RegisterBrainStateGrainStores(IServiceCollection services, HashSet<string> stores)
    {
        foreach (var descriptor in services.Where(d => d.ServiceType == typeof(IGrainStorage) && d.ServiceKey is string key && stores.Contains(key)).ToArray())
        {
            _ = services.Remove(descriptor);
        }

        foreach (var name in stores)
        {
            var captured = name;
            _ = services.AddKeyedSingleton<IGrainStorage>(captured, (sp, _) => new BrainStateGrainStorage(
                captured, sp.GetRequiredService<IBrainStateStore>(), sp.GetRequiredService<IGrainStorageSerializer>()));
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

    private sealed class SovereignJournalingPreConfigured;
}
