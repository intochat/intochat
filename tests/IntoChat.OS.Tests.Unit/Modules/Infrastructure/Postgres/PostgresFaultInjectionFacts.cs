using DigitalBrain.Capabilities.Connections.Integrations;
using IntoChat.OS.Modules.Postgres.Tables;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Npgsql;

namespace IntoChat.OS.Modules.Postgres;

public sealed class PostgresFaultInjectionFacts
{
    [Fact]
    public void ClassifierTranslatesUnavailableAndQuerySqlStates()
    {
        string[] unavailable = ["08000", "08003", "08006", "08001", "08004", "08007", "28000", "28P01", "3D000", "57P01", "57P02", "57P03", "53300"];
        foreach (var sqlState in unavailable)
        {
            Assert.IsType<PostgresUnavailableException>(PostgresExceptionClassifier.Classify(new PostgresException("test error", "FATAL", "FATAL", sqlState)));
        }

        string[] queryErrors = ["23505", "42P01", "42601", "22001"];
        foreach (var sqlState in queryErrors)
        {
            Assert.IsType<PostgresQueryException>(PostgresExceptionClassifier.Classify(new PostgresException("query error", "ERROR", "ERROR", sqlState)));
        }

        Assert.IsType<PostgresUnavailableException>(PostgresExceptionClassifier.Classify(new NpgsqlException("Socket connection reset")));
    }

    [Fact]
    public async Task HealthCheckReturnsDegradedWhenPingFails()
    {
        var mockProvider = new FaultyPostgresProvider(connected: false);
        var healthCheck = new PostgresHosting.PostgresHealthCheck(mockProvider);

        var result = await healthCheck.CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

        Assert.Equal(HealthStatus.Degraded, result.Status);
        Assert.Equal("Postgres is unreachable.", result.Description);
    }

    [Fact]
    public async Task HealthCheckReturnsHealthyWhenPingSucceeds()
    {
        var mockProvider = new FaultyPostgresProvider(connected: true);
        var healthCheck = new PostgresHosting.PostgresHealthCheck(mockProvider);

        var result = await healthCheck.CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

        Assert.Equal(HealthStatus.Healthy, result.Status);
        Assert.Equal("Postgres is reachable.", result.Description);
    }

    [Fact]
    public async Task HealthCheckReturnsHealthyWithoutPingingWhenIntegrationIsUnconfigured()
    {
        var integrations = new FakeIntegrations(IntegrationStatus.Unconfigured);
        var options = Options.Create(new PostgresModuleOptions { ConnectionName = "postgres" });
        await using var registry = new PostgresSourceRegistry(integrations, options);
        var provider = new IntegrationPostgresProvider(registry);
        var healthCheck = new PostgresHosting.PostgresHealthCheck(provider, integrations);

        var result = await healthCheck.CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Fact]
    public async Task HealthCheckReturnsDegradedWithoutThrowingWhenIntegrationIsPartial()
    {
        var integrations = new FakeIntegrations(IntegrationStatus.Partial);
        var options = Options.Create(new PostgresModuleOptions { ConnectionName = "postgres" });
        await using var registry = new PostgresSourceRegistry(integrations, options);
        var provider = new IntegrationPostgresProvider(registry);
        var healthCheck = new PostgresHosting.PostgresHealthCheck(provider, integrations);

        var result = await healthCheck.CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

        Assert.Equal(HealthStatus.Degraded, result.Status);
    }

    [Fact]
    public void RegistryDoesNotThrowOnConstructionWhenUnconfigured()
    {
        var integrations = new FakeIntegrations(IntegrationStatus.Unconfigured);
        var options = Options.Create(new PostgresModuleOptions { ConnectionName = "postgres" });

        // Instantiation must never throw even if unconfigured or unreachable
        var registry = new PostgresSourceRegistry(integrations, options);
        Assert.NotNull(registry);
    }

    [Fact]
    public async Task RegistryThrowsPostgresUnavailableExceptionOnFirstAccessWhenUnconfigured()
    {
        var integrations = new FakeIntegrations(IntegrationStatus.Unconfigured);
        var options = Options.Create(new PostgresModuleOptions { ConnectionName = "postgres" });
        var registry = new PostgresSourceRegistry(integrations, options);

        var ex = await Assert.ThrowsAsync<PostgresUnavailableException>(() => registry.Get(TablePlacement.Shared, TestContext.Current.CancellationToken));
        Assert.Contains("unavailable", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RegistryThrowsPostgresUnavailableExceptionWhenHandleReadThrowsNpgsqlException()
    {
        var integrations = new FaultyIntegrations(new NpgsqlException("Connection refused"));
        var options = Options.Create(new PostgresModuleOptions { ConnectionName = "postgres" });
        var registry = new PostgresSourceRegistry(integrations, options);

        var ex = await Assert.ThrowsAsync<PostgresUnavailableException>(() => registry.Get(TablePlacement.Shared, TestContext.Current.CancellationToken));
        Assert.Contains("unavailable", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RegistryDisposesSourcesOfASupersededRevision()
    {
        var integrations = new RotatingIntegrations();
        var registry = new PostgresSourceRegistry(integrations, Options.Create(new PostgresModuleOptions { ConnectionName = "postgres" }));
        var ct = TestContext.Current.CancellationToken;

        var first = await registry.Get(TablePlacement.Shared, ct);
        integrations.Revision = 2;
        var second = await registry.Get(TablePlacement.Shared, ct);

        Assert.NotSame(first, second);
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await first.OpenConnectionAsync(ct));
        await registry.DisposeAsync();
    }

    private sealed class FaultyPostgresProvider(bool connected) : IPostgresProvider
    {
        public Task<PostgresQueryResult> QueryAsync(string sql, int maxRows, IReadOnlyList<PostgresParameter> parameters, CancellationToken cancellationToken)
            => throw new NotImplementedException();

        public Task<PostgresSchema> ReadSchemaAsync(string? table, CancellationToken cancellationToken)
            => throw new NotImplementedException();

        public Task<PostgresConnection> PingAsync(CancellationToken cancellationToken)
            => Task.FromResult(new PostgresConnection(connected, "test_db", "16.0", "postgres"));
    }

    private sealed class FakeIntegrations(IntegrationStatus status) : IModuleIntegrations<PostgresModule>
    {
        public IIntegrationHandle Get(string integrationId) => new FakeHandle(status);

        private sealed class FakeHandle(IntegrationStatus status) : IIntegrationHandle
        {
            public string IntegrationId => "postgres";

            public Task<IntegrationSnapshot> ReadAsync(CancellationToken cancellationToken = default)
                => Task.FromResult(new IntegrationSnapshot { IntegrationId = "postgres", Status = status });

            public Task<string> ReadSecretAsync(string field, CancellationToken cancellationToken = default)
                => throw new NotImplementedException();

            public Task<ReleasedIntegration> ReleaseAsync(CancellationToken cancellationToken = default)
                => Task.FromResult(new ReleasedIntegration
                {
                    Snapshot = new IntegrationSnapshot { IntegrationId = "postgres", Status = status },
                    Values = new Dictionary<string, string>()
                });
        }
    }

    private sealed class RotatingIntegrations : IModuleIntegrations<PostgresModule>
    {
        public long Revision { get; set; } = 1;

        public IIntegrationHandle Get(string integrationId) => new Handle(this);

        private sealed class Handle(RotatingIntegrations owner) : IIntegrationHandle
        {
            public string IntegrationId => "postgres";

            private IntegrationSnapshot Snapshot => new() { IntegrationId = "postgres", Status = IntegrationStatus.Ready, Revision = owner.Revision };

            public Task<IntegrationSnapshot> ReadAsync(CancellationToken cancellationToken = default)
                => Task.FromResult(Snapshot);

            public Task<string> ReadSecretAsync(string field, CancellationToken cancellationToken = default)
                => throw new NotImplementedException();

            public Task<ReleasedIntegration> ReleaseAsync(CancellationToken cancellationToken = default)
                => Task.FromResult(new ReleasedIntegration
                {
                    Snapshot = Snapshot,
                    Values = new() { ["ConnectionString"] = $"Host=localhost;Database=r{owner.Revision};Username=u;Password=p" },
                });
        }
    }

    private sealed class FaultyIntegrations(Exception ex) : IModuleIntegrations<PostgresModule>
    {
        public IIntegrationHandle Get(string integrationId) => new FaultyHandle(ex);

        private sealed class FaultyHandle(Exception ex) : IIntegrationHandle
        {
            public string IntegrationId => "postgres";

            public Task<IntegrationSnapshot> ReadAsync(CancellationToken cancellationToken = default)
                => Task.FromException<IntegrationSnapshot>(ex);

            public Task<string> ReadSecretAsync(string field, CancellationToken cancellationToken = default)
                => Task.FromException<string>(ex);

            public Task<ReleasedIntegration> ReleaseAsync(CancellationToken cancellationToken = default)
                => Task.FromException<ReleasedIntegration>(ex);
        }
    }
}
