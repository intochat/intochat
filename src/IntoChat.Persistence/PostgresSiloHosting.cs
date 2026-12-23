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
using Orleans.Storage;

namespace IntoChat.Persistence;

public static class PostgresSiloHosting
{
    public static void AddIntoChatPersistence(this ISiloBuilder silo)
    {
        ArgumentNullException.ThrowIfNull(silo);
        var home = ResolveOrRegisterHome(silo.Services, silo.Configuration);
        RegisterCoreStorageSuite(silo.Services, home);

        _ = silo.AddJournalStorage<PostgresJournalStorageProvider>(
            "Default",
            static sp =>
            {
                var stateStore = sp.GetRequiredService<IBrainStateStore>();
                var metaStore = stateStore as IBrainJournalMetadataStore ?? sp.GetRequiredService<InMemoryBrainStateStore>();
                return new PostgresJournalStorageProvider(stateStore, metaStore, sp.GetService<IOptions<JournaledStateManagerOptions>>());
            });

        var pgConn = ResolvePostgresConnectionString(silo.Configuration);
        if (!string.IsNullOrWhiteSpace(pgConn))
        {
            var dataSource = NpgsqlDataSource.Create(pgConn);
            _ = silo.Services.AddSingleton(dataSource);
            _ = silo.Services.AddSingleton<ILifecycleParticipant<ISiloLifecycle>>(new PostgresSchemaLifecycle(dataSource));
            _ = silo.UseIntoChatOrleansPostgres(pgConn, singleSiloLocal: false, sharedDataSource: dataSource);
            return;
        }

        if (home.IsInMemory || string.Equals(silo.Configuration["IntoChatOS:Storage:UseInMemory"], "true", StringComparison.OrdinalIgnoreCase))
        {
            ConfigureInMemoryGrainStores(silo.Services);
            return;
        }

        var embeddedPg = EmbeddedPostgresRuntime.StartAsync(home, silo.Configuration).GetAwaiter().GetResult();
        var embeddedDataSource = NpgsqlDataSource.Create(embeddedPg.ConnectionString);
        _ = silo.Services.AddSingleton(embeddedPg);
        _ = silo.Services.AddSingleton(embeddedDataSource);
        _ = silo.Services.AddSingleton<ILifecycleParticipant<ISiloLifecycle>>(new PostgresSchemaLifecycle(embeddedDataSource));
        _ = silo.UseIntoChatOrleansPostgres(embeddedPg.ConnectionString, singleSiloLocal: embeddedPg.IsEmbedded, sharedDataSource: embeddedDataSource);
    }

    public static void ConfigureSovereignOrleansStores(IServiceCollection services, IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        var home = ResolveOrRegisterHome(services, configuration);
        RegisterCoreStorageSuite(services, home);

        if ((configuration is not null && !string.IsNullOrWhiteSpace(ResolvePostgresConnectionString(configuration)))
            || (!home.IsInMemory && !string.Equals(configuration?["IntoChatOS:Storage:UseInMemory"], "true", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        ConfigureInMemoryGrainStores(services);
    }

    internal static string? ResolvePostgresConnectionString(IConfiguration configuration)
        => configuration.GetConnectionString("intochat-postgres")
            ?? configuration.GetConnectionString("postgres")
            ?? configuration["IntoChatOS:Storage:PostgresConnectionString"];

    private static void RegisterCoreStorageSuite(IServiceCollection services, SovereignHome home)
    {
        if (services.Any(static d => d.ServiceType == typeof(IBrainStateStore))) { return; }
        _ = services.AddSingleton(home);
        services.TryAddSingleton<InMemoryBrainStateStore>();
        services.TryAddSingleton<InMemoryBrainGraphStore>();
        services.TryAddSingleton<InMemoryTableStore>();
        services.TryAddSingleton<DigitalBrain.Runtime.Orleans.Persistence.InMemoryBrainPersistenceStore>();
        services.TryAddSingleton<IntoChat.Persistence.Memory.InMemoryMemoryStore>();
        services.TryAddSingleton<IntoChat.Persistence.Postgres.InMemoryGraphBCsrStore>();
        services.Replace(ServiceDescriptor.Singleton<IBrainStateStore>(static sp =>
            sp.GetService<PostgresBrainStateStore>() ?? (IBrainStateStore)sp.GetRequiredService<InMemoryBrainStateStore>()));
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
        services.TryAddSingleton<IBrainGraphStore, RelateDbBrainGraphStore>();
        services.TryAddSingleton<IntoChat.Modules.Postgres.Tables.ITableStore>(static sp => sp.GetRequiredService<InMemoryTableStore>());
        services.TryAddSingleton<Microsoft.AspNetCore.DataProtection.Repositories.IXmlRepository>(static sp =>
            new BrainStateDataProtectionRepository(sp.GetRequiredService<IBrainStateStore>()));
    }

    private static void ConfigureInMemoryGrainStores(IServiceCollection services)
    {
        HashSet<string> stores =
        [
            "Default",
            IntoChatOSNames.PlatformGrainStorage,
            IntoChatOSNames.ClusterGrainStorage,
            IntoChatOSNames.GrainState,
            HostOrleansPostgresExtensions.BrainStateStorageName,
        ];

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

        _ = services.RemoveAll<IReminderTable>();
        _ = services.AddSingleton<IReminderTable, InMemoryReminderTable>();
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
