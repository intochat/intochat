using DigitalBrain.Kernel;
using DigitalBrain.Invocation;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Signalling;
using DigitalBrain.Runtime.Orleans.Synapses;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Core.Internal;

namespace DigitalBrain.Runtime.Orleans.Testing;

/// <summary>
/// Runtime controls for facts (04-12, 04-13, 04-15). Not a production entry: internal, reached only by the runtime's own
/// test assemblies and the host-conformance kit (DigitalBrain.Testing.Silo), and it never references the test-kit package.
/// </summary>
internal static class RuntimeTestHooks
{
    /// <summary>No-op compatibility hook now that state persists directly via official Orleans IGrainStorage / Journaling.</summary>
    public static Task ForceCheckpoint(IServiceProvider services, string brain, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(services);
        ct.ThrowIfCancellationRequested();
        _ = services.GetRequiredService<Storage.OrleansBrainCoordinator>().For(brain);
        return Task.CompletedTask;
    }

    /// <summary>Moves the clock runtime services read for SessionTtl forward by <paramref name="by"/> (04-13).</summary>
    public static void Advance(IServiceProvider services, TimeSpan by)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.GetRequiredService<RuntimeClock>().Advance(by);
    }

    /// <summary>How many live subscriptions <paramref name="subscriber"/> holds for <paramref name="signal"/> from <paramref name="source"/>'s brain.</summary>
    public static Task<int> SubscriptionCount(IServiceProvider services, NeuronId subscriber, NeuronId source, Type signal)
    {
        ArgumentNullException.ThrowIfNull(services);
        var journal = services.GetRequiredService<Storage.OrleansBrainCoordinator>().For(subscriber.Brain.Value);
        var subs = journal.Subscriptions.All.FirstOrDefault(s => s.Subscriber == subscriber);
        var alias = SignalAliases.Of(signal);
        return Task.FromResult(subs?.Entries.Count(e => (e.Source == source || (e.IsBrainWide && e.Source is null)) && e.Aliases.Contains(alias)) ?? 0);
    }

    /// <summary>A typed proxy, from outside any neuron, to the hosted neuron <paramref name="id"/>.</summary>
    public static T Get<T>(IServiceProvider services, NeuronId id) where T : class => NeuronHosting.Get<T>(services, id);

    /// <summary>Deactivates the host activation of <paramref name="id"/> once it is idle; state and synapses survive.</summary>
    public static async Task Deactivate(IServiceProvider services, NeuronId id)
    {
        ArgumentNullException.ThrowIfNull(services);
        var types = services.GetRequiredService<NeuronTypeRegistry>();
        var sink = new OrleansInvocationSink(services.GetRequiredService<IGrainFactory>(), types, null);
        var key = id.ToString();
        var host = (await sink.Host(id, new RuntimeInvocation(string.Empty, string.Empty, key, string.Empty, []), CancellationToken.None).ConfigureAwait(false)).Host;
        await host.Cast<IGrainManagementExtension>().DeactivateOnIdle().ConfigureAwait(false);
    }

    /// <summary>Makes exactly the next publish of <paramref name="publisher"/> throw after its journal append: a kill between write and publish.</summary>
    public static void FailNextPublishAfterAppend(IServiceProvider services, NeuronId publisher)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.GetRequiredService<PublishFaults>().FailNextAfterAppend(publisher);
    }

    /// <summary>Awaits <paramref name="hook"/> before each gate's Committed call from now on (null removes it), to force out-of-order gate commits.</summary>
    public static void BeforeGateCommit(IServiceProvider services, Func<NeuronId, Signal, Task>? hook)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.GetRequiredService<PublishFaults>().BeforeGateCommit = hook;
    }

    /// <summary>Sends every signal reference twice from now on.</summary>
    public static void DuplicateEach(IServiceProvider services, bool on)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.GetRequiredService<PublishFaults>().DuplicateEach = on;
    }
}
