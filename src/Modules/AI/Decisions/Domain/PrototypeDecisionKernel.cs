using IntoChat.OS.Contracts.Decisions;
using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Venn;

namespace IntoChat.OS.Modules.AI.Decisions;

internal sealed class PrototypeDecisionKernel(
    IMemoryEmbedder? embedder = null,
    ProcrustesCompassAligner? aligner = null,
    TimeProvider? clock = null)
{
    private const int MaxPrecedents = 4096;
    private readonly ProcrustesCompassAligner _aligner = aligner ?? new ProcrustesCompassAligner();

    private int _cachedPrecedentVersion = -1;
    private SimdOutcomeSlab? _precedentSlab;
    private int _cachedPrototypeVersion = -1;
    private SimdOutcomeSlab? _prototypeSlab;

    public async Task<float[]> EmbedTextAsync(string contextText)
    {
        if (string.IsNullOrWhiteSpace(contextText)) { return []; }
        var raw = embedder is not null
            ? await embedder.EmbedAsync(contextText).ConfigureAwait(false)
            : HybridMemoryEmbedder.LocalDeterministicEmbed(contextText);
        return _aligner.Project(modelId: null, raw);
    }

    public VennSystemOneState AppendPrecedent(
        VennSystemOneState state, string domain, string contextSummary, float[] embedding, string action, double outcomeScore)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        ArgumentNullException.ThrowIfNull(embedding);
        if (embedding.Length == 0) { throw new ArgumentException("Embedding vector must be non-empty.", nameof(embedding)); }

        var existing = state.Precedents ?? [];
        if (existing.Length > 0 && existing[0].Embedding.Length != embedding.Length)
        {
            PrototypeMath.BuildTag(existing[0].Embedding.Length).EnsureCompatible(PrototypeMath.BuildTag(embedding.Length));
        }

        var entry = new VennPrecedent(
            Id: Guid.NewGuid().ToString("N"),
            Domain: string.IsNullOrWhiteSpace(domain) ? "default" : domain.Trim(),
            ContextSummary: contextSummary ?? string.Empty,
            Embedding: PrototypeMath.Normalize(embedding),
            Action: action.Trim(),
            OutcomeScore: Math.Clamp(outcomeScore, -1.0, 1.0),
            RecordedAt: clock?.GetUtcNow() ?? default);

        var updated = existing.Length >= MaxPrecedents
            ? [.. existing.Skip(existing.Length - MaxPrecedents + 1), entry]
            : (VennPrecedent[])[.. existing, entry];

        _cachedPrecedentVersion = -1;
        return state with { Version = state.Version + 1, Precedents = updated };
    }

    public VennSystemOneState CompilePrototypes(VennSystemOneState state, double? abstentionThreshold)
    {
        var precedents = state.Precedents ?? [];
        var threshold = abstentionThreshold is { } t ? Math.Clamp(t, 0.05, 0.99) : state.AbstentionThreshold;
        var prototypes = precedents
            .GroupBy(static p => p.Action, StringComparer.Ordinal)
            .Select(static g => PrototypeMath.ComputeRewardWeightedPrototype(g.Key, [.. g], g.First().Embedding.Length))
            .OfType<VennClassPrototype>()
            .ToArray();

        _cachedPrototypeVersion = -1;
        return state with { Version = state.Version + 1, CompiledVersion = state.Version + 1, AbstentionThreshold = threshold, Prototypes = prototypes };
    }

    public VennChoiceResult Choose(VennSystemOneState state, float[] queryEmbedding, string[]? candidateActions)
    {
        ArgumentNullException.ThrowIfNull(queryEmbedding);
        var prototypes = state.Prototypes ?? [];
        if (prototypes.Length == 0 || queryEmbedding.Length == 0)
        {
            return new VennChoiceResult(null, 0.0, Abstained: true, new Dictionary<string, double>());
        }

        var slab = EnsurePrototypeSlab(state, prototypes);
        var query = AlignAndNormalizeQuery(queryEmbedding, slab.Dimensions);
        var hits = slab.ScoreTopK(query, slab.Count, PrototypeMath.BuildTag(slab.Dimensions));
        return PrototypeMath.SelectBestPrototypeHit(hits, candidateActions, state.AbstentionThreshold);
    }

    public VennScoreResult Score(VennSystemOneState state, float[] queryEmbedding)
    {
        ArgumentNullException.ThrowIfNull(queryEmbedding);
        var precedents = state.Precedents ?? [];
        if (precedents.Length == 0 || queryEmbedding.Length == 0) { return new VennScoreResult(0.0, 0.0, Abstained: true, 0); }

        var slab = EnsurePrecedentSlab(state, precedents);
        var query = AlignAndNormalizeQuery(queryEmbedding, slab.Dimensions);
        var (weightedScore, maxSim, matchedCount) = slab.ScoreWeightedOutcome(query, minSimilarity: 0.2f, PrototypeMath.BuildTag(slab.Dimensions));
        return matchedCount == 0 || maxSim < state.AbstentionThreshold
            ? new VennScoreResult(0.0, maxSim, Abstained: true, precedents.Length)
            : new VennScoreResult(weightedScore, maxSim, Abstained: false, precedents.Length);
    }

    public VennNoulResult Noul(VennSystemOneState state, float[] queryEmbedding, string positiveAction)
    {
        var choice = Choose(state, queryEmbedding, null);
        if (choice.Abstained || !choice.Scores.TryGetValue(positiveAction, out var rawSim))
        {
            return new VennNoulResult(Positive: false, Probability: 0.5, Abstained: true);
        }

        var prob = Math.Clamp((rawSim + 1.0) * 0.5, 0.0, 1.0);
        return new VennNoulResult(Positive: string.Equals(choice.ChosenAction, positiveAction, StringComparison.Ordinal), Probability: prob, Abstained: false);
    }

    private SimdOutcomeSlab EnsurePrecedentSlab(VennSystemOneState state, VennPrecedent[] precedents)
    {
        if (_precedentSlab is not null && _cachedPrecedentVersion == state.Version) { return _precedentSlab; }
        var dim = precedents[0].Embedding.Length;
        var tag = PrototypeMath.BuildTag(dim);
        var slab = new SimdOutcomeSlab(tag, Math.Max(16, precedents.Length));
        foreach (var p in precedents) { if (p.Embedding.Length == dim) { slab.Add(p.Embedding, p.Action, p.OutcomeScore, tag); } }
        _precedentSlab = slab;
        _cachedPrecedentVersion = state.Version;
        return slab;
    }

    private SimdOutcomeSlab EnsurePrototypeSlab(VennSystemOneState state, VennClassPrototype[] prototypes)
    {
        if (_prototypeSlab is not null && _cachedPrototypeVersion == state.CompiledVersion) { return _prototypeSlab; }
        var dim = prototypes[0].Centroid.Length;
        var tag = PrototypeMath.BuildTag(dim);
        var slab = new SimdOutcomeSlab(tag, Math.Max(8, prototypes.Length));
        foreach (var proto in prototypes) { if (proto.Centroid.Length == dim) { slab.Add(proto.Centroid, proto.Action, proto.MeanOutcome, tag); } }
        _prototypeSlab = slab;
        _cachedPrototypeVersion = state.CompiledVersion;
        return slab;
    }

    private float[] AlignAndNormalizeQuery(float[] queryEmbedding, int expectedDimensions)
        => queryEmbedding.Length == expectedDimensions
            ? PrototypeMath.Normalize(queryEmbedding)
            : expectedDimensions == _aligner.TargetDimensions
                ? PrototypeMath.Normalize(_aligner.Project(modelId: null, queryEmbedding))
                : throw new InvalidOperationException($"VectorTag Dimensions mismatch: expected {expectedDimensions}, got {queryEmbedding.Length}.");
}
