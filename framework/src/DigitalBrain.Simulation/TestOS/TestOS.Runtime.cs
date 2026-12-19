using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;

namespace DigitalBrain.Testing;

public sealed partial class TestOS
{
    public T Get<T>(NeuronId id) where T : class
    {
        if (Transport?.IsRemote(id.Brain) != true)
        {
            EnsureHostOrDeclared(id);
        }
        return NeuronProxy.Create<T>(id, new CallerSink(this, null));
    }

    public async Task<JsonElement?> InvokeLocalAsync(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken = default)
        => await (await HostAsync(target).ConfigureAwait(false)).Invoke(call, cancellationToken).ConfigureAwait(false);

    public async Task PostLocalAsync(NeuronId target, RuntimeInvocation call)
        => await (await HostAsync(target).ConfigureAwait(false)).Post(call).ConfigureAwait(false);

    public async Task Activate(NeuronId id)
        => await Track((await HostAsync(id).ConfigureAwait(false)).Activate()).ConfigureAwait(false);

    public async Task Deactivate(NeuronId id)
        => await Track((await HostAsync(id).ConfigureAwait(false)).Deactivate(DeactivationCause.Requested)).ConfigureAwait(false);

    public bool IsActive(NeuronId id) => _hosts.TryGetValue(id, out var host) && host.IsActive;

    public async IAsyncEnumerable<BrainInstance> Instances<T>([EnumeratorCancellation] CancellationToken cancellationToken) where T : class
    {
        var named = typeof(T).GetCustomAttribute<NeuronAttribute>(false)?.Type ?? typeof(T).GetCustomAttribute<DefaultNeuronTypeAttribute>(false)?.Type;
        foreach (var host in _hosts.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (typeof(T) == typeof(object) || typeof(T).IsAssignableFrom(host.Class) || named is not null && host.Id.Type == named) { yield return InstanceOf(host); }
        }
        await Task.CompletedTask;
    }

    public async IAsyncEnumerable<BrainInstance> Instances(string? type, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var host in _hosts.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (type is null || host.Id.Type == type) { yield return InstanceOf(host); }
        }
        await Task.CompletedTask;
    }

    public Task<BrainType[]> Types(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_types.Select(pair => new BrainType(pair.Value.FullName ?? pair.Key, pair.Key, TypeKind.Neuron, "test", "", [], [])).ToArray());
    }

    public Task<string[]> Brains(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_hosts.Keys.Select(id => id.Brain.Value!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray());
    }

    Task<ObservedWire[]> IBrainObserver.Wires(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Delivery.All());
    }

    public IAsyncEnumerable<SignalDelivery> Deliveries(CancellationToken cancellationToken = default) => _deliveries.Listen(cancellationToken);

    Task<JsonElement?> IBrainObserver.State(NeuronId id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return _hosts.TryGetValue(id, out var host) && host.CurrentNeuron is IStateInspectable inspectable
            ? inspectable.InspectState(cancellationToken)
            : Task.FromResult<JsonElement?>(null);
    }

    public async Task Idle()
    {
        while (true)
        {
            Task quiet;
            lock (_gate) { quiet = _quiet.Task; }
            await quiet.ConfigureAwait(false);
            await Task.Yield();
            lock (_gate) { if (_outstanding == 0) { return; } }
        }
    }

    public void SeedStoredState(NeuronId id, string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        using var document = JsonDocument.Parse(json);
        Journal(id.Brain).Seed(id, document.RootElement);
    }

    public TestJournal Journal(BrainId brain) => _journals.GetOrAdd(brain, key => new TestJournal(key, Clock));

    public void ForceCheckpoint(BrainId brain)
    {
        var journal = Journal(brain);
        foreach (var publisher in journal.Publishers())
        {
            journal.Checkpoint(publisher, Options, Delivery.LowestLiveCursor(publisher));
        }
    }

    public void FailNextPublishAfterAppend(NeuronId publisher) => Volatile.Write(ref _failNextPublish, publisher.ToString());

    public async Task Restart()
    {
        await Idle().ConfigureAwait(false);
        await DeactivateAndClearHostsAsync().ConfigureAwait(false);
        RebuildSynapseRuntime();
        await ActivateBehindSubscribersAsync().ConfigureAwait(false);
        await Idle().ConfigureAwait(false);
    }

    public IReadOnlyList<Wire> SynapsesOf(NeuronId subscriber) => Delivery.Of(subscriber);

    public long? Cursor(NeuronId subscriber, NeuronId source) => Delivery.Cursor(subscriber, source);

    public TestOS With<TCapability>(string name, TCapability fake) where TCapability : class
    {
        _ = Capabilities.Bind(name, fake);
        return this;
    }

    public TestOS With<TCapability>(TCapability fake) where TCapability : class
        => With(CapabilityFakes.IdOf(typeof(TCapability)).Name, fake);

    public TestOS Without<TCapability>(string name) where TCapability : class
    {
        _ = Capabilities.Unbind<TCapability>(name);
        return this;
    }
}
