using DigitalBrain.Log;
using Microsoft.Extensions.Logging;

namespace DigitalBrain.Runtime.Orleans.Hosting;

/// <summary>
/// Runs detached background work for a hosted neuron while keeping the grain alive and ensuring the keep-alive timer is always cleaned up.
/// </summary>
internal sealed class DetachedWorkRunner(IHostTicks ticks, ILogger logger)
{
    private static readonly TimeSpan KeepAliveWindow = TimeSpan.FromSeconds(30);

    public void Run(Func<CancellationToken, Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        var timerName = "detached-" + Guid.NewGuid().ToString("N");
        ticks.StartTimer(timerName, KeepAliveWindow, period: null, keepAlive: true);

        _ = Task.Run(async () =>
        {
            try
            {
                await work(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                logger.LogSwallowed(error, "Detached neuron work failed.");
            }
            finally
            {
                ticks.StopTimer(timerName);
            }
        });
    }
}
