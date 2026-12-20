using System.Diagnostics.CodeAnalysis;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Synapses;
using DigitalBrain.Units;

namespace DigitalBrain.Testing;

public sealed partial class TestOS
{
    internal void NoteDelivery(SignalDelivery delivery) => _deliveries.Publish(delivery);

    internal bool TakePublishFault(NeuronId publisher)
    {
        var armed = Volatile.Read(ref _failNextPublish);
        return armed is not null && armed == publisher.ToString() && Interlocked.CompareExchange(ref _failNextPublish, null, armed) == armed;
    }

    internal bool CanHostSync(NeuronId id) => _hosts.ContainsKey(id) || _types.ContainsKey(id.Type);

    [UnconditionalSuppressMessage("Trimming", "IL2076", Justification = "UnitNeuron<T> state records are preserved in TestOS.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Dynamic UnitNeuron<T> instantiation is used in JIT simulation.")]
    internal async ValueTask<TestNeuronHost> HostAsync(NeuronId id)
    {
        if (_hosts.TryGetValue(id, out var existing)) { return existing; }
        if (_types.TryGetValue(id.Type, out var staticType)) { return GetOrAddHost(id, staticType, null); }
        var handle = await Resolver.Resolve(id.Brain, id.Type, UnitView.Live, CancellationToken.None).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"No neuron class is registered for type '{id.Type}'. Call Register<TNeuron>() first.");
        RecordLiveCatalog(id.Brain, handle);
        return GetOrAddHost(id, typeof(UnitNeuron<>).MakeGenericType(handle.StateOf(id.Type)), handle);
    }

    internal async ValueTask<TestNeuronHost?> TryHostAsync(NeuronId id)
    {
        if (_hosts.TryGetValue(id, out var existing)) { return existing; }
        try { return await HostAsync(id).ConfigureAwait(false); }
        catch (InvalidOperationException) { return null; }
    }

    internal async Task DropHosts(BrainId brain, string alias)
    {
        foreach (var host in _hosts.Values.Where(host => host.Id.Brain == brain && host.Id.Type == alias).ToList())
        {
            await Track(host.Deactivate(DeactivationCause.Requested)).ConfigureAwait(false);
            if (_hosts.TryRemove(new KeyValuePair<NeuronId, TestNeuronHost>(host.Id, host))) { host.Dispose(); }
        }
    }

    internal T Proxy<T>(NeuronId caller, NeuronId target) where T : class
    {
        if (Transport?.IsRemote(target.Brain) != true) { EnsureHostOrDeclared(target); }
        return NeuronProxy.Create<T>(target, new CallerSink(this, caller));
    }

    internal void Fail(Exception error) => _failures.Enqueue(error);

    internal Task Track(Task work) => TrackCore(work);

    internal Task<T> Track<T>(Task<T> work)
    {
        _ = TrackCore(work);
        return work;
    }

    internal void RecordLiveCatalog(BrainId brain, UnitHandle handle)
        => _liveCatalogs[(brain, handle.Build.SourceKey)] = handle.Catalog;

    [UnconditionalSuppressMessage("Trimming", "IL2076", Justification = "UnitNeuron<T> state records are preserved in TestOS.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Dynamic UnitNeuron<T> instantiation is used in JIT simulation.")]
    private void EnsureHostOrDeclared(NeuronId id)
    {
        if (_hosts.ContainsKey(id)) { return; }
        if (_types.TryGetValue(id.Type, out var staticType)) { _ = GetOrAddHost(id, staticType, null); return; }
        if (TryAcquireLiveHandle(id) is { } handle)
        {
            RecordLiveCatalog(id.Brain, handle);
            _ = GetOrAddHost(id, typeof(UnitNeuron<>).MakeGenericType(handle.StateOf(id.Type)), handle);
            return;
        }
        var sources = Journal(id.Brain).Load<SourcesState>(new NeuronId(id.Brain, "synapse.sources", "default"));
        if (sources is not null && sources.Owners.ContainsKey(id.Type)) { return; }
        throw new InvalidOperationException($"No neuron class is registered for type '{id.Type}'. Call Register<TNeuron>() first.");
    }

    private UnitHandle? TryAcquireLiveHandle(NeuronId id)
    {
        foreach (var ((brain, sourceKey), aliases) in _sourceAliases)
        {
            if (brain != id.Brain || !aliases.Contains(id.Type, StringComparer.Ordinal)) { continue; }
            if (LiveBindings.TryGet(id.Brain, sourceKey, out var hash) && Loader.TryAcquire(new BuildRef(sourceKey, hash)) is { } handle)
            {
                return handle;
            }
        }
        return null;
    }

    private TestNeuronHost GetOrAddHost(NeuronId id, Type type, UnitHandle? handle)
    {
        var created = new TestNeuronHost(this, id, type, handle);
        var added = _hosts.GetOrAdd(id, created);
        if (!ReferenceEquals(added, created)) { created.Dispose(); }
        return added;
    }

    private async Task DeactivateAndClearHostsAsync()
    {
        foreach (var host in _hosts.Values.Where(host => host.IsActive).ToList())
        {
            await Track(host.Deactivate(DeactivationCause.Shutdown)).ConfigureAwait(false);
        }
        foreach (var host in _hosts.Values.ToList())
        {
            if (_hosts.TryRemove(new KeyValuePair<NeuronId, TestNeuronHost>(host.Id, host)))
            {
                Delivery.RemoveSubscriber(host.Id);
                host.Dispose();
            }
        }
    }

    private void RebuildSynapseRuntime()
    {
        _signalTypes.Clear();
        _sourceAliases.Clear();
        _liveCatalogs.Clear();
        Loader = new UnitLoader();
        LiveBindings = new LiveBindings();
        Synapses = CreateDeployer();
        Resolver = CreateResolver();
    }

    private async Task ActivateBehindSubscribersAsync()
    {
        foreach (var subscriber in Delivery.Behind())
        {
            if (await TryHostAsync(subscriber).ConfigureAwait(false) is { } host)
            {
                await Track(host.Activate()).ConfigureAwait(false);
            }
        }
    }

    private static BrainInstance InstanceOf(TestNeuronHost host)
        => new(host.Id.Type, host.Id.ToString(), host.Created, null);

    private Task TrackCore(Task work)
    {
        lock (_gate) { if (_outstanding++ == 0) { _quiet = new(TaskCreationOptions.RunContinuationsAsynchronously); } }
        _ = work.ContinueWith(_ =>
        {
            lock (_gate) { if (--_outstanding == 0) { _quiet.TrySetResult(); } }
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return work;
    }

    private static TaskCompletionSource Quiet()
    {
        var quiet = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        quiet.SetResult();
        return quiet;
    }
}
