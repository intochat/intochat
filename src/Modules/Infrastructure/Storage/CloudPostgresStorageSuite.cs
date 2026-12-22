using DigitalBrain.Runtime.Orleans.Persistence;
using DigitalBrain.State;
using IntoChat.OS.Host.Persistence;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.Infrastructure.Qdrant;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace IntoChat.OS.Modules.Infrastructure.Storage;

public sealed class CloudPostgresStorageSuite(string postgresConnectionString, SovereignHome scratchHome) : IBrainStorageSuite
{
    public string Name => "CloudPostgres";

    public bool IsVolatile => false;

    public void Register(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(scratchHome);
        services.Replace(ServiceDescriptor.Singleton<IBrainStateStore>(_ => new PostgresBrainStateStore(postgresConnectionString)));
        services.Replace(ServiceDescriptor.Singleton<IBrainPersistenceStore>(sp =>
            new PostgresBrainPersistenceStore(sp.GetService<NpgsqlDataSource>() ?? NpgsqlDataSource.Create(postgresConnectionString))));
        services.TryAddSingleton(sp => new SlabBrainVectorStore(scratchHome));
        services.Replace(ServiceDescriptor.Singleton<IBrainVectorStore>(sp =>
            new QdrantBrainVectorStore(sp.GetRequiredService<SlabBrainVectorStore>(), sp.GetService<IQdrant>())));
        services.Replace(ServiceDescriptor.Singleton<IBrainCasStore>(_ => new SealedCasBlobStore(scratchHome)));
        services.TryAddSingleton<IBrainGraphStore, RelateDbBrainGraphStore>();
    }
}
