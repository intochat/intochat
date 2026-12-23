using Microsoft.Extensions.Diagnostics.HealthChecks;
using Orleans.Concurrency;

namespace IntoChat.Kernel.Platform;

public interface ISiloPingGrain : IGrainWithIntegerKey
{
    ValueTask PingAsync();
}

[StatelessWorker]
internal sealed class SiloPingGrain : Grain, ISiloPingGrain
{
    public ValueTask PingAsync() => ValueTask.CompletedTask;
}

internal sealed class OrleansSiloHealthCheck(IGrainFactory grains) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await grains.GetGrain<ISiloPingGrain>(0).PingAsync().AsTask().WaitAsync(cancellationToken);
            return HealthCheckResult.Healthy("Orleans silo grain dispatcher is responsive.");
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy("Orleans silo grain dispatcher failed health probe.", error);
        }
    }
}
