using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;

namespace Microsoft.Software.Orleans.Boot;

public interface ISiloPingGrain : IGrainWithIntegerKey
{
    ValueTask PingAsync();
}

[StatelessWorker, GrainType("sys.silo-ping")]
internal sealed class SiloPingGrain : Grain, ISiloPingGrain
{
    public ValueTask PingAsync() => ValueTask.CompletedTask;
}

internal sealed class OrleansSiloHealthCheck(IGrainFactory grains, CallerAuthority? edge = null) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            using var scope = edge?.EnterKernel(BrainId.Kernel);
            await grains.GetGrain<ISiloPingGrain>(0).PingAsync().AsTask().WaitAsync(cancellationToken);
            return HealthCheckResult.Healthy("Orleans silo grain dispatcher is responsive.");
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy("Orleans silo grain dispatcher failed health probe.", error);
        }
    }
}
