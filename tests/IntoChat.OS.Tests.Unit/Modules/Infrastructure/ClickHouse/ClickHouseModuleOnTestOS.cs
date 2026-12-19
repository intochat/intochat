using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Testing;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace IntoChat.OS.Modules.ClickHouse;

public sealed class ClickHouseModuleOnTestOS : ModuleOnTestOSFacts<ClickHouseModule>
{
    [Fact]
    public async Task InitializeAsyncAndHealthCheckSucceedWhenClickHouseIntegrationIsUnconfigured()
    {
        var integrations = new FakeClickHouseIntegrations(IntegrationStatus.Unconfigured);
        var provider = new IntegrationClickHouseProvider(integrations, new StubHttpClientFactory(), global::Microsoft.Extensions.Logging.Abstractions.NullLogger<ClickHouseDriverProvider>.Instance);
        var ct = TestContext.Current.CancellationToken;

        await provider.InitializeAsync(ct);

        var check = new ClickHouseHealthCheck(provider, integrations);
        var health = await check.CheckHealthAsync(new HealthCheckContext(), ct);
        Assert.Equal(HealthStatus.Healthy, health.Status);
    }

    [Fact]
    public async Task InitializeAsyncSkipsMaterializeAndHealthCheckDegradesWhenClickHouseIntegrationIsPartial()
    {
        var integrations = new FakeClickHouseIntegrations(IntegrationStatus.Partial);
        var provider = new IntegrationClickHouseProvider(integrations, new StubHttpClientFactory(), global::Microsoft.Extensions.Logging.Abstractions.NullLogger<ClickHouseDriverProvider>.Instance);
        var ct = TestContext.Current.CancellationToken;

        await provider.InitializeAsync(ct);

        var check = new ClickHouseHealthCheck(provider, integrations);
        var health = await check.CheckHealthAsync(new HealthCheckContext(), ct);
        Assert.Equal(HealthStatus.Degraded, health.Status);
    }

    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }

    private sealed class FakeClickHouseIntegrations(IntegrationStatus status) : IModuleIntegrations<ClickHouseModule>
    {
        public IIntegrationHandle Get(string integrationId) => new Handle(status);

        private sealed class Handle(IntegrationStatus status) : IIntegrationHandle
        {
            public string IntegrationId => "clickhouse";

            public Task<IntegrationSnapshot> ReadAsync(CancellationToken cancellationToken = default)
                => Task.FromResult(new IntegrationSnapshot { IntegrationId = "clickhouse", Status = status });

            public Task<string> ReadSecretAsync(string field, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<ReleasedIntegration> ReleaseAsync(CancellationToken cancellationToken = default)
                => Task.FromResult(new ReleasedIntegration
                {
                    Snapshot = new IntegrationSnapshot { IntegrationId = "clickhouse", Status = status },
                    Values = new Dictionary<string, string>(),
                });
        }
    }
}
