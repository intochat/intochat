using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using IntoChat.OS.Modules.ClickHouse.Query;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace IntoChat.OS.Modules.ClickHouse;

internal sealed class ClickHouseHealthCheck(IClickHouseProvider provider, IModuleIntegrations<ClickHouseModule>? integrations = null) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (integrations is not null)
        {
            var snapshot = await integrations.Get("clickhouse").ReadAsync(cancellationToken).ConfigureAwait(false);
            if (snapshot.Status == IntegrationStatus.Unconfigured)
            {
                return HealthCheckResult.Healthy("ClickHouse integration is not configured.");
            }
            if (snapshot.Status != IntegrationStatus.Ready)
            {
                return HealthCheckResult.Degraded("ClickHouse integration is partially configured.");
            }
        }

        try
        {
            var connection = await provider.PingAsync(cancellationToken).ConfigureAwait(false);
            return connection.Connected
                ? HealthCheckResult.Healthy($"ClickHouse {connection.ServerVersion} serves database '{connection.Database}'.")
                : HealthCheckResult.Unhealthy($"ClickHouse database '{connection.Database}' is unreachable.");
        }
        catch (Exception error) when (error is ClickHouseUnavailableException or InvalidOperationException)
        {
            return HealthCheckResult.Degraded("ClickHouse is unreachable.");
        }
    }
}
