using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using Microsoft.Extensions.Options;

namespace IntoChat.Runtime.Relay;

public sealed class BrainRelayPollService(
    IOptionsMonitor<BrainRelayOptions> options,
    BrainRelayClientProvider clientProvider,
    BrainEnvelopeReceiver receiver,
    TimeProvider timeProvider,
    ILogger<BrainRelayPollService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var opts = options.CurrentValue;
        var shouldRun = opts.EnablePollLoop ?? clientProvider.CanWatchDynamicEnrollment;
        if (!shouldRun) { return; }

        var watchInterval = opts.EnrollmentWatchInterval > TimeSpan.Zero ? opts.EnrollmentWatchInterval : TimeSpan.FromSeconds(5);
        while (!stoppingToken.IsCancellationRequested)
        {
            if (!await RunIterationAsync(watchInterval, stoppingToken).ConfigureAwait(false)) { break; }
        }
    }

    private async Task<bool> RunIterationAsync(TimeSpan watchInterval, CancellationToken stoppingToken)
    {
        var client = clientProvider.TryGetClient();
        if (client is null)
        {
            return clientProvider.CanWatchDynamicEnrollment && await DelaySafeAsync(watchInterval, stoppingToken).ConfigureAwait(false);
        }

        try
        {
            var loop = options.CurrentValue.PreferWebSocket
                ? client.RunStreamLoopAsync(receiver, stoppingToken)
                : client.RunPollLoopAsync(receiver, stoppingToken);
            await loop.ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception error) when (error is HttpRequestException or IOException or System.Net.WebSockets.WebSocketException or TimeoutException or InvalidOperationException)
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
