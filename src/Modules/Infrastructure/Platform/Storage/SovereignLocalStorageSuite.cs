using DigitalBrain.Runtime.Orleans.Persistence;
using IntoChat.OS.Host.Custody;
using IntoChat.OS.Host.Persistence;
using IntoChat.OS.State;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Host.Storage;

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
        services.TryAddSingleton(sp => new SqliteBrainStateStore(Home, sp.GetService<IMasterKeyCustody>()));
        services.TryAddSingleton(sp => new SlabBrainVectorStore(Home, sp.GetService<IMasterKeyCustody>()));
        services.TryAddSingleton(sp => new SovereignGraphBCsrStore(Home, sp.GetService<IMasterKeyCustody>()));
        services.TryAddSingleton(new SqliteBrainGraphStore(Home));
        services.TryAddSingleton(new SqliteTableStore(Home));
        services.TryAddSingleton(new SqliteBrainPersistenceStore(Home));
        services.TryAddSingleton<StorageMigrationDetector>();
        services.Replace(ServiceDescriptor.Singleton<IBrainStateStore>(static sp => sp.GetRequiredService<SqliteBrainStateStore>()));
        services.Replace(ServiceDescriptor.Singleton<IBrainVectorStore>(static sp => sp.GetRequiredService<SlabBrainVectorStore>()));
        services.Replace(ServiceDescriptor.Singleton<IBrainCasStore>(sp => new SealedCasBlobStore(Home, sp.GetService<IMasterKeyCustody>())));
        services.Replace(ServiceDescriptor.Singleton<IBrainPersistenceStore>(static sp => sp.GetRequiredService<SqliteBrainPersistenceStore>()));
        services.TryAddSingleton<IBrainGraphStore>(static sp => sp.GetRequiredService<SqliteBrainGraphStore>());
    }
}
