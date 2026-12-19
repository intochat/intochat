using DigitalBrain.Kernel;
using DigitalBrain.Invocation;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Signalling;
using DigitalBrain.Runtime.Orleans.Synapses;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Core.Internal;

namespace DigitalBrain.Runtime.Orleans.Testing;

internal static class RuntimeTestHooks
{
    public static Task ForceCheckpoint(IServiceProvider services, string brain, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(services);
        ct.ThrowIfCancellationRequested();
        return services.GetRequiredService<Storage.OrleansBrainCoordinator>().For(brain).CheckpointAsync(ct);
    }

    public static void Advance(IServiceProvider services, TimeSpan by)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.GetRequiredService<RuntimeClock>().Advance(by);
    }

    public static async Task<int> SubscriptionCount(IServiceProvider services, NeuronId subscriber, NeuronId source, Type signal)
    {
        ArgumentNullException.ThrowIfNull(services);
        var journal = services.GetRequiredService<Storage.OrleansBrainCoordinator>().For(subscriber.Brain.Value);
        await journal.EnsureLoadedAsync(CancellationToken.None).ConfigureAwait(false);
        var subs = journal.Subscriptions.All.FirstOrDefault(s => s.Subscriber == subscriber);
        var alias = SignalAliases.Of(signal);
        return subs?.Entries.Count(e => (e.Source == source || (e.IsBrainWide && e.Source is null)) && e.Aliases.Contains(alias)) ?? 0;
    }

    public static T Get<T>(IServiceProvider services, NeuronId id) where T : class => NeuronHosting.Get<T>(services, id);

    public static async Task Deactivate(IServiceProvider services, NeuronId id)
    {
        ArgumentNullException.ThrowIfNull(services);
        var types = services.GetRequiredService<NeuronTypeRegistry>();
        var sink = new OrleansInvocationSink(services.GetRequiredService<IGrainFactory>(), types, null);
        var key = id.ToString();
        var host = (await sink.Host(id, new RuntimeInvocation(string.Empty, string.Empty, key, string.Empty, []), CancellationToken.None).ConfigureAwait(false)).Host;
        await host.Cast<IGrainManagementExtension>().DeactivateOnIdle().ConfigureAwait(false);
    }

    public static void FailNextPublishAfterAppend(IServiceProvider services, NeuronId publisher)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.GetRequiredService<PublishFaults>().FailNextAfterAppend(publisher);
    }

    public static void BeforeGateCommit(IServiceProvider services, Func<NeuronId, Signal, Task>? hook)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.GetRequiredService<PublishFaults>().BeforeGateCommit = hook;
    }

    public static void DuplicateEach(IServiceProvider services, bool on)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.GetRequiredService<PublishFaults>().DuplicateEach = on;
    }
}
