using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DigitalBrain.Engine.Physics;
using DigitalBrain.Engine.Runtime;
using DigitalBrain.Engine.Serialization;
using DigitalBrain.Engine.State;

namespace DigitalBrain.Engine;

public sealed class Brain : IBrain
{
    private readonly BrainOptions _options;
    private readonly BrainState _state;
    private readonly IBrainEngine _engine;
    private readonly INeuronRuntime _runtime;
    private readonly ISignalStream _stream;
    private readonly bool _ownsInfrastructure;
    private int _disposed;

    public Brain(
        BrainId id,
        BrainOptions? options = null,
        IBrainEngine? engine = null,
        INeuronRuntime? neuronRuntime = null,
        ISignalStream? signalStream = null,
        bool ownsInfrastructure = true)
    {
        if (id.IsEmpty) { throw new ArgumentException("Brain requires a valid BrainId.", nameof(id)); }
        Id = id;
        _options = options ?? new BrainOptions();
        _options.Validate();
        _state = new BrainState(id, _options);
        _engine = engine ?? new ResonanceEngine(_options);
        _runtime = neuronRuntime ?? new InMemoryNeuronRuntime();
        _stream = signalStream ?? new InMemorySignalStream();
        _ownsInfrastructure = ownsInfrastructure;
    }

    public BrainId Id { get; }
    public BrainState State => _state;

    public ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default)
        => ValueTask.FromResult(_state.GetSynapses());

    public async ValueTask MountAsync(INeuron neuron, CancellationToken ct = default)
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

    public async ValueTask<CauseId> SendAsync(Signal signal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var cause = CauseHasher.FromSignal(signal);
        await foreach (var _ in PropagateCoreAsync(cause, signal, ct))
        {
        }

        return cause;
    }

    public async ValueTask<Impulse<TReply>> AskAsync<TReply>(
        Signal request,
        CancellationToken ct = default) where TReply : Signal
    {
        ArgumentNullException.ThrowIfNull(request);
        var cause = CauseHasher.FromSignal(request);
        Impulse<TReply>? reply = null;

        await foreach (var impulse in PropagateCoreAsync(cause, request, ct))
        {
            if (reply is null && impulse.Source is not null && impulse.Signal is TReply typed)
            {
                reply = new Impulse<TReply>(impulse.Cause, impulse.Source, typed);
            }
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

    public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(
        NeuronTarget source,
        CancellationToken ct = default) where TSignal : Signal
        => _stream.SubscribeAsync<TSignal>(Id, source, ct);

    public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(
        INeuron source,
        CancellationToken ct = default) where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(source);
        return _stream.SubscribeAsync<TSignal>(Id, (NeuronTarget)source.Id, ct);
    }

    public ValueTask LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct = default)
    {
        _ = _engine.Learn(_state, cause, outcome);
        return ValueTask.CompletedTask;
    }

    public ValueTask<IReadOnlyList<SynapseId>> LearnWithDirtyAsync(
        CauseId cause,
        Outcome outcome,
        CancellationToken ct = default)
        => ValueTask.FromResult(_engine.Learn(_state, cause, outcome));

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

    private async ValueTask DrainRemainingHopsAsync(
        CauseId cause,
        List<ActiveImpulse> frontier,
        int startHop,
        CancellationToken ct)
    {
        for (var hop = startHop; hop < _options.MaxHops && frontier.Count > 0; hop++)
        {
            var targets = _engine.EvaluateStep(_state, cause, CollectionsMarshal.AsSpan(frontier), hop, _options.MaxFrontier);
            if (targets.IsEmpty) { return; }
            frontier = await ExecuteFrontierAsync(cause, hop, targets, ct);
        }
    }

    private async ValueTask<List<ActiveImpulse>> ExecuteFrontierAsync(
        CauseId cause,
        int hopDepth,
        ReadOnlyMemory<ActivatedTarget> targets,
        CancellationToken ct)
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
        for (var i = 0; i < targets.Length; i++)
        {
            var target = targets.Span[i];
            tasks[i] = _runtime.ExecuteAsync(target.NeuronId, target.Signals, ct).AsTask();
        }

        var results = await Task.WhenAll(tasks);
        for (var i = 0; i < targets.Length; i++)
        {
            await PublishAndCollectAsync(cause, hopDepth, targets.Span[i], results[i], next, ct);
        }

        return next;
    }

    private async ValueTask PublishAndCollectAsync(
        CauseId cause,
        int hopDepth,
        ActivatedTarget target,
        IReadOnlyList<Signal> emitted,
        List<ActiveImpulse> next,
        CancellationToken ct)
    {
        _state.RecordNeuronExecution(cause, hopDepth, target.NeuronId, target.Signals.Span, emitted);
        for (var s = 0; s < emitted.Count; s++)
        {
            var impulse = new Impulse<Signal>(cause, target.NeuronId, emitted[s]);
            await _stream.PublishAsync(Id, impulse, ct);
            next.Add(new ActiveImpulse(impulse, target.Activation));
        }
    }
}
