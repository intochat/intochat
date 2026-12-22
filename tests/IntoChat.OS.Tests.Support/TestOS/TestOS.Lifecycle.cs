using System.Collections.Concurrent;
using System.Text.Json;
using IntoChat.OS.Confirmation;
using DigitalBrain.Engine;
using IntoChat.OS.Kernel;

namespace IntoChat.OS.Testing;

public sealed partial class TestOS
{
    private readonly ConcurrentDictionary<BrainId, TestJournal> _journals = new();
    private readonly ConcurrentDictionary<NeuronId, string> _seededState = new();

    public TestConfirmations Confirmations { get; } = new();

    public TestClusterListeners ClusterListeners { get; } = new();

    public TestOS Register(Type neuronType, string name)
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
    }

    public async Task Deactivate(NeuronId id)
    {
        if (!Runtime.TryGetMountedNeuron(id, out _)) { return; }
        await Runtime.UnmountAsync(id, CancellationToken.None);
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

    public Task AdoptPolicy(object? a, object? b = null, object? c = null, CancellationToken ct = default)
    {
        _ = a;
        _ = b;
        _ = c;
        return WaitUntilQuietAsync(ct).AsTask();
    }

    public TestJournal Journal(BrainId? brain = null)
        => _journals.GetOrAdd(brain ?? Options.DefaultBrain, static id => new TestJournal(id));

    private void RecordJournalImpulse(BrainId brainId, Impulse<Signal> impulse)
        => _journals.GetOrAdd(brainId, static id => new TestJournal(id)).Record(impulse.Signal, impulse.Source);

    IAsyncEnumerable<BrainInstance> IBrainObserver.Instances<T>(CancellationToken ct)
        => AsyncEnumerable.Empty<BrainInstance>();

    IAsyncEnumerable<BrainInstance> IBrainObserver.Instances(string? type, CancellationToken ct)
        => AsyncEnumerable.Empty<BrainInstance>();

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

public sealed class TestConfirmations
{
    public ConfirmationPolicy Policy { get; set; }

    public IReadOnlyList<PendingConfirmation> Waiting { get; } = [];

    public IReadOnlyList<PendingConfirmation> Requested => Waiting;

    public void ApproveAll() => Policy = default;

    public void DenyAll() => Policy = default;

    public Task Approve(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return Task.CompletedTask;
    }

    public Task Deny(string id, string? reason = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        _ = reason;
        return Task.CompletedTask;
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
