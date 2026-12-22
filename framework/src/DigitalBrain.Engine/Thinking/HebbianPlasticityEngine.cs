using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Engine.Synapses;

namespace DigitalBrain.Engine.Thinking;

public sealed class HebbianPlasticityEngine : IBrainEngine
{
    private readonly IBrainEngine _inner;
    private readonly BrainOptions _options;
    private readonly int _shortcutWindow;
    private readonly float _shortcutGain;
    private readonly float _detourDecayMultiplier;
    private readonly Lock _gate = new();
    private readonly Dictionary<CauseId, List<CausalActivation>> _traces = [];
    private readonly Queue<CauseId> _traceOrder = new();

    public HebbianPlasticityEngine(
        BrainOptions? options = null,
        IBrainEngine? inner = null,
        int shortcutWindow = 3,
        float shortcutGain = 8f,
        float detourDecayMultiplier = 1.5f)
    {
        if (shortcutWindow < 2 || shortcutWindow > 16) { throw new ArgumentOutOfRangeException(nameof(shortcutWindow)); }
        if (!float.IsFinite(shortcutGain) || shortcutGain <= 0f) { throw new ArgumentOutOfRangeException(nameof(shortcutGain)); }
        if (!float.IsFinite(detourDecayMultiplier) || detourDecayMultiplier < 0f) { throw new ArgumentOutOfRangeException(nameof(detourDecayMultiplier)); }

        _options = options ?? new BrainOptions();
        _options.Validate();
        _inner = inner ?? new ResonanceBrainEngine(_options);
        _shortcutWindow = shortcutWindow;
        _shortcutGain = shortcutGain;
        _detourDecayMultiplier = detourDecayMultiplier;
    }

    public ValueTask RegisterNeuronAsync(NeuronId id, float? thresholdOverride = null, CancellationToken ct = default)
        => _inner.RegisterNeuronAsync(id, thresholdOverride, ct);

    public ValueTask<bool> UnregisterNeuronAsync(NeuronId id, CancellationToken ct = default)
        => _inner.UnregisterNeuronAsync(id, ct);

    public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default)
        => _inner.ConnectAsync(synapse, ct);

    public ValueTask<bool> DisconnectAsync(SynapseId id, CancellationToken ct = default)
        => _inner.DisconnectAsync(id, ct);

    public ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default)
        => _inner.GetSynapsesAsync(ct);

    public IReadOnlyList<CausalActivation> GetCausalChain(CauseId cause)
    {
        lock (_gate) { return _traces.TryGetValue(cause, out var chain) ? [.. chain] : []; }
    }

    public async ValueTask<ReadOnlyMemory<ActivatedTarget>> StepAsync(
        CauseId cause, ReadOnlyMemory<ActiveImpulse> impulses, int hopDepth, int maxFrontier, CancellationToken ct = default)
    {
        var result = await _inner.StepAsync(cause, impulses, hopDepth, maxFrontier, ct);
        if (!result.IsEmpty) { RecordActivations(cause, hopDepth, result.Span); }
        return result;
    }

    public async ValueTask LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct = default)
    {
        await _inner.LearnAsync(cause, outcome, ct);
        if (outcome.Valence <= 0f) { return; }

        CausalActivation[] chain;
        lock (_gate)
        {
            if (!_traces.TryGetValue(cause, out var recorded) || recorded.Count < 2) { return; }
            chain = [.. recorded];
        }

        await ApplyCausalShortcutsAsync(chain, outcome, ct);
    }

    public async ValueTask ApplyMexicanHatAsync(
        IReadOnlyDictionary<NeuronId, float[]> coordinates,
        MexicanHatOptions? options = null,
        bool useCosine = false,
        CancellationToken ct = default)
    {
        var synapses = HexagonalGridPlasticity.BuildHexagonalSynapses(coordinates, options, useCosine);
        for (var i = 0; i < synapses.Length; i++)
        {
            await _inner.ConnectAsync(synapses[i], ct);
        }
    }

    public ValueTask DisposeAsync() => _inner.DisposeAsync();

    private void RecordActivations(CauseId cause, int hopDepth, ReadOnlySpan<ActivatedTarget> targets)
    {
        lock (_gate)
        {
            if (!_traces.TryGetValue(cause, out var chain))
            {
                chain = [];
                _traces[cause] = chain;
                _traceOrder.Enqueue(cause);
                while (_traceOrder.Count > _options.Learning.MaxRetainedCauses)
                {
                    _ = _traces.Remove(_traceOrder.Dequeue());
                }
            }

            if (hopDepth == 0) { chain.Clear(); }
            for (var i = 0; i < targets.Length; i++)
            {
                chain.Add(new CausalActivation(targets[i].NeuronId, hopDepth, targets[i].Activation));
            }
        }
    }

    private async ValueTask ApplyCausalShortcutsAsync(CausalActivation[] chain, Outcome outcome, CancellationToken ct)
    {
        var existing = await _inner.GetSynapsesAsync(ct);
        var byId = new Dictionary<SynapseId, WeightedSynapse>();
        for (var i = 0; i < existing.Count; i++)
        {
            if (existing[i] is WeightedSynapse w) { byId[w.Id] = w; }
        }

        for (var i = 0; i < chain.Length; i++)
        {
            var u = chain[i];
            if (!TryFindFurthestTarget(chain, u, out var v)) { continue; }
            var shortcut = UpsertShortcut(byId, u, v, outcome.Valence);
            await _inner.ConnectAsync(shortcut, ct);

            if (shortcut.EffectiveWeight >= _options.Learning.ShortcutThreshold)
            {
                await DecayIntermediatesAsync(byId.Values, chain, u, v, outcome.Valence, ct);
            }
        }
    }

    private bool TryFindFurthestTarget(CausalActivation[] chain, CausalActivation u, out CausalActivation best)
    {
        best = default;
        var found = false;
        for (var j = 0; j < chain.Length; j++)
        {
            var candidate = chain[j];
            var deltaHop = candidate.HopDepth - u.HopDepth;
            if (deltaHop < 2 || deltaHop > _shortcutWindow || candidate.NeuronId == u.NeuronId) { continue; }
            if (!found || candidate.HopDepth > best.HopDepth)
            {
                best = candidate;
                found = true;
            }
        }

        return found;
    }

    private WeightedSynapse UpsertShortcut(
        Dictionary<SynapseId, WeightedSynapse> byId, CausalActivation u, CausalActivation v, float valence)
    {
        var deltaHop = v.HopDepth - u.HopDepth;
        var delta = _options.Learning.Rate * _shortcutGain * valence * u.Activation * v.Activation * MathF.Pow(_options.Learning.HopDecay, deltaHop);
        var id = BuildShortcutId(u.NeuronId, v.NeuronId);
        var existingDelta = byId.TryGetValue(id, out var existing) ? existing.PersonalDelta : 0f;
        var nextDelta = Math.Clamp(existingDelta + delta, 1e-4f, 1f);
        var updated = new WeightedSynapse(id, NeuronTarget.Of(u.NeuronId), NeuronTarget.Of(v.NeuronId), 0f, nextDelta, isPlastic: true);
        byId[id] = updated;
        return updated;
    }

    private async ValueTask DecayIntermediatesAsync(
        IEnumerable<WeightedSynapse> synapses,
        CausalActivation[] chain,
        CausalActivation u,
        CausalActivation v,
        float valence,
        CancellationToken ct)
    {
        var intermediates = new HashSet<NeuronId>();
        for (var i = 0; i < chain.Length; i++)
        {
            var item = chain[i];
            if (item.HopDepth > u.HopDepth && item.HopDepth < v.HopDepth) { _ = intermediates.Add(item.NeuronId); }
        }

        var sourceTarget = NeuronTarget.Of(u.NeuronId);
        var decay = _options.Learning.Rate * _detourDecayMultiplier * valence;
        foreach (var w in synapses)
        {
            if (!w.IsPlastic || w.Source != sourceTarget || !IsIntermediateTarget(w.Target, intermediates)) { continue; }
            var nextEffective = Math.Clamp(w.EffectiveWeight - decay, 0.01f, 1f);
            var nextPersonal = nextEffective - w.BaseWeight;
            var decayed = new WeightedSynapse(w.Id, w.Source, w.Target, w.BaseWeight, nextPersonal, w.IsPlastic, w.SignalType, w.Knowledge);
            await _inner.ConnectAsync(decayed, ct);
        }
    }

    private static bool IsIntermediateTarget(NeuronTarget target, HashSet<NeuronId> intermediates)
    {
        foreach (var mid in intermediates)
        {
            if (target.Matches(mid)) { return true; }
        }

        return false;
    }

    private static SynapseId BuildShortcutId(NeuronId u, NeuronId v)
    {
        var raw = $"stdp:{u.Type}:{u.Key}->{v.Type}:{v.Key}";
        if (raw.Length <= 160) { return new SynapseId(raw); }
        Span<byte> hash = stackalloc byte[32];
        _ = SHA256.HashData(Encoding.UTF8.GetBytes(raw), hash);
        return new SynapseId($"stdp:{Convert.ToHexStringLower(hash[..16])}");
    }
}
