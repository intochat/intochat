using System.Collections.Concurrent;
using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.Host.Client;
using IntoChat.Neurons;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Host.Runtime;

public sealed class DefaultBrainTopologyInitializer(
    OsNeuronTypeCatalog catalog,
    IServiceProvider services,
    IEnumerable<IBrainTopologySeed>? seeds = null)
{
    private sealed class WiringNode(BrainId brainId, WiringNode? parent)
    {
        public BrainId BrainId { get; } = brainId;
        public WiringNode? Parent { get; } = parent;
    }

    private static readonly ConcurrentDictionary<string, IBrainTopologySeed> DefaultSeeds = new(StringComparer.Ordinal);
    private static readonly AsyncLocal<WiringNode?> s_wiringBrains = new();
    private readonly Lock _wiringLock = new();
    private readonly Dictionary<BrainId, Task> _orleansWireTasks = new();

    public static void RegisterDefaultSeed(IBrainTopologySeed seed)
    {
        ArgumentNullException.ThrowIfNull(seed);
        DefaultSeeds[seed.RootNeuronType] = seed;
    }

    private IReadOnlyCollection<IBrainTopologySeed> ResolveSeeds()
    {
        var list = new Dictionary<string, IBrainTopologySeed>(DefaultSeeds, StringComparer.Ordinal);
        if (seeds is not null)
        {
            foreach (var s in seeds)
            {
                if (s is not null) { list[s.RootNeuronType] = s; }
            }
        }

        return list.Values;
    }

    public async ValueTask<IBrain> OpenAndWireOrleansBrainAsync(
        OrleansBrainFactory factory,
        BrainId brainId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(factory);
        var brain = await factory.OpenBrainAsync(brainId, options: null, ct);
        await EnsureOrleansWiredAsync(brain, ct);
        return new OrleansBrainContractAdapter(brain, services.GetRequiredService<INeuronProxies>());
    }

    public async ValueTask EnsureOrleansWiredAsync(IBrain brain, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ct.ThrowIfCancellationRequested();

        if (IsWiringOnCurrentFlow(brain.Id))
        {
            return;
        }

        Task wiringTask;
        TaskCompletionSource? ownerTcs = null;
        lock (_wiringLock)
        {
            if (_orleansWireTasks.TryGetValue(brain.Id, out var existing))
            {
                wiringTask = existing;
            }
            else
            {
                ownerTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _orleansWireTasks[brain.Id] = wiringTask = ownerTcs.Task;
                _ = wiringTask.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }

        if (ownerTcs is not null)
        {
            var prev = s_wiringBrains.Value;
            s_wiringBrains.Value = new WiringNode(brain.Id, prev);
            try
            {
                _ = RunOrleansWiringAsync(brain, ownerTcs);
            }
            finally
            {
                s_wiringBrains.Value = prev;
            }
        }

        await wiringTask.WaitAsync(ct).ConfigureAwait(false);
    }

    private async Task RunOrleansWiringAsync(IBrain brain, TaskCompletionSource ownerTcs)
    {
        try
        {
            await EnsureOrleansWiredCoreAsync(brain).ConfigureAwait(false);
            ownerTcs.TrySetResult();
        }
        catch (Exception ex)
        {
            lock (_wiringLock)
            {
                if (_orleansWireTasks.TryGetValue(brain.Id, out var current) && ReferenceEquals(current, ownerTcs.Task))
                {
                    _orleansWireTasks.Remove(brain.Id);
                }
            }

            ownerTcs.TrySetException(ex);
        }
    }

    private static bool IsWiringOnCurrentFlow(BrainId brainId)
    {
        for (var node = s_wiringBrains.Value; node is not null; node = node.Parent)
        {
            if (node.BrainId == brainId) { return true; }
        }

        return false;
    }

    private async Task EnsureOrleansWiredCoreAsync(IBrain brain)
    {
        foreach (var seed in ResolveSeeds())
        {
            var rootId = seed.RootId(brain.Id);
            if (catalog.ResolveClass(seed.RootNeuronType) is { } rootClrType)
            {
                var existing = await brain.GetSynapsesAsync(CancellationToken.None).ConfigureAwait(false);
                var expected = seed.SystemSynapses(brain.Id);
                if (!HasAllSystemSynapses(existing, expected))
                {
                    var hosted = catalog.CreateHostedNeuron(services, rootId, rootClrType);
                    await brain.MountAsync(hosted, CancellationToken.None).ConfigureAwait(false);
                    for (var i = 0; i < expected.Length; i++)
                    {
                        await brain.ConnectAsync(expected[i], CancellationToken.None).ConfigureAwait(false);
                    }
                }
            }
        }
    }

    public void EnsureInMemoryWired(Brain engineBrain, InMemoryNeuronRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(engineBrain);
        ArgumentNullException.ThrowIfNull(runtime);

        var activeSeeds = ResolveSeeds();
        if (activeSeeds.Count == 0) { return; }

        var previousSyncContext = SynchronizationContext.Current;
        if (previousSyncContext is not null)
        {
            SynchronizationContext.SetSynchronizationContext(null);
        }

        try
        {
            foreach (var seed in activeSeeds)
            {
                var rootId = seed.RootId(engineBrain.Id);
                if (catalog.ResolveClass(seed.RootNeuronType) is not { } rootClrType)
                {
                    continue;
                }

                if (!runtime.TryGetMountedNeuron(rootId, out _))
                {
                    var hosted = catalog.CreateHostedNeuron(services, rootId, rootClrType);
                    engineBrain.MountAsync(hosted, CancellationToken.None).AsTask().GetAwaiter().GetResult();
                }
                else
                {
                    engineBrain.RestoreNeuron(rootId);
                }

                var synapses = seed.SystemSynapses(engineBrain.Id);
                for (var i = 0; i < synapses.Length; i++)
                {
                    engineBrain.ConnectAsync(synapses[i], CancellationToken.None).AsTask().GetAwaiter().GetResult();
                }
            }
        }
        finally
        {
            if (previousSyncContext is not null)
            {
                SynchronizationContext.SetSynchronizationContext(previousSyncContext);
            }
        }
    }

    private static bool HasAllSystemSynapses(IReadOnlyList<ISynapse> existing, ISynapse[] expected)
    {
        if (existing.Count < expected.Length) { return false; }
        var ids = new HashSet<SynapseId>(existing.Select(static s => s.Id));
        for (var i = 0; i < expected.Length; i++)
        {
            if (!ids.Contains(expected[i].Id)) { return false; }
        }
        return true;
    }
}
