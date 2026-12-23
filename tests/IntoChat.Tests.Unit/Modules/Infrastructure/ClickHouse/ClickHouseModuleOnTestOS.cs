using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace IntoChat.Modules.ClickHouse;

public sealed class ClickHouseModuleOnTestOS
{
    [Fact]
    public async Task HealthCheckSucceedsWhenClickHouseIntegrationIsUnconfigured()
    {
        var config = new ConfigurationBuilder().Build();
        var provider = new IntegrationClickHouseProvider(config, new StubHttpClientFactory(), global::Microsoft.Extensions.Logging.Abstractions.NullLogger<ClickHouseDriverProvider>.Instance);
        var ct = TestContext.Current.CancellationToken;

        var check = new ClickHouseHealthCheck(provider, config);
        var health = await check.CheckHealthAsync(new HealthCheckContext(), ct);
        Assert.Equal(HealthStatus.Healthy, health.Status);
    }

    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }
}
