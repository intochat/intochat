using IntoChat.OS.Host.Cluster;
using Microsoft.Extensions.Logging;
using Orleans.Runtime;

namespace IntoChat.OS.Kernel.Composition.Cluster;

internal sealed class ClusterMembershipFeed(
    IClusterMembershipService membership,
    ILogger<ClusterMembershipFeed> logger,
    TimeProvider? clock = null) : IClusterMembershipFeed
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public ClusterSnapshot Current => Project(membership.CurrentSnapshot);

    public IAsyncDisposable Subscribe(Func<ClusterSnapshot?, Task> changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        return new Subscription(membership, changed, logger, _clock);
    }

    private static ClusterSnapshot Project(ClusterMembershipSnapshot snapshot)
        => new([.. snapshot.Members.OrderBy(pair => pair.Key.ToString(), StringComparer.Ordinal)
            .Select(pair => new SiloView(pair.Key.ToString(), pair.Key.Endpoint.ToString(), pair.Value.Status.ToString(), null, ThisAssembly.Sha))],
            snapshot.Version.Value);

    private sealed class Subscription : IAsyncDisposable
    {
        private readonly IClusterMembershipService _membership;
        private readonly Func<ClusterSnapshot?, Task> _changed;
        private readonly ILogger _logger;
        private readonly TimeProvider _clock;
        private readonly CancellationTokenSource _stopping = new();
        private readonly Task _pump;

        public Subscription(IClusterMembershipService membership, Func<ClusterSnapshot?, Task> changed, ILogger logger, TimeProvider clock)
        {
            _membership = membership;
            _changed = changed;
            _logger = logger;
            _clock = clock;
            using (ExecutionContext.SuppressFlow()) { _pump = Task.Run(RunAsync); }
        }

        private async Task RunAsync()
        {
            var unavailable = false;
            ClusterSnapshot? previous = null;
            while (!_stopping.IsCancellationRequested)
            {
                try
                {
                    (unavailable, previous) = await PumpMembershipUpdatesAsync(unavailable, previous).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (_stopping.IsCancellationRequested) { return; }
                catch (Exception error)
                {
                    unavailable = await HandlePumpFailureAsync(error, unavailable).ConfigureAwait(false);
                    if (!await WaitRetryDelayAsync().ConfigureAwait(false)) { return; }
                }
            }
        }

        private async Task<(bool Unavailable, ClusterSnapshot? Previous)> PumpMembershipUpdatesAsync(bool unavailable, ClusterSnapshot? previous)
        {
            await foreach (var snapshot in _membership.MembershipUpdates.WithCancellation(_stopping.Token))
            {
                var next = Project(snapshot);
                if (!unavailable && previous is not null && previous.Silos.SequenceEqual(next.Silos)) { continue; }
                await _changed(next).WaitAsync(_stopping.Token);
                previous = next;
                unavailable = false;
            }

            _stopping.Token.ThrowIfCancellationRequested();
            throw new InvalidOperationException("Orleans membership updates ended before shutdown.");
        }

        private async Task<bool> HandlePumpFailureAsync(Exception error, bool unavailable)
        {
            if (unavailable) { return true; }
            _logger.LogWarning(error, "Cluster membership updates could not be delivered; resubscribing.");
            try { await _changed(null).WaitAsync(_stopping.Token); }
            catch (OperationCanceledException) when (_stopping.IsCancellationRequested) { throw; }
            catch (Exception notification) { _logger.LogWarning(notification, "Cluster membership failure notification failed."); }
            return true;
        }

        private async Task<bool> WaitRetryDelayAsync()
        {
            try
            {
                using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), _clock);
                return await timer.WaitForNextTickAsync(_stopping.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_stopping.IsCancellationRequested) { return false; }
        }

        public async ValueTask DisposeAsync()
        {
            await _stopping.CancelAsync();
            await _pump;
            _stopping.Dispose();
        }
    }
}
