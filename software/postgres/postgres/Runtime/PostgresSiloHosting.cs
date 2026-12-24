using IntoChat.Host.Configuration;
using IntoChat.Host.Persistence;
using IntoChat.Host.Storage;
using IntoChat.Host.Strategies;
using IntoChat.Modules.Infrastructure.Storage;
using IntoChat.State;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Npgsql;
using Orleans.Journaling;

namespace IntoChat.Persistence;

public static class PostgresSiloHosting
{
    public static void AddIntoChatPersistence(this ISiloBuilder silo)
    {
        ArgumentNullException.ThrowIfNull(silo);
        var home = ResolveOrRegisterHome(silo.Services, silo.Configuration);
        RegisterCoreStorageSuite(silo.Services, home);

        var pgConn = ResolvePostgresConnectionString(silo.Configuration);
        if (!string.IsNullOrWhiteSpace(pgConn))
        {
            var dataSource = NpgsqlDataSource.Create(pgConn);
            _ = silo.Services.AddSingleton(dataSource);
            _ = silo.Services.AddSingleton<ILifecycleParticipant<ISiloLifecycle>>(new PostgresSchemaLifecycle(dataSource));
            _ = silo.UseIntoChatOrleansPostgres(pgConn, singleSiloLocal: false, sharedDataSource: dataSource);
            RegisterPostgresJournalStorage(silo);
            return;
        }

        if (home.IsInMemory || string.Equals(silo.Configuration["IntoChatOS:Storage:UseInMemory"], "true", StringComparison.OrdinalIgnoreCase))
        {
            ConfigureInMemoryGrainStores(silo);
            return;
        }

        var embeddedPg = EmbeddedPostgresRuntime.StartAsync(home, silo.Configuration).GetAwaiter().GetResult();
        var embeddedDataSource = NpgsqlDataSource.Create(embeddedPg.ConnectionString);
        _ = silo.Services.AddSingleton(embeddedPg);
        _ = silo.Services.AddSingleton(embeddedDataSource);
        _ = silo.Services.AddSingleton<ILifecycleParticipant<ISiloLifecycle>>(new PostgresSchemaLifecycle(embeddedDataSource));
        _ = silo.UseIntoChatOrleansPostgres(embeddedPg.ConnectionString, singleSiloLocal: embeddedPg.IsEmbedded, sharedDataSource: embeddedDataSource);
        RegisterPostgresJournalStorage(silo);
    }

    internal static string? ResolvePostgresConnectionString(IConfiguration configuration)
        => configuration.GetConnectionString("intochat-postgres")
            ?? configuration.GetConnectionString("postgres")
            ?? configuration["IntoChatOS:Storage:PostgresConnectionString"];

    private static void RegisterPostgresJournalStorage(ISiloBuilder silo)
        => _ = silo.AddJournalStorage<PostgresJournalStorageProvider>(
            "Default",
            static sp =>
            {
                var stateStore = sp.GetRequiredService<IBrainStateStore>();
                var metaStore = stateStore as IBrainJournalMetadataStore
                    ?? throw new InvalidOperationException($"Registered {nameof(IBrainStateStore)} ({stateStore.GetType().Name}) must implement {nameof(IBrainJournalMetadataStore)}.");
                return new PostgresJournalStorageProvider(stateStore, metaStore, sp.GetService<IOptions<JournaledStateManagerOptions>>());
            });

    private static void RegisterCoreStorageSuite(IServiceCollection services, SovereignHome home)
    {
        if (services.Any(static d => d.ServiceType == typeof(IBrainStateStore))) { return; }
        _ = services.AddSingleton(home);
        services.TryAddSingleton<DigitalBrain.Runtime.Orleans.Persistence.InMemoryBrainPersistenceStore>();
        services.TryAddSingleton<IntoChat.Persistence.Memory.InMemoryMemoryStore>();
        services.TryAddSingleton<IntoChat.Persistence.Postgres.InMemoryGraphBCsrStore>();
        services.Replace(ServiceDescriptor.Singleton<IBrainStateStore>(static sp =>
            sp.GetService<PostgresBrainStateStore>()
            ?? throw new InvalidOperationException("No durable PostgresBrainStateStore is registered.")));
        services.Replace(ServiceDescriptor.Singleton<DigitalBrain.Runtime.Orleans.Persistence.IBrainPersistenceStore>(static sp =>
            sp.GetService<NpgsqlDataSource>() is { } ds
                ? new PostgresBrainPersistenceStore(ds)
                : sp.GetRequiredService<DigitalBrain.Runtime.Orleans.Persistence.InMemoryBrainPersistenceStore>()));
        services.Replace(ServiceDescriptor.Singleton<IntoChat.Memory.IMemoryStore>(static sp =>
            sp.GetService<NpgsqlDataSource>() is { } ds
                ? new IntoChat.Persistence.Memory.PostgresMemoryStore(ds)
                : sp.GetRequiredService<IntoChat.Persistence.Memory.InMemoryMemoryStore>()));
        services.TryAddSingleton<IBrainVectorStore>(static sp =>
            sp.GetService<NpgsqlDataSource>() is { } ds
                ? new IntoChat.Persistence.Postgres.PostgresVectorStore(ds)
                : throw new InvalidOperationException("No NpgsqlDataSource or in-memory IBrainVectorStore is registered."));
        services.Replace(ServiceDescriptor.Singleton<IntoChat.Modules.AI.Resonance.IGraphBCsrStore>(static sp =>
            sp.GetService<NpgsqlDataSource>() is { } ds
                ? new IntoChat.Persistence.Postgres.PostgresGraphBCsrStore(ds)
                : sp.GetRequiredService<IntoChat.Persistence.Postgres.InMemoryGraphBCsrStore>()));
        services.TryAddSingleton<IBrainCasStore>(sp => new SealedCasBlobStore(home, sp.GetService<IntoChat.Host.Custody.IMasterKeyCustody>()));
        services.TryAddSingleton<IBrainGraphStore>(static sp =>
        {
            if (sp.GetService<RelateDbBrainGraphStore>() is { } existing)
            {
                return existing;
            }

            var dataSource = sp.GetService<NpgsqlDataSource>();
            if (sp.GetService<IntoChat.Modules.RelateDb.IRelateGraphs>() is { } graphs)
            {
                return new RelateDbBrainGraphStore(
                    graphs,
                    dataSource is not null ? new PostgresBrainGraphStore(dataSource) : null);
            }

            return dataSource is not null
                ? new PostgresBrainGraphStore(dataSource)
                : throw new InvalidOperationException(
                    $"Cannot construct {nameof(IBrainGraphStore)}: neither {nameof(IntoChat.Modules.RelateDb.IRelateGraphs)} nor {nameof(NpgsqlDataSource)} is registered.");
        });
        services.TryAddSingleton<Microsoft.AspNetCore.DataProtection.Repositories.IXmlRepository>(static sp =>
            new BrainStateDataProtectionRepository(sp.GetRequiredService<IBrainStateStore>()));
    }

    private static void ConfigureInMemoryGrainStores(ISiloBuilder silo)
    {
        _ = silo.AddMemoryGrainStorageAsDefault();
        _ = silo.AddMemoryGrainStorage(IntoChatOSNames.PlatformGrainStorage);
        _ = silo.AddMemoryGrainStorage(IntoChatOSNames.ClusterGrainStorage);
        _ = silo.AddMemoryGrainStorage(IntoChatOSNames.GrainState);
        _ = silo.AddMemoryGrainStorage(HostOrleansPostgresExtensions.BrainStateStorageName);
        _ = silo.UseInMemoryReminderService();
    }

    private static SovereignHome ResolveOrRegisterHome(IServiceCollection services, IConfiguration? configuration)
    {
        if (services.LastOrDefault(static d => d.ServiceType == typeof(SovereignHome) && !d.IsKeyedService)?.ImplementationInstance is SovereignHome existing)
        {
            return existing;
        }

        var home = SovereignHome.Resolve(configuration ?? new ConfigurationBuilder().Build());
        _ = services.AddSingleton(home);
        return home;
    }

    private sealed class PostgresSchemaLifecycle(NpgsqlDataSource dataSource) : ILifecycleParticipant<ISiloLifecycle>
    {
        public void Participate(ISiloLifecycle lifecycle)
            => lifecycle.Subscribe(
                nameof(PostgresSchemaLifecycle),
                ServiceLifecycleStage.RuntimeInitialize,
                ct => OrleansPostgresSchemaInitializer.EnsureOrleansAndDigitalBrainSchemaAsync(dataSource, ct));
    }
}
