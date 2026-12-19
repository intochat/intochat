using ClickHouse.Driver;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using IntoChat.OS.Modules.ClickHouse.Query;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.ClickHouse;

internal sealed class ClickHouseClientSourceFactory(IHttpClientFactory clients, ILogger<ClickHouseDriverProvider> logger)
{
    public const string DefaultConnectionName = "clickhouse";
    public const string HttpClientName = "IntoChat.OS.Modules.ClickHouse";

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
    IModuleIntegrations<ClickHouseModule> integrations,
    IHttpClientFactory clients,
    ILogger<ClickHouseDriverProvider> logger) : IIntegrationStartup, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ClickHouseDriverProvider? _current;
    private long _revision = -1;

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        var snapshot = await integrations.Get("clickhouse").ReadAsync(cancellationToken).ConfigureAwait(false);
        if (snapshot.Status == IntegrationStatus.Ready)
        {
            _ = await MaterializeAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    internal async Task<ClickHouseDriverProvider> MaterializeAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var handle = integrations.Get("clickhouse");
            var snapshot = await handle.ReadAsync(ct).ConfigureAwait(false);
            if (snapshot.Status != IntegrationStatus.Ready) { throw new InvalidOperationException("The ClickHouse integration is unavailable."); }
            if (_current is not null && _revision == snapshot.Revision) { return _current; }
            var released = await handle.ReleaseAsync(ct).ConfigureAwait(false);
            if (released.Snapshot.Status != IntegrationStatus.Ready) { throw new InvalidOperationException("The ClickHouse integration is unavailable."); }
            var connection = released.Values["ConnectionString"];
            var next = new ClickHouseDriverProvider(
                new ClickHouseClient(connection, clients, ClickHouseClientSourceFactory.HttpClientName),
                ClickHouseDriverProvider.DatabaseOf(connection),
                logger);
            var previous = _current;
            _current = next;
            _revision = released.Snapshot.Revision;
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
