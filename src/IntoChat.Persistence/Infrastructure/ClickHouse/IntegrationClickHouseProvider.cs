using ClickHouse.Driver;
using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Modules.ClickHouse.Query;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.ClickHouse;

internal sealed class ClickHouseClientSourceFactory(IHttpClientFactory clients, ILogger<ClickHouseDriverProvider> logger)
{
    public const string DefaultConnectionName = "clickhouse";
    public const string HttpClientName = "IntoChat.Modules.ClickHouse";

    public ConnectionStringClickHouseProvider ForConnectionString(string connectionString)
        => new(connectionString, clients, logger);
}

internal sealed class ConnectionStringClickHouseProvider(string connectionString, IHttpClientFactory clients, ILogger<ClickHouseDriverProvider> logger)
{
    public async Task<ClickHouseQueryResult> QueryAsync(string sql, int maxRows, CancellationToken cancellationToken)
    {
        using var provider = CreateProvider();
        return await provider.QueryAsync(sql, maxRows, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ClickHouseSchema> ReadSchemaAsync(string? table, CancellationToken cancellationToken)
    {
        using var provider = CreateProvider();
        return await provider.ReadSchemaAsync(table, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ClickHouseConnection> PingAsync(CancellationToken cancellationToken)
    {
        using var provider = CreateProvider();
        return await provider.PingAsync(cancellationToken).ConfigureAwait(false);
    }

    private ClickHouseDriverProvider CreateProvider() => new(
        new ClickHouseClient(connectionString, clients, ClickHouseClientSourceFactory.HttpClientName),
        ClickHouseDriverProvider.DatabaseOf(connectionString),
        logger);
}

internal sealed class IntegrationClickHouseProvider(
    IConfiguration configuration,
    IHttpClientFactory clients,
    ILogger<ClickHouseDriverProvider> logger) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ClickHouseDriverProvider? _current;
    private string? _connectionString;

    internal async Task<ClickHouseDriverProvider> MaterializeAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connection = configuration.IntegrationValue("clickhouse", "ConnectionString") ?? configuration.GetConnectionString("clickhouse");
            if (string.IsNullOrWhiteSpace(connection)) { throw new InvalidOperationException("The ClickHouse integration is unavailable."); }
            if (_current is not null && string.Equals(_connectionString, connection, StringComparison.Ordinal)) { return _current; }
            var next = new ClickHouseDriverProvider(
                new ClickHouseClient(connection, clients, ClickHouseClientSourceFactory.HttpClientName),
                ClickHouseDriverProvider.DatabaseOf(connection),
                logger);
            var previous = _current;
            _current = next;
            _connectionString = connection;
            previous?.Dispose();
            return _current;
        }
        finally { _gate.Release(); }
    }

    public async Task<ClickHouseQueryResult> QueryAsync(string sql, int maxRows, CancellationToken cancellationToken)
        => await (await MaterializeAsync(cancellationToken).ConfigureAwait(false)).QueryAsync(sql, maxRows, cancellationToken).ConfigureAwait(false);

    public async Task<ClickHouseSchema> ReadSchemaAsync(string? table, CancellationToken cancellationToken)
        => await (await MaterializeAsync(cancellationToken).ConfigureAwait(false)).ReadSchemaAsync(table, cancellationToken).ConfigureAwait(false);

    public async Task<ClickHouseConnection> PingAsync(CancellationToken cancellationToken)
        => await (await MaterializeAsync(cancellationToken).ConfigureAwait(false)).PingAsync(cancellationToken).ConfigureAwait(false);

    public void Dispose()
    {
        _current?.Dispose();
        _current = null;
        _gate.Dispose();
    }
}
