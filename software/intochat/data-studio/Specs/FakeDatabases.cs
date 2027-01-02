using System.Collections.Concurrent;
using IntoChat.Sdk.Data;
using IntoChat.Sdk.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Software.DataStudio.Specs;

/// <summary>
/// Stands in for every SQL and graph database; each answers with its own address. The database itself is private because
/// Orleans registers any reachable class with a grain contract, and specs are compiled into the software's assembly: a
/// visible fake would be loaded beside the real databases everywhere else.
/// </summary>
internal static class FakeDatabases
{
    public static void AddTo(IServiceCollection services)
    {
        services.AddSingleton<IDataSourceContributor>(new Source("sqlite", DataEngineKind.Sql, "data.sql.sqlite"));
        services.AddSingleton<IDataSourceContributor>(new Source("postgres", DataEngineKind.Sql, "data.sql"));
        services.AddSingleton<IDataSourceContributor>(new Source("qdrant", DataEngineKind.Vector, SqlNeuronType: null));
        var real = services.Last(static service => service.ServiceType == typeof(INeuronProxies)).ImplementationFactory!;
        services.Replace(ServiceDescriptor.Singleton<INeuronProxies>(sp => new Neurons((INeuronProxies)real(sp))));
    }

    private sealed record Source(string Id, DataEngineKind Kind, string? SqlNeuronType) : IDataSourceContributor
    {
        public ValueTask<DataSourceDescriptor> DescribeAsync(CancellationToken ct = default)
            => ValueTask.FromResult(new DataSourceDescriptor(Id, Id, "", Kind, "", IsHealthy: true, SqlNeuronType));
    }

    private sealed class Neurons(INeuronProxies real) : INeuronProxies
    {
        private readonly ConcurrentDictionary<NeuronId, FakeDatabase> _databases = new();

        public T Get<T>(NeuronId id) where T : class
            => typeof(T) == typeof(ISqlDatabase) || typeof(T) == typeof(IGraphDatabase)
                ? (T)(object)_databases.GetOrAdd(id, static address => new FakeDatabase(address))
                : real.Get<T>(id);
    }

    private sealed class FakeDatabase(NeuronId id) : ISqlDatabase, IGraphDatabase
    {
        private string Address => $"{id.Type} of {id.Brain.Value}";

        public Task<SqlQueryResult> QueryReadOnlyAsync(string sql, IReadOnlyDictionary<string, string?>? parameters = null, int maxRows = 200, CancellationToken ct = default)
            => Task.FromResult(new SqlQueryResult(["answer"], [[Address]], 1, false, 1.0));

        public Task<SqlQueryResult> InspectSqliteFileAsync(StorageRef sqliteFile, string sql, int maxRows = 200, CancellationToken ct = default)
            => id.Type != "data.sql.sqlite" ? throw new NotSupportedException("Only SQLite reads .sqlite files.")
                : !sql.StartsWith("SELECT", StringComparison.Ordinal) ? throw new InvalidOperationException("Only read-only SELECT queries are allowed.")
                : Task.FromResult(new SqlQueryResult(["count"], [["42"]], 1, false, 1.0));

        public Task<GraphQueryResult> QueryReadAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, int maxRows = 1000, CancellationToken ct = default)
            => Task.FromResult(new GraphQueryResult(["answer"], [new() { ["answer"] = Address }], 0, 0, 1.0));

        public Task<long> ExecuteAsync(string sql, IReadOnlyDictionary<string, string?>? parameters = null, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<SqlSchemaDto> ReadSchemaAsync(string? table = null, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<GraphQueryResult> MutateAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<GraphQueryResult> UpsertNodeAsync(string label, string keyProperty, object keyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<GraphQueryResult> UpsertRelationshipAsync(string fromLabel, string fromKeyProperty, object fromKeyValue, string relationshipType, string toLabel, string toKeyProperty, object toKeyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<GraphSnapshot> SnapshotAsync(int maxNodes = 250, int maxRelationships = 500, CancellationToken ct = default) => throw new NotSupportedException();

        public Task FlushCheckpointAsync(CancellationToken ct = default) => throw new NotSupportedException();

        public Task Fire(Impulse<Signal> impulse) => throw new NotSupportedException();

        public Task Connect(SynapseEdge synapse, CancellationToken ct = default) => throw new NotSupportedException();

        public Task Disconnect(SynapseId id, CancellationToken ct = default) => throw new NotSupportedException();

        public ValueTask<SynapseEdge[]> Synapses() => throw new NotSupportedException();

        public Task Reinforce(CauseId cause, Outcome outcome, CancellationToken ct = default) => throw new NotSupportedException();

        public IAsyncEnumerable<Impulse<Signal>> Propagate(Impulse<Signal> impulse, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
