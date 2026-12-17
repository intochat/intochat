using System.Numerics.Tensors;
using DigitalBrain.Decisions;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Memory;

namespace IntoChat.OS.Modules.AI.Venn;

[Neuron("ai.venn")]
internal sealed class VennSystemOneNeuron(
    IMemoryEmbedder? embedder = null,
    DigitalBrain.Graph.ProcrustesCompassAligner? aligner = null,
    TimeProvider? clock = null) : Neuron<VennSystemOneState>, IVennSystemOne
{
    private const int MaxPrecedents = 4096;
    private const int CurrentReaderRevision = 1;
    private readonly DigitalBrain.Graph.ProcrustesCompassAligner _aligner = aligner ?? new DigitalBrain.Graph.ProcrustesCompassAligner();

    private int _cachedPrecedentVersion = -1;
    private SimdOutcomeSlab? _precedentSlab;
    private int _cachedPrototypeVersion = -1;
    private SimdOutcomeSlab? _prototypeSlab;

    private async Task<float[]> EmbedTextAsync(string contextText)
    {
        if (string.IsNullOrWhiteSpace(contextText))
        {
            return [];
        }

        var raw = embedder is not null
            ? await embedder.EmbedAsync(contextText).ConfigureAwait(true)
            : HybridMemoryEmbedder.LocalDeterministicEmbed(contextText);
        return _aligner.Project(modelId: null, raw);
    }

    public async Task<VennSystemOneState> LearnFromText(
        string domain,
        string contextText,
        string action,
        double outcomeScore = 1.0,
        bool autoCompile = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contextText);
        var vector = await EmbedTextAsync(contextText).ConfigureAwait(true);
        var state = await RecordOutcome(domain, contextText, vector, action, outcomeScore).ConfigureAwait(true);
        return autoCompile ? await CompileHead().ConfigureAwait(true) : state;
    }

    public async Task<VennSystemOneState> RecordOutcome(
        string domain,
        string contextSummary,
        float[] embedding,
        string action,
        double outcomeScore = 1.0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        ArgumentNullException.ThrowIfNull(embedding);
        if (embedding.Length == 0)
        {
            throw new ArgumentException("Embedding vector must be non-empty.", nameof(embedding));
        }

        var existing = State.Precedents ?? [];
        if (existing.Length > 0 && existing[0].Embedding.Length != embedding.Length)
        {
            var expectedTag = BuildTag(existing[0].Embedding.Length);
            var incomingTag = BuildTag(embedding.Length);
            expectedTag.EnsureCompatible(incomingTag);
        }

        var normalized = Normalize(embedding);
        var entry = new VennPrecedent(
            Id: Guid.NewGuid().ToString("N"),
            Domain: string.IsNullOrWhiteSpace(domain) ? "default" : domain.Trim(),
            ContextSummary: contextSummary ?? string.Empty,
            Embedding: normalized,
            Action: action.Trim(),
            OutcomeScore: Math.Clamp(outcomeScore, -1.0, 1.0),
            RecordedAt: clock?.GetUtcNow() ?? default);

        var updated = existing.Length >= MaxPrecedents
            ? [.. existing.Skip(existing.Length - MaxPrecedents + 1), entry]
            : (VennPrecedent[])[.. existing, entry];

        var next = State with
        {
            Version = State.Version + 1,
            Precedents = updated,
        };

        await Save(next, new VennPrecedentRecorded(Id.FullKey(), next.Version, entry.Domain, entry.Action, entry.OutcomeScore));
        _cachedPrecedentVersion = -1;
        return next;
    }

    public async Task<VennSystemOneState> CompileHead(double? abstentionThreshold = null)
    {
        var precedents = State.Precedents ?? [];
        var threshold = abstentionThreshold is { } t ? Math.Clamp(t, 0.05, 0.99) : State.AbstentionThreshold;

        var prototypes = new List<VennClassPrototype>();
        foreach (var group in precedents.GroupBy(static p => p.Action, StringComparer.Ordinal))
        {
            var items = group.ToList();
            var prototype = ComputeRewardWeightedPrototype(group.Key, items, items[0].Embedding.Length);
            if (prototype is not null)
            {
                prototypes.Add(prototype);
            }
        }

        var next = State with
        {
            Version = State.Version + 1,
            CompiledVersion = State.Version + 1,
            AbstentionThreshold = threshold,
            Prototypes = [.. prototypes],
        };

        await Save(next, new VennHeadCompiled(Id.FullKey(), next.CompiledVersion, prototypes.Count, precedents.Length));
        _cachedPrototypeVersion = -1;
        return next;
    }

    public Task<VennChoiceResult> Choose(float[] queryEmbedding, string[]? candidateActions = null)
    {
        ArgumentNullException.ThrowIfNull(queryEmbedding);
        var prototypes = State.Prototypes ?? [];
        if (prototypes.Length == 0 || queryEmbedding.Length == 0)
        {
            return Task.FromResult(new VennChoiceResult(null, 0.0, Abstained: true, new Dictionary<string, double>()));
        }

        var slab = EnsurePrototypeSlab(prototypes);
        var sampleDim = slab.Dimensions;
        var query = queryEmbedding.Length == sampleDim
            ? Normalize(queryEmbedding)
            : sampleDim == _aligner.TargetDimensions
                ? Normalize(_aligner.Project(modelId: null, queryEmbedding))
                : throw new InvalidOperationException($"VectorTag Dimensions mismatch: expected {sampleDim}, got {queryEmbedding.Length}.");

        var hits = slab.ScoreTopK(query, slab.Count, BuildTag(sampleDim));
        var allowed = candidateActions is { Length: > 0 }
            ? candidateActions.ToHashSet(StringComparer.Ordinal)
            : null;

        var scores = new Dictionary<string, double>(hits.Length, StringComparer.Ordinal);
        string? bestAction = null;
        var bestScore = double.NegativeInfinity;

        foreach (var hit in hits)
        {
            if (allowed is not null && !allowed.Contains(hit.Action))
            {
                continue;
            }

            var sim = (double)hit.Similarity;
            scores[hit.Action] = sim;
            if (sim > bestScore)
            {
                bestScore = sim;
                bestAction = hit.Action;
            }
        }

        if (bestAction is null || bestScore < State.AbstentionThreshold)
        {
            return Task.FromResult(new VennChoiceResult(null, Math.Max(0.0, bestScore), Abstained: true, scores));
        }

        return Task.FromResult(new VennChoiceResult(bestAction, bestScore, Abstained: false, scores));
    }

    public async Task<VennChoiceResult> ChooseForText(string contextText, string[]? candidateActions = null)
    {
        var vector = await EmbedTextAsync(contextText).ConfigureAwait(true);
        return await Choose(vector, candidateActions).ConfigureAwait(true);
    }

    public async Task<VennScoreResult> ScoreForText(string contextText)
    {
        var vector = await EmbedTextAsync(contextText).ConfigureAwait(true);
        return await Score(vector).ConfigureAwait(true);
    }

    public async Task<VennNoulResult> NoulForText(string contextText, string positiveAction)
    {
        var vector = await EmbedTextAsync(contextText).ConfigureAwait(true);
        return await Noul(vector, positiveAction).ConfigureAwait(true);
    }

    public Task<VennScoreResult> Score(float[] queryEmbedding)
    {
        ArgumentNullException.ThrowIfNull(queryEmbedding);
        var precedents = State.Precedents ?? [];
        if (precedents.Length == 0 || queryEmbedding.Length == 0)
        {
            return Task.FromResult(new VennScoreResult(0.0, 0.0, Abstained: true, 0));
        }

        var slab = EnsurePrecedentSlab(precedents);
        var sampleDim = slab.Dimensions;
        var query = AlignAndNormalizeQuery(queryEmbedding, sampleDim);

        var (weightedScore, maxSim, matchedCount) = slab.ScoreWeightedOutcome(query, minSimilarity: 0.2f, BuildTag(sampleDim));
        if (matchedCount == 0 || maxSim < State.AbstentionThreshold)
        {
            return Task.FromResult(new VennScoreResult(0.0, maxSim, Abstained: true, precedents.Length));
        }

        return Task.FromResult(new VennScoreResult(weightedScore, maxSim, Abstained: false, precedents.Length));
    }

    public async Task<VennNoulResult> Noul(float[] queryEmbedding, string positiveAction)
    {
        var choice = await Choose(queryEmbedding);
        if (choice.Abstained || !choice.Scores.TryGetValue(positiveAction, out var rawSim))
        {
            return new VennNoulResult(Positive: false, Probability: 0.5, Abstained: true);
        }

        var prob = Math.Clamp((rawSim + 1.0) * 0.5, 0.0, 1.0);
        return new VennNoulResult(Positive: string.Equals(choice.ChosenAction, positiveAction, StringComparison.Ordinal), Probability: prob, Abstained: false);
    }

    public Task<VennSystemOneState> ReadStatus() => Task.FromResult(State);

    private SimdOutcomeSlab EnsurePrecedentSlab(VennPrecedent[] precedents)
    {
        if (_precedentSlab is not null && _cachedPrecedentVersion == State.Version)
        {
            return _precedentSlab;
        }

        var dim = precedents[0].Embedding.Length;
        var tag = BuildTag(dim);
        var slab = new SimdOutcomeSlab(tag, Math.Max(16, precedents.Length));
        foreach (var p in precedents)
        {
            if (p.Embedding.Length != dim)
            {
                continue;
            }

            slab.Add(p.Embedding, p.Action, p.OutcomeScore, tag);
        }

        _precedentSlab = slab;
        _cachedPrecedentVersion = State.Version;
        return slab;
    }

    private SimdOutcomeSlab EnsurePrototypeSlab(VennClassPrototype[] prototypes)
    {
        if (_prototypeSlab is not null && _cachedPrototypeVersion == State.CompiledVersion)
        {
            return _prototypeSlab;
        }

        var dim = prototypes[0].Centroid.Length;
        var tag = BuildTag(dim);
        var slab = new SimdOutcomeSlab(tag, Math.Max(8, prototypes.Length));
        foreach (var proto in prototypes)
        {
            if (proto.Centroid.Length != dim)
            {
                continue;
            }

            slab.Add(proto.Centroid, proto.Action, proto.MeanOutcome, tag);
        }

        _prototypeSlab = slab;
        _cachedPrototypeVersion = State.CompiledVersion;
        return slab;
    }

    private float[] AlignAndNormalizeQuery(float[] queryEmbedding, int expectedDimensions)
        => queryEmbedding.Length == expectedDimensions
            ? Normalize(queryEmbedding)
            : expectedDimensions == _aligner.TargetDimensions
                ? Normalize(_aligner.Project(modelId: null, queryEmbedding))
                : throw new InvalidOperationException($"VectorTag Dimensions mismatch: expected {expectedDimensions}, got {queryEmbedding.Length}.");

    private static VennClassPrototype? ComputeRewardWeightedPrototype(
        string action,
        IReadOnlyList<VennPrecedent> precedents,
        int dimensions)
    {
        var centroidSum = new float[dimensions];
        var totalRewardWeight = 0.0;
        var outcomeSum = 0.0;

        foreach (var precedent in precedents)
        {
            if (precedent.Embedding.Length != dimensions)
            {
                continue;
            }

            var rewardWeight = (float)Math.Max(0.1, precedent.OutcomeScore);
            TensorPrimitives.MultiplyAdd(precedent.Embedding.AsSpan(), rewardWeight, centroidSum.AsSpan(), centroidSum.AsSpan());
            totalRewardWeight += rewardWeight;
            outcomeSum += precedent.OutcomeScore;
        }

        if (totalRewardWeight <= 0)
        {
            return null;
        }

        TensorPrimitives.Multiply(centroidSum.AsSpan(), (float)(1.0 / totalRewardWeight), centroidSum.AsSpan());
        SimdOutcomeSlab.NormalizeInPlace(centroidSum);

        return new VennClassPrototype(
            Action: action,
            Centroid: centroidSum,
            SampleCount: precedents.Count,
            MeanOutcome: outcomeSum / precedents.Count);
    }

    private static VectorTag BuildTag(int dimensions)
        => new("venn-local", CurrentReaderRevision, $"aligned-{dimensions}", dimensions, ["text"]);

    private static float[] Normalize(float[] vector)
    {
        var result = (float[])vector.Clone();
        var norm = TensorPrimitives.Norm(result);
        if (norm > 1e-6f)
        {
            TensorPrimitives.Divide(result.AsSpan(), norm, result.AsSpan());
        }

        return result;
    }
}
