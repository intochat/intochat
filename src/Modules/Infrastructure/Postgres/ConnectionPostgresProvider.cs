using Microsoft.Extensions.Logging;
using Npgsql;

namespace IntoChat.OS.Modules.Postgres;

internal sealed class ConnectionPostgresProviderFactory(ILogger<PostgresProvider>? logger = null) : IConnectionPostgresProviderFactory
{
    public IPostgresProvider ForConnectionString(string connectionString) => new ConnectionPostgresProvider(connectionString, logger);
}

internal sealed class ConnectionPostgresProvider(string connectionString, ILogger<PostgresProvider>? logger = null) : IPostgresProvider
{
    private async Task<T> Execute<T>(Func<PostgresProvider, Task<T>> operation)
    {
        await using var source = PostgresConnectionSettings.BuildDataSource(
            PostgresConnectionSettings.Parse(connectionString).ConnectionString,
            "intochat.postgres.connection");
        return await operation(new PostgresProvider(source, logger));
    }
    public Task<PostgresQueryResult> QueryAsync(string sql, int maxRows, IReadOnlyList<PostgresParameter> parameters, CancellationToken cancellationToken)
        => Execute(provider => provider.QueryAsync(sql, maxRows, parameters, cancellationToken));
    public Task<PostgresSchema> ReadSchemaAsync(string? table, CancellationToken cancellationToken)
        => Execute(provider => provider.ReadSchemaAsync(table, cancellationToken));
    public Task<PostgresConnection> PingAsync(CancellationToken cancellationToken)
        => Execute(provider => provider.PingAsync(cancellationToken));
}
