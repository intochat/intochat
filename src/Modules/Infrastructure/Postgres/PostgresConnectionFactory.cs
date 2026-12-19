using System.Collections.Concurrent;
using IntoChat.OS.Modules.Postgres.Tables;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace IntoChat.OS.Modules.Postgres;

internal sealed class IntegrationPostgresProvider(
    PostgresSourceRegistry sources,
    ILogger<PostgresProvider> logger) : IPostgresProvider
{
    public async Task<PostgresQueryResult> QueryAsync(string sql, int maxRows, IReadOnlyList<PostgresParameter> parameters, CancellationToken cancellationToken)
        => await (await OpenAsync(cancellationToken).ConfigureAwait(false)).QueryAsync(sql, maxRows, parameters, cancellationToken).ConfigureAwait(false);

    public async Task<PostgresSchema> ReadSchemaAsync(string? table, CancellationToken cancellationToken)
        => await (await OpenAsync(cancellationToken).ConfigureAwait(false)).ReadSchemaAsync(table, cancellationToken).ConfigureAwait(false);

    public async Task<PostgresConnection> PingAsync(CancellationToken cancellationToken)
        => await (await OpenAsync(cancellationToken).ConfigureAwait(false)).PingAsync(cancellationToken).ConfigureAwait(false);

    private async Task<PostgresProvider> OpenAsync(CancellationToken ct)
        => new(await sources.Get(TablePlacement.Shared, ct).ConfigureAwait(false), logger);
}

internal sealed class ConnectionPostgresProviderFactory(ILogger<PostgresProvider> logger) : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, NpgsqlDataSource> _pools = new(StringComparer.Ordinal);

    public IPostgresProvider ForConnectionString(string connectionString)
        => new PooledConnectionPostgresProvider(GetOrCreateSource(connectionString), logger);

    private NpgsqlDataSource GetOrCreateSource(string connectionString)
    {
        var normalized = PostgresConnectionSettings.Parse(connectionString).ConnectionString;
        return _pools.GetOrAdd(normalized, static cs => PostgresConnectionSettings.BuildDataSource(cs, "intochat.postgres.connection"));
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var pool in _pools.Values) { await pool.DisposeAsync().ConfigureAwait(false); }
        _pools.Clear();
    }

    private sealed class PooledConnectionPostgresProvider(NpgsqlDataSource source, ILogger<PostgresProvider> logger) : IPostgresProvider
    {
        public Task<PostgresQueryResult> QueryAsync(string sql, int maxRows, IReadOnlyList<PostgresParameter> parameters, CancellationToken cancellationToken)
            => new PostgresProvider(source, logger).QueryAsync(sql, maxRows, parameters, cancellationToken);

        public Task<PostgresSchema> ReadSchemaAsync(string? table, CancellationToken cancellationToken)
            => new PostgresProvider(source, logger).ReadSchemaAsync(table, cancellationToken);

        public Task<PostgresConnection> PingAsync(CancellationToken cancellationToken)
            => new PostgresProvider(source, logger).PingAsync(cancellationToken);
    }
}
