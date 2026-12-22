namespace DigitalBrain.Engine.Thinking;

public sealed class CompositeBrainEngine : IBrainEngine
{
    private readonly IReadOnlyList<IBrainEngine> _engines;

    public CompositeBrainEngine(IReadOnlyList<IBrainEngine> engines)
    {
        ArgumentNullException.ThrowIfNull(engines);
        if (engines.Count == 0) { throw new ArgumentException("At least one constituent engine is required.", nameof(engines)); }
        _engines = [.. engines];
    }

    public async ValueTask RegisterNeuronAsync(NeuronId id, float? thresholdOverride = null, CancellationToken ct = default)
    {
        foreach (var engine in _engines)
        {
            await engine.RegisterNeuronAsync(id, thresholdOverride, ct);
        }
    }

    public async ValueTask<bool> UnregisterNeuronAsync(NeuronId id, CancellationToken ct = default)
    {
        var removed = false;
        foreach (var engine in _engines)
        {
            if (await engine.UnregisterNeuronAsync(id, ct)) { removed = true; }
        }
        return removed;
    }

    public async ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(synapse);
        foreach (var engine in _engines)
        {
            await engine.ConnectAsync(synapse, ct);
        }
    }

    public async ValueTask<bool> DisconnectAsync(SynapseId id, CancellationToken ct = default)
    {
        var removed = false;
        foreach (var engine in _engines)
        {
            if (await engine.DisconnectAsync(id, ct)) { removed = true; }
        }
        return removed;
    }

    public async ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default)
    {
        var byId = new Dictionary<SynapseId, ISynapse>();
        foreach (var engine in _engines)
        {
            var list = await engine.GetSynapsesAsync(ct);
            foreach (var synapse in list) { byId[synapse.Id] = synapse; }
        }
        return [.. byId.Values];
    }

    public async ValueTask<ReadOnlyMemory<ActivatedTarget>> StepAsync(
        CauseId cause,
        ReadOnlyMemory<ActiveImpulse> impulses,
        int hopDepth,
        int maxFrontier,
        CancellationToken ct = default)
    {
        if (maxFrontier <= 0) { return ReadOnlyMemory<ActivatedTarget>.Empty; }
        var merged = new Dictionary<NeuronId, (float Activation, List<Signal> Signals)>();
        foreach (var engine in _engines)
        {
            var targets = await engine.StepAsync(cause, impulses, hopDepth, maxFrontier, ct);
            MergeTargets(targets.Span, merged);
        }
        if (merged.Count == 0) { return ReadOnlyMemory<ActivatedTarget>.Empty; }
        return merged
            .OrderByDescending(static kv => kv.Value.Activation)
            .ThenBy(static kv => kv.Key.ToString(), StringComparer.Ordinal)
            .Take(maxFrontier)
            .Select(static kv => new ActivatedTarget(kv.Key, kv.Value.Activation, kv.Value.Signals.ToArray()))
            .ToArray();
    }

    public async ValueTask LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct = default)
    {
        foreach (var engine in _engines)
        {
            await engine.LearnAsync(cause, outcome, ct);
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var engine in _engines)
        {
            await engine.DisposeAsync();
        }
    }

    private static void MergeTargets(
        ReadOnlySpan<ActivatedTarget> targets,
        Dictionary<NeuronId, (float Activation, List<Signal> Signals)> merged)
    {
        foreach (var target in targets)
        {
            if (merged.TryGetValue(target.NeuronId, out var existing))
            {
                AddSignals(target.Signals.Span, existing.Signals);
                merged[target.NeuronId] = (existing.Activation + target.Activation, existing.Signals);
            }
            else
            {
                var signals = new List<Signal>(target.Signals.Length);
                AddSignals(target.Signals.Span, signals);
                merged[target.NeuronId] = (target.Activation, signals);
            }
        }
    }

    private static void AddSignals(ReadOnlySpan<Signal> source, List<Signal> destination)
    {
        for (var i = 0; i < source.Length; i++) { destination.Add(source[i]); }
    }
}
