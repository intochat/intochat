using System.Runtime.CompilerServices;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Synapses;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalBrain.Runtime.Orleans;

public static class SynapseObservation
{
    public static Task<ObservedWire[]> List(IServiceProvider? services, string brain, CancellationToken cancellationToken = default)
        => services?.GetService<Storage.OrleansBrainCoordinator>() is { } coordinator
            ? List(coordinator, brain, cancellationToken)
            : Task.FromResult<ObservedWire[]>([]);

    public static IAsyncEnumerable<SignalDelivery> Deliveries(IServiceProvider? services, string brain, CancellationToken cancellationToken = default)
        => services?.GetService<DeliveryHub>() is { } hub
            ? hub.Listen(brain, cancellationToken)
            : EmptyDeliveries(cancellationToken);

    private static async IAsyncEnumerable<SignalDelivery> EmptyDeliveries([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Task.CompletedTask.ConfigureAwait(false);
        yield break;
    }

    internal static string? SubscriberOf(string grainId)
    {
        foreach (var type in new[] { NeuronTypeRegistry.AffineGrainType, NeuronTypeRegistry.ReentrantGrainType, NeuronTypeRegistry.StatelessGrainType, NeuronTypeRegistry.DurableGrainType })
        {
            var prefix = type + "/";
            if (grainId.StartsWith(prefix, StringComparison.Ordinal) && grainId.Length > prefix.Length) { return grainId[prefix.Length..]; }
        }
        return null;
    }

    internal static async Task<ObservedWire[]> List(Storage.OrleansBrainCoordinator coordinator, string brain, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentException.ThrowIfNullOrWhiteSpace(brain);
        cancellationToken.ThrowIfCancellationRequested();
        var log = coordinator.For(brain);
        await log.EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<ObservedWire>();
        foreach (var subs in log.Subscriptions.All)
        {
            var subscriber = subs.Subscriber.ToString();
            foreach (var entry in subs.Entries)
            {
                var source = entry.IsBrainWide || entry.Source is null ? "*" : entry.Source.Value.ToString();
                foreach (var alias in entry.Aliases)
                {
                    if (alias.Length > 0) { rows.Add(new ObservedWire(source, subscriber, alias)); }
                }
            }
        }
        return [.. rows.OrderBy(row => row.From, StringComparer.Ordinal).ThenBy(row => row.To, StringComparer.Ordinal).ThenBy(row => row.Signal, StringComparer.Ordinal)];
    }
}
