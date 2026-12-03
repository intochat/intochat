using System.Diagnostics;
using System.Text.RegularExpressions;
using IntoChat.OS.Contracts.Infra;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Kernel.Infra;

public interface IInfraProvider
{
    DatabaseEngine Engine { get; }
    Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default);
    Task<DatabaseResult> CreateDatabaseAsync(string name, CancellationToken cancellationToken = default);
}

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

public sealed class LocalSqliteInfraProvider(IConfiguration configuration) : IInfraProvider
{
    public DatabaseEngine Engine => DatabaseEngine.Sqlite;

    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(true);

    public Task<DatabaseResult> CreateDatabaseAsync(string name, CancellationToken cancellationToken = default)
    {
        var dbName = InfraDatabaseNames.Normalize(name);
        var home = configuration["IntoChatOS:Home"]
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");
        var dataDir = Path.Combine(home, "data");
        Directory.CreateDirectory(dataDir);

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

public sealed class DockerInfraProvider : IInfraProvider
{
    private const string ContainerName = "intochat-postgres";
    private const string DefaultUser = "postgres";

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

        // Ensure persistent intochat-postgres container is running.
        var (inspectExit, inspectOut) = await RunDockerAsync(
            ["inspect", "-f", "{{.State.Running}}", ContainerName], cancellationToken);

        if (inspectExit != 0)
        {
            var (runExit, runOut) = await RunDockerAsync(
                [
                    "run", "-d",
                    "--name", ContainerName,
                    "-e", "POSTGRES_HOST_AUTH_METHOD=trust",
                    "-p", "127.0.0.1:5432:5432",
                    "-v", "intochat-pgdata:/var/lib/postgresql/data",
                    "postgres:17-alpine"
                ],
                cancellationToken);

            if (runExit != 0)
            {
                return new DatabaseResult(false, DatabaseEngine.Postgres, null, $"Failed to start Postgres container: {runOut}");
            }
        }
        else if (!string.Equals(inspectOut.Trim(), "true", StringComparison.OrdinalIgnoreCase))
        {
            var (startExit, startOut) = await RunDockerAsync(["start", ContainerName], cancellationToken);
            if (startExit != 0)
            {
                return new DatabaseResult(false, DatabaseEngine.Postgres, null, $"Failed to resume Postgres container: {startOut}");
            }
        }

        var (createExit, createOut) = await RunDockerAsync(
            ["exec", ContainerName, "psql", "-U", DefaultUser, "-c", $"CREATE DATABASE \"{dbName}\";"],
            cancellationToken);

        if (createExit != 0 && !createOut.Contains("already exists", StringComparison.OrdinalIgnoreCase))
        {
            return new DatabaseResult(false, DatabaseEngine.Postgres, null, $"Failed to create Postgres database '{dbName}': {createOut}");
        }

        return new DatabaseResult(
            Succeeded: true,
            Engine: DatabaseEngine.Postgres,
            ConnectionString: $"Host=127.0.0.1;Port=5432;Database={dbName};Username={DefaultUser}");
    }

    private static async Task<(int ExitCode, string Output)> RunDockerAsync(string[] args, CancellationToken ct)
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo("docker")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                }
            };
            foreach (var arg in args)
            {
                process.StartInfo.ArgumentList.Add(arg);
            }

            if (!process.Start())
            {
                return (-1, "Unable to start docker process.");
            }

            var stdout = await process.StandardOutput.ReadToEndAsync(ct);
            var stderr = await process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            return (process.ExitCode, string.IsNullOrWhiteSpace(stderr) ? stdout : $"{stdout}\n{stderr}".Trim());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (-1, ex.Message);
        }
    }
}

public sealed class AspireInfraProvider(IConfiguration configuration, DockerInfraProvider dockerFallback) : IInfraProvider
{
    public DatabaseEngine Engine => DatabaseEngine.Postgres;

    public bool IsActive =>
        string.Equals(configuration["IntoChatOS:Infra:AspireControl"], "true", StringComparison.OrdinalIgnoreCase) ||
        !string.IsNullOrWhiteSpace(configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);

    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(IsActive);

    public Task<DatabaseResult> CreateDatabaseAsync(string name, CancellationToken cancellationToken = default)
    {
        var dbName = InfraDatabaseNames.Normalize(name);
        var existing = configuration.GetConnectionString("postgres");
        if (!string.IsNullOrWhiteSpace(existing))
        {
            return Task.FromResult(new DatabaseResult(
                Succeeded: true,
                Engine: DatabaseEngine.Postgres,
                ConnectionString: $"{existing};Database={dbName}"));
        }

        return dockerFallback.CreateDatabaseAsync(dbName, cancellationToken);
    }
}
