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
}
