using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Connections;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Sqlite;

[GenerateSerializer, Alias("sqlite.connection-state")]
internal sealed record SqliteConnectionState : ConnectionState { }

[DigitalBrain.Neurons.Neuron(GrainType, State = "sqlite")]
internal sealed class SqliteNeuron(
    ISqliteProvider provider,
    IOptions<SqliteModuleOptions> options)
    : ConnectionNeuron<SqliteConnectionState>, ISqlite
{
    internal const string GrainType = "sqlite";

    public Task<SqliteQueryResult> Query(SqliteQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.MaxRows is < 1 or > SqliteQuery.MaxRowsLimit)
        {
            throw new SqliteQueryException($"maxRows must be between 1 and {SqliteQuery.MaxRowsLimit}.");
        }

        var parameters = query.Parameters ?? [];
        if (parameters.Length > SqliteQuery.MaxParameters)
        {
            throw new SqliteQueryException($"A query takes at most {SqliteQuery.MaxParameters} parameters.");
        }

        string sql;
        try { sql = SqliteQueryGuard.NormalizeReadOnly(query.Sql); }
        catch (ArgumentException error) { throw new SqliteQueryException(error.Message); }

        return WithConfig((config, ct) => provider.QueryAsync(config.DatabasePath, sql, query.MaxRows, parameters, ct));
    }

    public Task<SqliteExecuteResult> Execute(SqliteExecuteCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var parameters = command.Parameters ?? [];
        if (parameters.Length > SqliteExecuteCommand.MaxParameters)
        {
            throw new SqliteQueryException($"Execute takes at most {SqliteExecuteCommand.MaxParameters} parameters.");
        }

        string sql;
        try { sql = SqliteQueryGuard.NormalizeWrite(command.Sql); }
        catch (ArgumentException error) { throw new SqliteQueryException(error.Message); }

        return WithConfig((config, ct) =>
        {
            if (!config.AllowWrite)
            {
                throw new SqliteQueryException("Write operations are disabled on this read-only SQLite connection.");
            }

            return provider.ExecuteAsync(config.DatabasePath, sql, parameters, ct);
        });
    }

    public Task<SqliteSchema> ReadSchema(ReadSqliteSchema query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var table = string.IsNullOrWhiteSpace(query.Table) ? null : query.Table.Trim();
        if (table is not null && (table.Length > 255 || !table.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')))
        {
            throw new SqliteQueryException("table must be a plain table name.");
        }

        return WithConfig((config, ct) => provider.ReadSchemaAsync(config.DatabasePath, table, ct));
    }

    public Task<SqliteConnectionInfo> ReadConnection()
        => WithConfig((config, ct) => provider.PingAsync(config.DatabasePath, config.AllowWrite, ct));

    protected override async Task<ConnectionProbeResult> ProbeAsync(Credential credential, CancellationToken ct)
    {
        var config = ParseAndValidate(credential.Value);
        var ping = await provider.PingAsync(config.DatabasePath, config.AllowWrite, ct);
        return ping.Connected
            ? ConnectionProbeResult.Connected()
            : ConnectionProbeResult.Failing("The SQLite database could not be opened.");
    }

    private void RequireOwnBrain()
    {
        (string Brain, string Connector, string Connection) key;
        try { key = Key; }
        catch (ArgumentException) { throw new UnauthorizedAccessException("A canonical connection key is required."); }
        if (key.Connector != GrainType || key.Brain != BrainScope.CurrentId())
        {
            throw new UnauthorizedAccessException("The connection belongs to another brain.");
        }
    }

    private Task<T> WithConfig<T>(Func<SqliteConnectionConfig, CancellationToken, Task<T>> operation)
    {
        RequireOwnBrain();
        return UseCredentialAsync((credential, ct) =>
        {
            var config = ParseAndValidate(credential.Value);
            return operation(config, ct);
        }, CancellationToken.None);
    }

    private SqliteConnectionConfig ParseAndValidate(string credentialValue)
    {
        var raw = SqliteConnectionConfigParser.Parse(credentialValue);
        var allowedRoots = ResolveAllowedRoots();
        var canonicalPath = SqlitePathGuard.ValidateAndCanonicalize(raw.DatabasePath, allowedRoots);
        return raw with { DatabasePath = canonicalPath };
    }

    private List<string> ResolveAllowedRoots()
    {
        var roots = new List<string>();
        var opts = options.Value;
        var brainId = BrainScope.CurrentId();

        if (!string.IsNullOrWhiteSpace(opts.BrainStorageRoot))
        {
            roots.Add(Path.Combine(opts.BrainStorageRoot, brainId));
        }

        foreach (var root in opts.AllowedImportRoots)
        {
            if (!string.IsNullOrWhiteSpace(root))
            {
                roots.Add(root);
            }
        }

        return roots;
    }
}
