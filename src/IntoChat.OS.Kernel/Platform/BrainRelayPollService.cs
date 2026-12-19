using DigitalBrain.Invocation;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Kernel.Platform;

public sealed class BrainRelayPollService(
    IOptions<BrainRelayOptions> options,
    KernelBrainRelayClientProvider clientProvider,
    BrainEnvelopeReceiver receiver,
    TimeProvider timeProvider,
    ILogger<BrainRelayPollService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var opts = options.Value;
        if ((opts.EnablePollLoopExplicitlyConfigured && !opts.EnablePollLoop)
            || (!opts.EnablePollLoop && !clientProvider.CanWatchDynamicEnrollment))
        {
            return;
        }

        var watchInterval = opts.EnrollmentWatchInterval > TimeSpan.Zero ? opts.EnrollmentWatchInterval : TimeSpan.FromSeconds(5);
        while (!stoppingToken.IsCancellationRequested)
        {
            if (!await RunIterationAsync(opts, watchInterval, stoppingToken).ConfigureAwait(false))
            {
                break;
            }
        }
    }

    private async Task<bool> RunIterationAsync(BrainRelayOptions opts, TimeSpan watchInterval, CancellationToken stoppingToken)
    {
        var client = clientProvider.TryGetClient();
        if (client is null)
        {
            return clientProvider.CanWatchDynamicEnrollment && await DelaySafeAsync(watchInterval, stoppingToken).ConfigureAwait(false);
        }

        try
        {
            var task = opts.PreferWebSocket
                ? client.RunStreamLoopAsync(receiver, stoppingToken)
                : client.RunPollLoopAsync(receiver, stoppingToken);
            await task.ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception error)
        {
            logger.LogWarning(error, "Brain relay receiver loop encountered an error; backing off before retry.");
            return await DelaySafeAsync(TimeSpan.FromSeconds(5), stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task<bool> DelaySafeAsync(TimeSpan delay, CancellationToken stoppingToken)
    {
        try
        {
            using var timer = new PeriodicTimer(delay, timeProvider);
            return await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return false;
        }
    }
}
