using System.Text.RegularExpressions;
using IntoChat.OS.Contracts.Infra;
using IntoChat.OS.Host.Execution;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace IntoChat.OS.Kernel.Infra;

internal static partial class InfraDatabaseNames
{
    [GeneratedRegex("^[a-zA-Z][a-zA-Z0-9_-]{0,62}$")]
    private static partial Regex ValidNamePattern();

    public static string Normalize(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var trimmed = name.Trim().ToLowerInvariant();
        if (!ValidNamePattern().IsMatch(trimmed))
        {
            throw new ArgumentException(
                $"Invalid database name '{name}'. Use letters, digits, underscores, or hyphens starting with a letter.",
                nameof(name));
        }

        return trimmed;
    }
}

public sealed class LocalSqliteInfraProvider(IConfiguration configuration)
{
    public DatabaseEngine Engine => DatabaseEngine.Sqlite;

    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(true);
    }

    public Task<DatabaseResult> CreateDatabaseAsync(string name, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var dbName = InfraDatabaseNames.Normalize(name);
        var home = configuration["IntoChatOS:Home"]
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");
        var dataDir = Path.Combine(home, "data");
        _ = Directory.CreateDirectory(dataDir);

        var dbPath = Path.Combine(dataDir, $"{dbName}.db");
        if (!File.Exists(dbPath))
        {
            using var _ = File.Create(dbPath);
        }

        return Task.FromResult(new DatabaseResult(
            Succeeded: true,
            Engine: DatabaseEngine.Sqlite,
            ConnectionString: $"Data Source={dbPath}"));
    }
}

public sealed partial class DockerInfraProvider(ILogger<DockerInfraProvider> logger)
{
    private const string ContainerName = "intochat-postgres";
    private const string DefaultUser = "postgres";

    private readonly ILogger _logger = logger;

    public DatabaseEngine Engine => DatabaseEngine.Postgres;

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        var (exitCode, _) = await RunDockerAsync(["info", "--format", "{{.ServerVersion}}"], cancellationToken);
        return exitCode == 0;
    }

    public async Task<DatabaseResult> CreateDatabaseAsync(string name, CancellationToken cancellationToken = default)
    {
        var dbName = InfraDatabaseNames.Normalize(name);
        if (!await IsAvailableAsync(cancellationToken))
        {
            return new DatabaseResult(false, DatabaseEngine.Postgres, null, "Docker is not available on this machine.");
        }

        var ensured = await EnsurePostgresContainerAsync(cancellationToken);
        if (ensured is not null)
        {
            return ensured;
        }

        var (createExit, createOut) = await RunDockerAsync(
            ["exec", ContainerName, "psql", "-U", DefaultUser, "-c", $"CREATE DATABASE \"{dbName}\";"],
            cancellationToken);
        if (createExit != 0 && !createOut.Contains("already exists", StringComparison.OrdinalIgnoreCase))
        {
            return new DatabaseResult(false, DatabaseEngine.Postgres, null, $"Failed to create Postgres database '{dbName}': {createOut}");
        }

        return new DatabaseResult(true, DatabaseEngine.Postgres, $"Host=127.0.0.1;Port=5432;Database={dbName};Username={DefaultUser}");
    }

    private async Task<DatabaseResult?> EnsurePostgresContainerAsync(CancellationToken cancellationToken)
    {
        var (inspectExit, inspectOut) = await RunDockerAsync(["inspect", "-f", "{{.State.Running}}", ContainerName], cancellationToken);
        if (inspectExit != 0)
        {
            string[] args =
            [
                "run", "-d", "--name", ContainerName, "-e", "POSTGRES_HOST_AUTH_METHOD=trust",
                "-p", "127.0.0.1:5432:5432", "-v", "intochat-pgdata:/var/lib/postgresql/data", "postgres:17-alpine"
            ];
            var (runExit, runOut) = await RunDockerAsync(args, cancellationToken);
            return runExit != 0 ? new DatabaseResult(false, DatabaseEngine.Postgres, null, $"Failed to start Postgres container: {runOut}") : null;
        }

        if (!string.Equals(inspectOut.Trim(), "true", StringComparison.OrdinalIgnoreCase))
        {
            var (startExit, startOut) = await RunDockerAsync(["start", ContainerName], cancellationToken);
            return startExit != 0 ? new DatabaseResult(false, DatabaseEngine.Postgres, null, $"Failed to resume Postgres container: {startOut}") : null;
        }

        return null;
    }

    private async Task<(int ExitCode, string Output)> RunDockerAsync(string[] args, CancellationToken ct)
    {
        try
        {
            var result = await HostProcess.RunAsync(new HostProcessRequest("docker", args), ct, _logger).ConfigureAwait(false);
            var combined = string.IsNullOrWhiteSpace(result.Error) ? result.Output : $"{result.Output}\n{result.Error}".Trim();
            return (result.ExitCode, combined);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Docker infrastructure probe failed.");
            return (-1, ex.Message);
        }
    }
}

public sealed partial class AspireInfraProvider(
    IConfiguration configuration,
    DockerInfraProvider dockerFallback,
    ILogger<AspireInfraProvider> logger)
{
    [GeneratedRegex("^[a-z0-9_]+$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeDatabaseNamePattern();

    private readonly ILogger _logger = logger;

    public DatabaseEngine Engine => DatabaseEngine.Postgres;

    public bool IsActive =>
        string.Equals(configuration["IntoChatOS:Infra:AspireControl"], "true", StringComparison.OrdinalIgnoreCase) ||
        !string.IsNullOrWhiteSpace(configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        var connectionString = configuration.GetConnectionString("postgres");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return false;
        }

        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogWarning("Aspire Postgres probe failed: {ExceptionType}", error.GetType().Name);
            return false;
        }
    }

    public async Task<DatabaseResult> CreateDatabaseAsync(string name, CancellationToken cancellationToken = default)
    {
        var dbName = InfraDatabaseNames.Normalize(name);
        var configured = configuration.GetConnectionString("postgres");
        if (string.IsNullOrWhiteSpace(configured))
        {
            return await dockerFallback.CreateDatabaseAsync(dbName, cancellationToken).ConfigureAwait(false);
        }

        if (!SafeDatabaseNamePattern().IsMatch(dbName))
        {
            return new DatabaseResult(false, DatabaseEngine.Postgres, null, $"Database name '{dbName}' must contain only lowercase letters, digits, and underscores.");
        }

        return await CreatePostgresDatabaseAsync(configured, dbName, cancellationToken).ConfigureAwait(false);
    }

    private async Task<DatabaseResult> CreatePostgresDatabaseAsync(string configured, string dbName, CancellationToken cancellationToken)
    {
        try
        {
            await EnsurePostgresDatabaseExistsAsync(configured, dbName, cancellationToken).ConfigureAwait(false);
            var target = new NpgsqlConnectionStringBuilder(configured) { Database = dbName };
            return new DatabaseResult(true, DatabaseEngine.Postgres, target.ConnectionString);
        }
        catch (PostgresException error)
        {
            return new DatabaseResult(false, DatabaseEngine.Postgres, null, $"Failed to create Postgres database '{dbName}': {error.SqlState} {error.MessageText}");
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogWarning("Aspire Postgres create failed: {ExceptionType}", error.GetType().Name);
            return new DatabaseResult(false, DatabaseEngine.Postgres, null, $"Failed to create Postgres database '{dbName}': {error.GetType().Name}.");
        }
    }

    private static async Task EnsurePostgresDatabaseExistsAsync(string configured, string dbName, CancellationToken cancellationToken)
    {
        var maintenance = new NpgsqlConnectionStringBuilder(configured) { Database = "postgres" };
        await using var connection = new NpgsqlConnection(maintenance.ConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var create = new NpgsqlCommand($"CREATE DATABASE \"{dbName}\"", connection);
        try
        {
            _ = await create.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException error) when (error.SqlState == "42P04")
        {
            _ = error;
        }
    }
}
