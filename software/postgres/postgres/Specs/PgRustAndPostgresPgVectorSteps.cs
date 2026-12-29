using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Postgres.Software.Postgres.Contracts;
using Postgres.Software.Postgres.Internal;
using Reqnroll;
using Xunit;

namespace Postgres.Software.Postgres.Specs;

[Binding]
public sealed class PgRustAndPostgresPgVectorSteps
{
    private string? _resolvedEngine;
    private string? _resolvedDataDir;
    private bool _needsInitDbEmpty;
    private bool _needsInitDbInitialized;
    private bool _needsInitDbPgRust;
    private string[] _initDbArgs = [];
    private bool _canConfigure;
    private bool _isRunning;

    [When("PostgresModuleOptions resolves the default engine for the current OS")]
    public void WhenResolvesDefaultEngine()
        => _resolvedEngine = PostgresModuleOptions.DefaultEngineForCurrentOs();

    [Then("the resolved engine matches the OS contract")]
    public void ThenEngineMatchesOsContract()
    {
        var expected = OperatingSystem.IsWindows()
            ? PostgresModuleOptions.EnginePostgres18
            : PostgresModuleOptions.EnginePgRust;
        Assert.Equal(expected, _resolvedEngine);
    }

    [When("PostgresOrleansStorageProvider evaluates a configuration with a Postgres connection string")]
    public void WhenEvaluatesWithConnectionString()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IntoChatOS:Software:postgres:postgres:ConnectionString"] = "Host=127.0.0.1;Port=5432;Database=intochat;Username=postgres;Password=postgres",
            })
            .Build();
        _canConfigure = new PostgresOrleansStorageProvider().CanConfigure(config);
    }

    [Then("PostgresOrleansStorageProvider reports CanConfigure true")]
    public void ThenCanConfigureTrue()
        => Assert.True(_canConfigure);

    [When("PostgresOrleansStorageProvider evaluates a configuration with UseInMemory enabled")]
    public void WhenEvaluatesWithUseInMemory()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IntoChatOS:Storage:UseInMemory"] = "true",
                ["IntoChatOS:Software:postgres:postgres:ConnectionString"] = "Host=127.0.0.1;Port=5432;Database=intochat;Username=postgres;Password=postgres",
            })
            .Build();
        _canConfigure = new PostgresOrleansStorageProvider().CanConfigure(config);
    }

    [Then("PostgresOrleansStorageProvider reports CanConfigure false")]
    public void ThenCanConfigureFalse()
        => Assert.False(_canConfigure);

    [When("LocalPostgresHost starts with AutoStartLocalSidecar disabled")]
    public async Task WhenLocalPostgresHostStartsDisabled()
    {
        var opts = Options.Create(new PostgresModuleOptions { AutoStartLocalSidecar = false });
        await using var host = new LocalPostgresHost(opts, NullLogger<LocalPostgresHost>.Instance, TimeProvider.System);
        await host.StartAsync(CancellationToken.None);
        _isRunning = host.IsRunning;
        await host.StopAsync(CancellationToken.None);
    }

    [Then("LocalPostgresHost is not running a child process")]
    public void ThenLocalPostgresHostNotRunning()
        => Assert.False(_isRunning);

    [When("LocalPostgresHost resolves the default data directory for the current OS engine")]
    public void WhenLocalPostgresHostResolvesDefaultDataDir()
    {
        _resolvedEngine = PostgresModuleOptions.DefaultEngineForCurrentOs();
        _resolvedDataDir = LocalPostgresHost.ResolveDefaultDataDirectory(_resolvedEngine);
    }

    [Then("the resolved data directory is outside the system Temp path and ends with pgdata and engine")]
    public void ThenResolvedDataDirIsPersistent()
    {
        Assert.False(string.IsNullOrWhiteSpace(_resolvedDataDir));
        var tempRoot = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var fullDataDir = Path.GetFullPath(_resolvedDataDir!);
        Assert.False(
            fullDataDir.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase),
            $"Expected persistent pgdata path outside Temp ('{tempRoot}'), got '{fullDataDir}'.");
        Assert.EndsWith(
            Path.Combine("pgdata", _resolvedEngine!),
            fullDataDir,
            StringComparison.OrdinalIgnoreCase);
    }

    [When("LocalPostgresHost evaluates initdb requirements on an empty directory and an initialized directory")]
    public void WhenEvaluatesInitDbRequirements()
    {
        var tempDir = Directory.CreateTempSubdirectory("intochat-pg-initdb-test-").FullName;
        try
        {
            _needsInitDbEmpty = LocalPostgresHost.NeedsInitDb(PostgresModuleOptions.EnginePostgres18, tempDir);
            _needsInitDbPgRust = LocalPostgresHost.NeedsInitDb(PostgresModuleOptions.EnginePgRust, tempDir);
            _initDbArgs = LocalPostgresHost.BuildInitDbArguments(tempDir);

            File.WriteAllText(Path.Combine(tempDir, "PG_VERSION"), "18\n");
            _needsInitDbInitialized = LocalPostgresHost.NeedsInitDb(PostgresModuleOptions.EnginePostgres18, tempDir);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Then("initdb is required when PG_VERSION is missing, skipped when PG_VERSION exists, and uses UTF8 trust arguments")]
    public void ThenInitDbGuardAndArgumentsWork()
    {
        Assert.True(_needsInitDbEmpty);
        Assert.False(_needsInitDbInitialized);
        Assert.False(_needsInitDbPgRust);
        Assert.Contains("-D", _initDbArgs);
        Assert.Contains("-U", _initDbArgs);
        Assert.Contains("postgres", _initDbArgs);
        Assert.Contains("--auth=trust", _initDbArgs);
        Assert.Contains("--encoding=UTF8", _initDbArgs);
    }
}
