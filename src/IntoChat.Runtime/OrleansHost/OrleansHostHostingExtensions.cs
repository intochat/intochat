using IntoChat.Host.Storage;
using IntoChat.Modules.Infrastructure.Storage;
using IntoChat.State;
using Microsoft.Extensions.Options;
using Orleans.Configuration;
using Orleans.Journaling;
using Orleans.Serialization;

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
                var metaStore = stateStore as IBrainJournalMetadataStore
                    ?? throw new InvalidOperationException($"Registered {nameof(IBrainStateStore)} ({stateStore.GetType().Name}) must implement {nameof(IBrainJournalMetadataStore)}.");
                return new PostgresJournalStorageProvider(stateStore, metaStore, sp.GetService<IOptions<JournaledStateManagerOptions>>());
            });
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
