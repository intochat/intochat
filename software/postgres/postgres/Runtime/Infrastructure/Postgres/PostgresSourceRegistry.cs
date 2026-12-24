using System.Collections.Concurrent;
using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Modules.Postgres.Tables;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Npgsql;

namespace IntoChat.Modules.Postgres;

internal static class PostgresExceptionClassifier
{
    public static Exception Classify(Exception exception, string? customUnavailableMessage = null)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception switch
        {
            PostgresUnavailableException or PostgresQueryException => exception,
            PostgresException pgEx => ClassifyPostgresException(pgEx, customUnavailableMessage),
            NpgsqlException => new PostgresUnavailableException(customUnavailableMessage ?? "Postgres is unreachable or the database connection failed."),
            _ => exception,
        };
    }

    public static Exception ClassifyPostgresException(PostgresException error, string? customUnavailableMessage = null)
    {
        ArgumentNullException.ThrowIfNull(error);
        return IsUnavailableSqlState(error.SqlState)
            ? new PostgresUnavailableException(customUnavailableMessage ?? "This table's database is unreachable or refused the connection.")
            : new PostgresQueryException($"PostgreSQL refused the query (SQLSTATE {error.SqlState}).");
    }

    public static bool IsUnavailableSqlState(string? sqlState) => !string.IsNullOrEmpty(sqlState) && (
        sqlState.StartsWith("08", StringComparison.Ordinal)
        || sqlState.StartsWith("28", StringComparison.Ordinal)
        || sqlState == "3D000"
        || sqlState.StartsWith("57P0", StringComparison.Ordinal)
        || sqlState == "53300");
}

internal sealed class BrainDatabases(IConfiguration configuration, Func<string, string, CancellationToken, Task>? createDatabase = null)
{
    private readonly ConcurrentDictionary<string, string> _ensured = new(StringComparer.Ordinal);

    public static string DatabaseName(string brainId) => PostgresModuleOptions.DeriveDatabaseName(brainId);

    public async Task<string> Ensure(string brainId, CancellationToken ct)
    {
        var database = DatabaseName(brainId);
        if (_ensured.ContainsKey(database)) { return database; }
        var admin = configuration.IntegrationValue("postgres", "AdminConnection")
            ?? throw new InvalidOperationException("AdminConnection is required when Postgres isolation is DatabasePerBrain.");
        await (createDatabase ?? CreateDatabaseAsync)(admin, database, ct).ConfigureAwait(false);
        _ensured[database] = database;
        return database;
    }

    private static async Task CreateDatabaseAsync(string adminConnection, string database, CancellationToken ct)
    {
        try
        {
            await using var source = PostgresConnectionSettings.BuildDataSource(
                PostgresConnectionSettings.Parse(adminConnection).ConnectionString,
                "intochat.postgres.admin");
            await using var connection = await source.OpenConnectionAsync(ct).ConfigureAwait(false);
            await using (var exists = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = $1", connection))
            {
                exists.Parameters.AddWithValue(database);
                if (await exists.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null) { return; }
            }
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{database}\"", connection);
            try { await create.ExecuteNonQueryAsync(ct).ConfigureAwait(false); }
            catch (PostgresException error) when (error.SqlState == "42P04") { return; }
        }
        catch (PostgresException) { throw; }
        catch (NpgsqlException) { throw new PostgresUnavailableException("Postgres is unreachable or the database connection failed."); }
    }
}

internal sealed class PostgresSourceRegistry(IConfiguration configuration, IOptions<PostgresModuleOptions> options) : IAsyncDisposable
{
    private readonly ConcurrentDictionary<(string ConnectionKey, TablePlacement Placement), NpgsqlDataSource> _sources = new();
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<NpgsqlDataSource> Get(TablePlacement placement, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(placement);
        if (placement.Kind == TablePlacementKind.Connection || (placement.Kind == TablePlacementKind.BrainDatabase && string.IsNullOrEmpty(placement.Name)))
        {
            throw new ArgumentException("The deployment's Postgres sources serve only Shared and BrainDatabase placements.", nameof(placement));
        }
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var platformRaw = configuration.IntegrationValue("postgres", "ConnectionString") ?? configuration.GetConnectionString("postgres");
            if (string.IsNullOrWhiteSpace(platformRaw)) { throw new PostgresUnavailableException("The Postgres integration is unavailable."); }
            var perBrain = options.Value.Isolation == PostgresIsolation.DatabasePerBrain;
            var needAdmin = perBrain || placement.Kind == TablePlacementKind.BrainDatabase;
            var adminRaw = needAdmin ? configuration.IntegrationValue("postgres", "AdminConnection") : null;
            if (perBrain && string.IsNullOrWhiteSpace(adminRaw)) { throw new InvalidOperationException("AdminConnection is required when Postgres isolation is DatabasePerBrain."); }

            var raw = placement.Kind == TablePlacementKind.Shared ? platformRaw : adminRaw;
            if (string.IsNullOrWhiteSpace(raw)) { throw new PostgresUnavailableException("This table's database is not reachable from this deployment."); }

            var connection = new NpgsqlConnectionStringBuilder(PostgresConnectionSettings.Parse(raw).ConnectionString);
            if (placement.Kind == TablePlacementKind.BrainDatabase) { connection.Database = placement.Name; }
            var poolName = placement.Kind == TablePlacementKind.Shared ? "intochat.postgres.shared" : $"intochat.postgres.brain.{placement.Name}";
            return _sources.GetOrAdd((connection.ConnectionString, placement), _ => PostgresConnectionSettings.BuildDataSource(connection.ConnectionString, poolName));
        }
        catch (Exception ex) when (ex is not PostgresUnavailableException and not ArgumentException and not InvalidOperationException)
        {
            throw PostgresExceptionClassifier.Classify(ex, "The Postgres integration is unavailable.");
        }
        finally { _gate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var source in _sources.Values) { await source.DisposeAsync().ConfigureAwait(false); }
        _gate.Dispose();
    }
}
