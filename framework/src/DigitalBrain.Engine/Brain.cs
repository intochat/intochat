using System.Runtime.CompilerServices;
using DigitalBrain.Engine.Runtime;
using DigitalBrain.Engine.Serialization;
using DigitalBrain.Engine.Thinking;

namespace DigitalBrain.Engine;

public sealed class Brain : IBrain
{
    private readonly BrainOptions _options;
    private readonly IBrainEngine _engine;
    private readonly INeuronRuntime _runtime;
    private readonly ISignalStream _stream;
    private readonly EngineJsonCodec? _codec;
    private readonly bool _ownsInfrastructure;
    private int _disposed;

    public Brain(
        BrainId id,
        BrainOptions? options = null,
        IBrainEngine? engine = null,
        INeuronRuntime? neuronRuntime = null,
        ISignalStream? signalStream = null,
        bool ownsInfrastructure = true,
        EngineJsonCodec? codec = null)
    {
        if (id.IsEmpty) { throw new ArgumentException("Brain requires a valid BrainId.", nameof(id)); }
        Id = id;
        _options = options ?? new BrainOptions();
        _options.Validate();
        _engine = engine ?? new ResonanceBrainEngine(_options);
        _runtime = neuronRuntime ?? new InMemoryNeuronRuntime();
        _stream = signalStream ?? new InMemorySignalStream();
        _codec = codec;
        _ownsInfrastructure = ownsInfrastructure;
    }

    public BrainId Id { get; }

    public ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default)
        => _engine.GetSynapsesAsync(ct);

    public async ValueTask MountAsync(INeuron neuron, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        if (neuron.Id.Brain != Id)
        {
            throw new ArgumentException($"Neuron '{neuron.Id}' does not belong to brain '{Id}'.", nameof(neuron));
        }

        await _runtime.MountAsync(neuron, ct);
        await _engine.RegisterNeuronAsync(neuron.Id, ct: ct);
    }

    public async ValueTask UnmountAsync(NeuronId id, CancellationToken ct = default)
    {
        _ = await _engine.UnregisterNeuronAsync(id, ct);
        _ = await _runtime.UnmountAsync(id, ct);
    }

    public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default)
        => _engine.ConnectAsync(synapse, ct);

    public async ValueTask DisconnectAsync(SynapseId id, CancellationToken ct = default)
        => _ = await _engine.DisconnectAsync(id, ct);

    public async ValueTask<CauseId> SendAsync(Signal signal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var cause = CauseHasher.FromSignal(signal, _codec);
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
        var cause = CauseHasher.FromSignal(request, _codec);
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
        return PropagateCoreAsync(CauseHasher.FromSignal(signal, _codec), signal, ct);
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
        => _engine.LearnAsync(cause, outcome, ct);

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0 || !_ownsInfrastructure) { return; }
        await _runtime.DisposeAsync();
        await _stream.DisposeAsync();
        await _engine.DisposeAsync();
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
                var targets = await _engine.StepAsync(cause, frontier.ToArray(), hop, _options.MaxFrontier, ct);
                if (targets.IsEmpty) { break; }
                frontier = await ExecuteFrontierAsync(cause, targets, ct);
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
            var targets = await _engine.StepAsync(cause, frontier.ToArray(), hop, _options.MaxFrontier, ct);
            if (targets.IsEmpty) { return; }
            frontier = await ExecuteFrontierAsync(cause, targets, ct);
        }
    }

    private async ValueTask<List<ActiveImpulse>> ExecuteFrontierAsync(
        CauseId cause,
        ReadOnlyMemory<ActivatedTarget> targets,
        CancellationToken ct)
    {
        var next = new List<ActiveImpulse>();
        if (targets.Length == 1)
        {
            var single = targets.Span[0];
            var emitted = await _runtime.ExecuteAsync(single.NeuronId, single.Signals, ct);
            await PublishAndCollectAsync(cause, single, emitted, next, ct);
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
            await PublishAndCollectAsync(cause, targets.Span[i], results[i], next, ct);
        }

        return next;
    }

    private async ValueTask PublishAndCollectAsync(
        CauseId cause,
        ActivatedTarget target,
        IReadOnlyList<Signal> emitted,
        List<ActiveImpulse> next,
        CancellationToken ct)
    {
        for (var s = 0; s < emitted.Count; s++)
        {
            var impulse = new Impulse<Signal>(cause, target.NeuronId, emitted[s]);
            await _stream.PublishAsync(Id, impulse, ct);
            next.Add(new ActiveImpulse(impulse, target.Activation));
        }
    }
}
