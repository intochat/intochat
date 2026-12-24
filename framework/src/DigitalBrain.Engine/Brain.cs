using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DigitalBrain.Engine;

public sealed class Brain : IBrain
{
    private readonly BrainOptions _options;
    private readonly BrainState _state;
    private readonly ResonanceEngine _engine;
    private readonly INeuronRuntime _runtime;
    private readonly ISignalStream _stream;
    private readonly bool _ownsInfrastructure;
    private int _disposed;

    public Brain(
        BrainId id,
        BrainOptions? options = null,
        INeuronRuntime? neuronRuntime = null,
        ISignalStream? signalStream = null,
        bool ownsInfrastructure = true)
    {
        if (id.IsEmpty) { throw new ArgumentException("Brain requires a valid BrainId.", nameof(id)); }
        Id = id;
        _options = options ?? new BrainOptions();
        _options.Validate();
        _state = new BrainState(id, _options);
        _engine = new ResonanceEngine(_options);
        _runtime = neuronRuntime ?? new InMemoryNeuronRuntime();
        _stream = signalStream ?? new InMemorySignalStream();
        _ownsInfrastructure = ownsInfrastructure;
    }

    public BrainId Id { get; }

    public ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default)
        => ValueTask.FromResult(_state.GetSynapses());

    public IReadOnlySet<NeuronId> GetMountedNeurons() => _state.GetMountedNeurons();

    public void RestoreNeuron(NeuronId id, float? thresholdOverride = null) => _state.RegisterNeuron(id, thresholdOverride);

    public bool RemoveRestoredNeuron(NeuronId id) => _state.UnregisterNeuron(id);

    public async ValueTask MountAsync(ILocalNeuron neuron, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        if (neuron.Id.Brain != Id)
        {
            throw new ArgumentException($"Neuron '{neuron.Id}' does not belong to brain '{Id}'.", nameof(neuron));
        }

        await _runtime.MountAsync(neuron, ct);
        _state.RegisterNeuron(neuron.Id);
    }

    public async ValueTask UnmountAsync(NeuronId id, CancellationToken ct = default)
    {
        _ = _state.UnregisterNeuron(id);
        _ = await _runtime.UnmountAsync(id, ct);
    }

    public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default)
    {
        _state.UpsertSynapse(synapse);
        return ValueTask.CompletedTask;
    }

    public ValueTask DisconnectAsync(SynapseId id, CancellationToken ct = default)
    {
        _ = _state.RemoveSynapse(id);
        return ValueTask.CompletedTask;
    }

    public ValueTask<CauseId> SendAsync(NeuronId target, Signal signal, CancellationToken ct = default)
        => SendAsync(signal, ct);

    public ValueTask<Impulse<TReply>> AskAsync<TReply>(
        NeuronId target,
        Signal request,
        CancellationToken ct = default) where TReply : Signal
        => AskAsync<TReply>(request, ct);

    public IAsyncEnumerable<Impulse<Signal>> PropagateAsync(NeuronId target, Signal signal, CancellationToken ct = default)
        => PropagateAsync(signal, ct);

    public T Get<T>(NeuronId id) where T : class
        => throw new NotSupportedException($"In-memory Brain cannot resolve Orleans grain proxy '{typeof(T).Name}' ({id}).");

    public async ValueTask<CauseId> SendAsync(Signal signal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var cause = CauseHasher.FromSignal(signal);
        var seed = new Impulse<Signal>(cause, null, signal);
        await _stream.PublishAsync(Id, seed, ct);
        await DrainRemainingHopsAsync(cause, [new(seed, 1f)], 0, ct);
        return cause;
    }

    public async ValueTask<Impulse<TReply>> AskAsync<TReply>(
        Signal request,
        CancellationToken ct = default) where TReply : Signal
    {
        ArgumentNullException.ThrowIfNull(request);
        var cause = CauseHasher.FromSignal(request);
        var seed = new Impulse<Signal>(cause, null, request);
        await _stream.PublishAsync(Id, seed, ct);
        List<ActiveImpulse> frontier = [new(seed, 1f)];
        Impulse<TReply>? reply = null;

        for (var hop = 0; hop < _options.MaxHops && frontier.Count > 0; hop++)
        {
            var targets = _engine.EvaluateStep(_state, cause, CollectionsMarshal.AsSpan(frontier), hop, _options.MaxFrontier);
            if (targets.IsEmpty) { break; }
            frontier = await ExecuteFrontierAsync(cause, hop, targets, ct);
            reply ??= TryFindReply<TReply>(frontier);
        }

        return reply ?? throw new InvalidOperationException(
            $"Propagation for '{SignalName.Of(request)}' completed without emitting '{SignalName.Of<TReply>()}'.");
    }

    public IAsyncEnumerable<Impulse<Signal>> PropagateAsync(Signal signal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return PropagateCoreAsync(CauseHasher.FromSignal(signal), signal, ct);
    }

    public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(CancellationToken ct = default) where TSignal : Signal
        => _stream.SubscribeAsync<TSignal>(Id, NeuronTarget.All, ct);

    public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(NeuronTarget source, CancellationToken ct = default) where TSignal : Signal
        => _stream.SubscribeAsync<TSignal>(Id, source, ct);

    public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(ILocalNeuron source, CancellationToken ct = default) where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(source);
        return _stream.SubscribeAsync<TSignal>(Id, (NeuronTarget)source.Id, ct);
    }

    public async ValueTask LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct = default)
        => _ = await LearnAndGetChangedAsync(cause, outcome, ct);

    public async ValueTask<IReadOnlyList<ISynapse>> LearnAndGetChangedAsync(
        CauseId cause,
        Outcome outcome,
        CancellationToken ct = default)
    {
        var changed = _engine.Learn(_state, cause, outcome);
        var subCauses = _state.GetSubBrainCauses(cause);
        for (var i = 0; i < subCauses.Count; i++)
        {
            await subCauses[i].Region.LearnAsync(subCauses[i].ChildCause, outcome, ct);
        }

        return changed;
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0 || !_ownsInfrastructure) { return; }
        await _runtime.DisposeAsync();
        await _stream.DisposeAsync();
    }

    private async IAsyncEnumerable<Impulse<Signal>> PropagateCoreAsync(
        CauseId cause, Signal seedSignal, [EnumeratorCancellation] CancellationToken ct)
    {
        var seed = new Impulse<Signal>(cause, null, seedSignal);
        await _stream.PublishAsync(Id, seed, ct);
        List<ActiveImpulse> frontier = [new(seed, 1f)];
        var (hop, completed) = (0, false);
        try
        {
            yield return seed;
            while (hop < _options.MaxHops && frontier.Count > 0)
            {
                var targets = _engine.EvaluateStep(_state, cause, CollectionsMarshal.AsSpan(frontier), hop, _options.MaxFrontier);
                if (targets.IsEmpty) { break; }
                frontier = await ExecuteFrontierAsync(cause, hop, targets, ct);
                hop++;
                for (var i = 0; i < frontier.Count; i++) { yield return frontier[i].Impulse; }
            }

            completed = true;
        }
        finally
        {
            if (!completed && !ct.IsCancellationRequested) { await DrainRemainingHopsAsync(cause, frontier, hop, ct); }
        }
    }

    private async ValueTask DrainRemainingHopsAsync(CauseId cause, List<ActiveImpulse> frontier, int startHop, CancellationToken ct)
    {
        for (var hop = startHop; hop < _options.MaxHops && frontier.Count > 0; hop++)
        {
            var targets = _engine.EvaluateStep(_state, cause, CollectionsMarshal.AsSpan(frontier), hop, _options.MaxFrontier);
            if (targets.IsEmpty) { return; }
            frontier = await ExecuteFrontierAsync(cause, hop, targets, ct);
        }
    }

    private async ValueTask<List<ActiveImpulse>> ExecuteFrontierAsync(
        CauseId cause, int hopDepth, ReadOnlyMemory<ActivatedTarget> targets, CancellationToken ct)
    {
        var next = new List<ActiveImpulse>();
        if (targets.Length == 1)
        {
            var single = targets.Span[0];
            var emitted = await _runtime.ExecuteAsync(single.NeuronId, single.Signals, ct);
            await PublishAndCollectAsync(cause, hopDepth, single, emitted, next, ct);
            return next;
        }

        var tasks = new Task<IReadOnlyList<Signal>>[targets.Length];
        for (var i = 0; i < targets.Length; i++) { tasks[i] = _runtime.ExecuteAsync(targets.Span[i].NeuronId, targets.Span[i].Signals, ct).AsTask(); }
        var results = await Task.WhenAll(tasks);
        for (var i = 0; i < targets.Length; i++) { await PublishAndCollectAsync(cause, hopDepth, targets.Span[i], results[i], next, ct); }
        return next;
    }

    private async ValueTask PublishAndCollectAsync(
        CauseId cause, int hopDepth, ActivatedTarget target, IReadOnlyList<Signal> emitted, List<ActiveImpulse> next, CancellationToken ct)
    {
        _state.RecordNeuronExecution(cause, hopDepth, target.NeuronId, target.Signals.Span, emitted);
        if (_runtime.TryGetMountedNeuron(target.NeuronId, out var mounted) && mounted is BrainNeuron brainNeuron)
        {
            var span = target.Signals.Span;
            for (var i = 0; i < span.Length; i++) { _state.RecordSubBrainCause(cause, brainNeuron.Region, CauseHasher.FromSignal(span[i])); }
        }

        for (var s = 0; s < emitted.Count; s++)
        {
            var impulse = new Impulse<Signal>(cause, target.NeuronId, emitted[s]);
            await _stream.PublishAsync(Id, impulse, ct);
            next.Add(new ActiveImpulse(impulse, target.Activation));
        }
    }

    private static Impulse<TReply>? TryFindReply<TReply>(List<ActiveImpulse> frontier) where TReply : Signal
    {
        for (var i = 0; i < frontier.Count; i++)
        {
            var impulse = frontier[i].Impulse;
            if (impulse.Source is not null && impulse.Signal is TReply typed)
            {
                return new Impulse<TReply>(impulse.Cause, impulse.Source, typed);
            }
        }

        return null;
    }
}
