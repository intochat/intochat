using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace IntoChat.OS.Modules.Infrastructure.Qdrant;

internal sealed class QdrantHealthCheck(QdrantStore store) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (!store.IsRemoteConfigured)
        {
            return HealthCheckResult.Healthy("Qdrant remote endpoint is not configured.");
        }

        var (reachable, detail) = await store.ProbeHealthAsync(cancellationToken).ConfigureAwait(false);
        return reachable
            ? HealthCheckResult.Healthy(detail)
            : HealthCheckResult.Degraded(detail);
    }
}
