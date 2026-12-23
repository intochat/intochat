using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Engine;
using IntoChat.Contracts;
using IntoChat.Host.Runtime;
using IntoChat.Invocation;
using IntoChat.Kernel;
using IntoChat.Neurons;

namespace IntoChat.Testing;

public sealed partial class TestHost
{
    private readonly ConcurrentDictionary<BrainId, TestJournal> _journals = new();
    private readonly ConcurrentDictionary<NeuronId, string> _seededState = new();
    private TestConfirmations? _confirmations;

    public TestConfirmations Confirmations => _confirmations ??= new(this);

    public TestClusterListeners ClusterListeners { get; } = new();

    public TestHost Register(Type neuronType, string name)
    {
        ArgumentNullException.ThrowIfNull(neuronType);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (_ownedProvider is not null)
        {
            Catalog.RegisterNeuron(name, neuronType);
        }
        else
        {
            _pendingNeurons.Add((name, neuronType));
        }

        return this;
    }

    public bool IsActive(NeuronId id) => Runtime.TryGetMountedNeuron(id, out _);

    public async Task Activate(NeuronId id)
    {
        if (Runtime.TryGetMountedNeuron(id, out _)) { return; }
        var clrType = Catalog.ResolveClass(id.Type)
            ?? throw new InvalidOperationException($"Neuron type '{id.Type}' is not registered in TestOS.");
        var hosted = Catalog.CreateHostedNeuron(Services, id, clrType);
        await Runtime.MountAsync(hosted, CancellationToken.None);
        _trackedNeurons[id] = 0;
    }

    public async Task Deactivate(NeuronId id)
    {
        if (!Runtime.TryGetMountedNeuron(id, out _)) { return; }
        await Runtime.UnmountAsync(id, CancellationToken.None);
        _trackedNeurons.TryRemove(id, out _);
    }

    public async Task Restart(NeuronId id)
    {
        await Deactivate(id);
        await Activate(id);
    }

    public Task Restart() => WaitUntilQuietAsync(CancellationToken.None).AsTask();

    public void SeedStoredState(NeuronId id, string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        _seededState[id] = json;
        if (_ownedProvider is not null)
        {
            StateStore.Write(id, json);
        }
    }

    public TestJournal Journal(BrainId? brain = null)
        => _journals.GetOrAdd(brain ?? Options.DefaultBrain, static id => new TestJournal(id));

    private void RecordJournalImpulse(BrainId brainId, Impulse<Signal> impulse)
        => _journals.GetOrAdd(brainId, static id => new TestJournal(id)).Record(impulse.Signal, impulse.Source);

    IAsyncEnumerable<BrainInstance> IBrainObserver.Instances<T>(CancellationToken ct)
    {
        var contract = typeof(T);
        var type = PlainNeuronContracts.TypeOf(contract)
            ?? DefaultNeuronTypeAttribute.Of(contract)
            ?? contract.GetCustomAttribute<NeuronAttribute>(inherit: false)?.Type
            ?? contract.Name;
        return ((IBrainObserver)this).Instances(type, ct);
    }

    async IAsyncEnumerable<BrainInstance> IBrainObserver.Instances(
        string? type,
        [EnumeratorCancellation] CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await Task.CompletedTask;
        var seen = new HashSet<NeuronId>();
        var created = Clock.GetUtcNow();
        foreach (var id in _trackedNeurons.Keys.Concat(_seededState.Keys))
        {
            if (!seen.Add(id)) { continue; }
            if (type is not null && !string.Equals(id.Type, type, StringComparison.Ordinal)) { continue; }
            if (!Runtime.TryGetMountedNeuron(id, out _) && !_seededState.ContainsKey(id)) { continue; }
            yield return new BrainInstance(id.Type, id.FullKey(), created, id.Brain.Value);
        }
    }

    private sealed class TrackingOrleansNeuronInvoker(
        IOrleansNeuronStreamInvoker inner,
        ConcurrentDictionary<NeuronId, byte> tracked) : IOrleansNeuronStreamInvoker
    {
        public async Task<JsonElement?> InvokeAsync(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
        {
            tracked[target] = 0;
            using var scope = TestCallerAmbient.EnterNeuronInvocation();
            return await inner.InvokeAsync(target, call, cancellationToken).ConfigureAwait(false);
        }

        public async IAsyncEnumerable<JsonElement> StreamAsync(
            NeuronId target,
            RuntimeInvocation call,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            tracked[target] = 0;
            using var scope = TestCallerAmbient.EnterNeuronInvocation();
            await foreach (var item in inner.StreamAsync(target, call, cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                yield return item;
            }
        }
    }

    Task<BrainType[]> IBrainObserver.Types(CancellationToken ct)
        => Task.FromResult(Array.Empty<BrainType>());

    Task<string[]> IBrainObserver.Brains(CancellationToken ct)
        => Task.FromResult(_brains.Keys.Select(static id => id.Value).ToArray());

    Task<ObservedWire[]> IBrainObserver.Wires(CancellationToken ct)
        => Task.FromResult(Array.Empty<ObservedWire>());

    IAsyncEnumerable<SignalDelivery> IBrainObserver.Deliveries(CancellationToken ct)
        => AsyncEnumerable.Empty<SignalDelivery>();

    Task<JsonElement?> IBrainObserver.State(NeuronId id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var json = StateStore.Read(id) ?? (_seededState.TryGetValue(id, out var seeded) ? seeded : null);
        if (string.IsNullOrWhiteSpace(json)) { return Task.FromResult<JsonElement?>(null); }
        using var doc = JsonDocument.Parse(json);
        return Task.FromResult<JsonElement?>(doc.RootElement.Clone());
    }
}

public sealed class TestJournal(BrainId brain)
{
    private readonly List<TestJournalEntry> _entries = [];

    public BrainId Brain { get; } = brain;

    public IReadOnlyList<Signal> All => [.. _entries.Select(static e => e.Signal)];

    public void Record(Signal signal, NeuronId? publisher = null)
        => _entries.Add(new TestJournalEntry(signal, publisher));

    public IReadOnlyList<TestJournalEntry> Signals() => [.. _entries];

    public IReadOnlyList<TestJournalEntry> Signals(NeuronId publisher)
        => [.. _entries.Where(e => e.Publisher is null || e.Publisher.Value == publisher)];

    public Task<TestJournalPage> Read(object? a = null, object? b = null, object? c = null)
    {
        _ = a;
        _ = b;
        _ = c;
        return Task.FromResult(new TestJournalPage([.. _entries]));
    }

    public IReadOnlyList<TSignal> Signals<TSignal>() where TSignal : Signal
        => [.. _entries.Select(static e => e.Signal).OfType<TSignal>()];

    public IReadOnlyList<TSignal> Signals<TSignal>(NeuronId publisher) where TSignal : Signal
        => [.. Signals(publisher).Select(static e => e.Signal).OfType<TSignal>()];

    public IReadOnlyList<TSignal> OfType<TSignal>() where TSignal : Signal
        => [.. _entries.Select(static e => e.Signal).OfType<TSignal>()];
}

public sealed record TestJournalEntry(Signal Signal, NeuronId? Publisher = null);

internal sealed class CompositeServiceProvider(IServiceProvider primary, IServiceProvider fallback) : IServiceProvider
{
    public object? GetService(Type serviceType)
        => serviceType == typeof(IServiceProvider) ? this : (primary.GetService(serviceType) ?? fallback.GetService(serviceType));
}

internal sealed class JournalingSignalStream(ISignalStream inner, Action<BrainId, Impulse<Signal>> onPublish) : ISignalStream
{
    public ValueTask PublishAsync(BrainId brainId, Impulse<Signal> impulse, CancellationToken ct = default)
    {
        onPublish(brainId, impulse);
        return inner.PublishAsync(brainId, impulse, ct);
    }

    public IAsyncEnumerable<Impulse<TSignal>> SubscribeAsync<TSignal>(BrainId brainId, NeuronTarget source, CancellationToken ct = default)
        where TSignal : Signal
        => inner.SubscribeAsync<TSignal>(brainId, source, ct);

    public ValueTask DisposeAsync() => inner.DisposeAsync();
}

public sealed record TestJournalPage(IReadOnlyList<TestJournalEntry> Signals);

public sealed record PendingConfirmation(string PlanId, string Action = "", string Reason = "");

public sealed class TestConfirmations(TestHost host)
{
    private bool? _autoDecision;

    public IReadOnlyList<PendingConfirmation> Waiting { get; } = [];

    public IReadOnlyList<PendingConfirmation> Requested => Waiting;

    public void ApproveAll() => _autoDecision = true;

    public void DenyAll() => _autoDecision = false;

    public async Task Approve(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        await AnswerAllBrainsAsync(id, approved: true).ConfigureAwait(false);
    }

    public async Task Deny(string id, string? reason = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        _ = reason;
        await AnswerAllBrainsAsync(id, approved: false).ConfigureAwait(false);
    }

    internal async ValueTask DrainAutoDecisionsAsync(CancellationToken ct)
    {
        if (_autoDecision is not { } approved || !host.HasServices) { return; }
        if (host.Catalog.ResolveClass(IntoChat.Confirmation.IConfirmations.NeuronType) is null) { return; }

        foreach (var brain in host.KnownBrains())
        {
            ct.ThrowIfCancellationRequested();
            using var _ = host.AsOwner(brain.Value);
            var inbox = host.ForBrain(brain).Get<IntoChat.Confirmation.IConfirmations>(IntoChat.Confirmation.IConfirmations.Of(brain));
            var pending = await inbox.Pending().ConfigureAwait(false);
            for (var i = 0; i < pending.Length; i++)
            {
                await inbox.Answer(pending[i].Request.Id, approved).ConfigureAwait(false);
            }
        }
    }

    private async Task AnswerAllBrainsAsync(string id, bool approved)
    {
        if (!host.HasServices) { return; }
        if (host.Catalog.ResolveClass(IntoChat.Confirmation.IConfirmations.NeuronType) is null) { return; }

        foreach (var brain in host.KnownBrains())
        {
            using var _ = host.AsOwner(brain.Value);
            await host.ForBrain(brain).Get<IntoChat.Confirmation.IConfirmations>(IntoChat.Confirmation.IConfirmations.Of(brain))
                .Answer(id, approved).ConfigureAwait(false);
        }
    }
}

public sealed class TestClusterListeners
{
    private readonly List<NeuronId> _listeners = [];

    public IReadOnlyList<NeuronId> Registered => _listeners;

    public Task RegisterAsync(string listenerId, NeuronId target, CancellationToken ct = default)
    {
        _ = listenerId;
        ct.ThrowIfCancellationRequested();
        _listeners.Add(target);
        return Task.CompletedTask;
    }

    public Task UnregisterAsync(string listenerId, CancellationToken ct = default)
    {
        _ = listenerId;
        ct.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    public Task Listen(NeuronId target, object? filter = null, CancellationToken ct = default)
    {
        _ = filter;
        ct.ThrowIfCancellationRequested();
        _listeners.Add(target);
        return Task.CompletedTask;
    }
}
