using DigitalBrain.State;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Modules.AI.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Orleans.Configuration;
using Orleans.Hosting;
using Orleans.Journaling;
using Orleans.Serialization;
using Orleans.Storage;

namespace IntoChat.OS.OrleansHost;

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
        _ = silo.Services.AddSerializer(static serializer => _ = serializer.AddAssembly(typeof(WorkItemGrain).Assembly));
        if (modules is not null)
        {
            foreach (var module in modules)
            {
                module.Configure(silo);
            }
        }

        return silo;
    }

    public static ISiloBuilder AddSqliteJournalStorage(this ISiloBuilder silo, string providerName = "Default")
    {
        ArgumentNullException.ThrowIfNull(silo);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerName);
        return silo.AddJournalStorage<SqliteJournalStorageProvider>(
            providerName,
            static sp => new SqliteJournalStorageProvider(
                sp.GetRequiredService<SqliteBrainStateStore>(),
                sp.GetService<IOptions<JournaledStateManagerOptions>>()));
    }

    public static IServiceCollection AddSqliteGrainStorage(this IServiceCollection services, string storeName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(storeName);
        foreach (var descriptor in services.Where(d => d.ServiceType == typeof(IGrainStorage) && Equals(d.ServiceKey, storeName)).ToArray())
        {
            _ = services.Remove(descriptor);
        }

        return services.AddKeyedSingleton<IGrainStorage>(storeName, (sp, _) => new SqliteGrainStorage(
            storeName,
            sp.GetRequiredService<SqliteBrainStateStore>(),
            sp.GetRequiredService<IGrainStorageSerializer>()));
    }

    public static IServiceCollection AddSqliteReminderTable(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _ = services.RemoveAll<IReminderTable>();
        return services.AddSingleton<IReminderTable>(static sp => new SqliteReminderTable(sp.GetRequiredService<SqliteBrainStateStore>()));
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
