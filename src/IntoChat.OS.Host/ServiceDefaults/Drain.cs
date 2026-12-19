using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace IntoChat.OS.Host.ServiceDefaults;

public sealed class Drain(IConfiguration configuration, IServiceProvider services, TimeProvider? timeProvider = null) : IHostedLifecycleService, IHealthCheck
{
    private volatile bool draining;
    private volatile bool drainedByRoll;

    public void Begin()
    {
        drainedByRoll = true;
        draining = true;
    }

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        => Task.FromResult(draining ? HealthCheckResult.Unhealthy("draining") : HealthCheckResult.Healthy());

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task StoppingAsync(CancellationToken cancellationToken)
    {
        if (configuration.GetValue<TimeSpan?>(HealthProbes.DrainDelayKey) is not { } delay || delay <= TimeSpan.Zero) { return; }
        draining = true;
        if (!drainedByRoll)
        {
            await TryWaitDelayAsync(delay, cancellationToken).ConfigureAwait(false);
        }
        if (services.GetService<IServer>() is { } server)
        {
            using var bounded = new CancellationTokenSource(HealthProbes.ServerStop);
            await server.StopAsync(bounded.Token).ConfigureAwait(false);
        }
    }

    private async Task TryWaitDelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        var clock = timeProvider ?? services.GetService<TimeProvider>() ?? TimeProvider.System;
        try { await Task.Delay(delay, clock, cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
    }

    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
