using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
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

    internal ValueTask<TestNeuronHost> HostAsync(NeuronId id)
    {
        if (_hosts.TryGetValue(id, out var existing)) { return ValueTask.FromResult(existing); }
        if (_types.TryGetValue(id.Type, out var staticType)) { return ValueTask.FromResult(GetOrAddHost(id, staticType)); }
        throw new InvalidOperationException($"No neuron class is registered for type '{id.Type}'. Call Register<TNeuron>() first.");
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

    private void EnsureHostOrDeclared(NeuronId id)
    {
        if (_hosts.ContainsKey(id)) { return; }
        if (_types.TryGetValue(id.Type, out var staticType)) { _ = GetOrAddHost(id, staticType); return; }
        throw new InvalidOperationException($"No neuron class is registered for type '{id.Type}'. Call Register<TNeuron>() first.");
    }

    private TestNeuronHost GetOrAddHost(NeuronId id, Type type)
    {
        var created = new TestNeuronHost(this, id, type);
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
