using IntoChat.Host.Storage;
using IntoChat.Modules.Infrastructure.Storage;
using IntoChat.State;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Orleans.Configuration;
using Orleans.Journaling;
using Orleans.Serialization;
using Orleans.Storage;

namespace IntoChat.OrleansHost;

public interface IOrleansHostModule
{
    void Configure(ISiloBuilder silo);
}

public static class OrleansHostHostingExtensions
{
    public static ISiloBuilder AddIntoChatOrleansHost(
        this ISiloBuilder silo,
        IEnumerable<IOrleansHostModule>? modules = null)
    {
        ArgumentNullException.ThrowIfNull(silo);
        _ = silo.Services.AddSerializer(static serializer => _ = serializer.AddAssembly(typeof(OrleansHostHostingExtensions).Assembly));
        if (modules is not null)
        {
            foreach (var module in modules)
            {
                module.Configure(silo);
            }
        }

        return silo;
    }

    public static ISiloBuilder AddPostgresJournalStorage(this ISiloBuilder silo, string providerName = "Default")
    {
        ArgumentNullException.ThrowIfNull(silo);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerName);
        return silo.AddJournalStorage<PostgresJournalStorageProvider>(
            providerName,
            static sp =>
            {
                var stateStore = sp.GetRequiredService<IBrainStateStore>();
                var metaStore = stateStore as IBrainJournalMetadataStore ?? sp.GetRequiredService<InMemoryBrainStateStore>();
                return new PostgresJournalStorageProvider(stateStore, metaStore, sp.GetService<IOptions<JournaledStateManagerOptions>>());
            });
    }

    public static IServiceCollection AddBrainStateGrainStorage(this IServiceCollection services, string storeName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(storeName);
        foreach (var descriptor in services.Where(d => d.ServiceType == typeof(IGrainStorage) && Equals(d.ServiceKey, storeName)).ToArray())
        {
            _ = services.Remove(descriptor);
        }

        return services.AddKeyedSingleton<IGrainStorage>(storeName, (sp, _) => new BrainStateGrainStorage(
            storeName,
            sp.GetRequiredService<IBrainStateStore>(),
            sp.GetRequiredService<IGrainStorageSerializer>()));
    }

    public static IServiceCollection AddInMemoryReminderTable(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _ = services.RemoveAll<IReminderTable>();
        return services.AddSingleton<IReminderTable, InMemoryReminderTable>();
    }

    public static void ConfigureSingleSiloMembership(
        ClusterMembershipOptions membership,
        bool isDevelopment,
        bool isLocalhostSingleSilo = false)
    {
        ArgumentNullException.ThrowIfNull(membership);
        membership.IAmAliveTablePublishTimeout = TimeSpan.FromSeconds(10);
        membership.NumMissedTableIAmAliveLimit = 2;
        membership.TableRefreshTimeout = isLocalhostSingleSilo ? TimeSpan.FromSeconds(5) : TimeSpan.FromSeconds(15);
        membership.MaxJoinAttemptTime = isLocalhostSingleSilo ? TimeSpan.FromSeconds(5) : TimeSpan.FromMinutes(2);
        if (isLocalhostSingleSilo)
        {
            membership.ProbeTimeout = TimeSpan.FromMilliseconds(250);
            membership.NumVotesForDeathDeclaration = 1;
        }

        membership.DefunctSiloCleanupPeriod = isDevelopment ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(5);
        membership.DefunctSiloExpiration = isDevelopment ? TimeSpan.FromMinutes(5) : TimeSpan.FromHours(1);
    }
}
