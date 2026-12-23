using DigitalBrain.Runtime.Orleans.Persistence;
using IntoChat.Host.Custody;
using IntoChat.Host.Persistence;
using IntoChat.Host.Strategies;
using IntoChat.Memory;
using IntoChat.Modules.Infrastructure.Storage;
using IntoChat.Modules.Postgres.Tables;
using IntoChat.Persistence.Memory;
using IntoChat.State;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace IntoChat.Host.Storage;

public sealed class SovereignLocalStorageSuite : IBrainStorageSuite
{
    public SovereignLocalStorageSuite(SovereignHome home, bool isVolatile)
    {
        Home = home ?? throw new ArgumentNullException(nameof(home));
        IsVolatile = isVolatile;
    }

    public SovereignHome Home { get; }

    public string Name => IsVolatile ? "SovereignLocalAmnesic" : "SovereignLocal";

    public bool IsVolatile { get; }

    public static SovereignLocalStorageSuite Embedded(SovereignHome home)
    {
        ArgumentNullException.ThrowIfNull(home);
        return new SovereignLocalStorageSuite(home, isVolatile: false);
    }

    public static SovereignLocalStorageSuite Amnesic(SovereignHome? home = null)
    {
        var resolved = home is { IsInMemory: true }
            ? home
            : new SovereignHome(
                SovereignPersistenceMode.PortableAmnesic,
                Path.Combine(Path.GetTempPath(), "intochat-amnesic-ram"),
                IsInMemory: true,
                MasterKeyCustodyKind.EphemeralRam);
        return new SovereignLocalStorageSuite(resolved, isVolatile: true);
    }

    public static SovereignLocalStorageSuite ForHome(SovereignHome home)
    {
        ArgumentNullException.ThrowIfNull(home);
        return home.IsInMemory ? Amnesic(home) : Embedded(home);
    }

    public void Register(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _ = services.AddSingleton(Home);
        services.TryAddSingleton<InMemoryBrainStateStore>();
        services.TryAddSingleton(sp => new SlabBrainVectorStore(Home, sp.GetService<IMasterKeyCustody>()));
        services.TryAddSingleton(sp => new SovereignGraphBCsrStore(Home, sp.GetService<IMasterKeyCustody>()));
        services.TryAddSingleton<InMemoryBrainGraphStore>();
        services.TryAddSingleton<InMemoryTableStore>();
        services.TryAddSingleton<InMemoryBrainPersistenceStore>();
        services.TryAddSingleton<InMemoryMemoryStore>();
        services.TryAddSingleton<StorageMigrationDetector>();
        services.Replace(ServiceDescriptor.Singleton<IBrainStateStore>(static sp =>
            sp.GetService<PostgresBrainStateStore>() ?? (IBrainStateStore)sp.GetRequiredService<InMemoryBrainStateStore>()));
        services.Replace(ServiceDescriptor.Singleton<IBrainVectorStore>(static sp => sp.GetRequiredService<SlabBrainVectorStore>()));
        services.Replace(ServiceDescriptor.Singleton<IBrainCasStore>(sp => new SealedCasBlobStore(Home, sp.GetService<IMasterKeyCustody>())));
        services.Replace(ServiceDescriptor.Singleton<IBrainPersistenceStore>(static sp =>
            sp.GetService<NpgsqlDataSource>() is { } ds
                ? new PostgresBrainPersistenceStore(ds)
                : sp.GetRequiredService<InMemoryBrainPersistenceStore>()));
        services.Replace(ServiceDescriptor.Singleton<IMemoryStore>(static sp =>
            sp.GetService<NpgsqlDataSource>() is { } ds
                ? new PostgresMemoryStore(ds)
                : sp.GetRequiredService<InMemoryMemoryStore>()));
        services.TryAddSingleton<IBrainGraphStore>(static sp =>
            sp.GetService<NpgsqlDataSource>() is { } ds
                ? new PostgresBrainGraphStore(ds)
                : sp.GetRequiredService<InMemoryBrainGraphStore>());
        services.TryAddSingleton<ITableStore>(static sp => sp.GetRequiredService<InMemoryTableStore>());
    }
}
