using DigitalBrain.Engine.Synapses;

namespace DigitalBrain.Engine.Thinking;

public sealed record MexicanHatOptions
{
    public float ExcitationRadius { get; init; } = 1.2f;
    public float InhibitionRadius { get; init; } = 2.6f;
    public float ExcitationRate { get; init; } = 0.25f;
    public float InhibitionRate { get; init; } = 0.20f;
    public float MinPositiveWeight { get; init; } = 0.05f;
    public float RowExcitatoryBudget { get; init; } = 3.0f;
    public int MaxExcitatoryDegree { get; init; } = 6;

    public void Validate()
    {
        if (!float.IsFinite(ExcitationRadius) || ExcitationRadius <= 0f) { throw new ArgumentOutOfRangeException(nameof(ExcitationRadius)); }
        if (!float.IsFinite(InhibitionRadius) || InhibitionRadius <= ExcitationRadius) { throw new ArgumentOutOfRangeException(nameof(InhibitionRadius)); }
        if (!float.IsFinite(ExcitationRate) || ExcitationRate <= 0f) { throw new ArgumentOutOfRangeException(nameof(ExcitationRate)); }
        if (!float.IsFinite(InhibitionRate) || InhibitionRate < 0f) { throw new ArgumentOutOfRangeException(nameof(InhibitionRate)); }
        if (!float.IsFinite(MinPositiveWeight) || MinPositiveWeight < 0f) { throw new ArgumentOutOfRangeException(nameof(MinPositiveWeight)); }
        if (!float.IsFinite(RowExcitatoryBudget) || RowExcitatoryBudget <= 0f) { throw new ArgumentOutOfRangeException(nameof(RowExcitatoryBudget)); }
        if (MaxExcitatoryDegree <= 0) { throw new ArgumentOutOfRangeException(nameof(MaxExcitatoryDegree)); }
    }
}

public static class HexagonalGridPlasticity
{
    public static float ComputeKernelDelta(float distance, MexicanHatOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!float.IsFinite(distance) || distance <= 0f || distance > options.InhibitionRadius) { return 0f; }
        if (distance <= options.ExcitationRadius)
        {
            var ratio = distance / options.ExcitationRadius;
            return options.ExcitationRate * (1f - (ratio * ratio));
        }

        var t = (distance - options.ExcitationRadius) / (options.InhibitionRadius - options.ExcitationRadius);
        return -options.InhibitionRate * MathF.Sin(MathF.PI * t);
    }

    public static float EuclideanDistance(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length != b.Length) { throw new ArgumentException("Coordinate dimensions must match."); }
        var sum = 0f;
        for (var i = 0; i < a.Length; i++)
        {
            var diff = a[i] - b[i];
            sum += diff * diff;
        }

        return MathF.Sqrt(sum);
    }

    public static float CosineDistance(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length != b.Length) { throw new ArgumentException("Coordinate dimensions must match."); }
        var dot = 0f;
        var normA = 0f;
        var normB = 0f;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }

        if (normA <= 0f || normB <= 0f) { return 1f; }
        var similarity = Math.Clamp(dot / (MathF.Sqrt(normA) * MathF.Sqrt(normB)), -1f, 1f);
        return 1f - similarity;
    }

    public static WeightedSynapse[] BuildHexagonalSynapses(
        IReadOnlyDictionary<NeuronId, float[]> coordinates,
        MexicanHatOptions? options = null,
        bool useCosine = false)
    {
        ArgumentNullException.ThrowIfNull(coordinates);
        var cfg = options ?? new MexicanHatOptions();
        cfg.Validate();

        var ordered = coordinates.Keys.OrderBy(static id => id.ToString(), StringComparer.Ordinal).ToArray();
        var results = new List<WeightedSynapse>();
        for (var i = 0; i < ordered.Length; i++)
        {
            BuildRowSynapses(ordered[i], ordered, coordinates, cfg, useCosine, results);
        }

        return [.. results.OrderBy(static s => s.Id.Value, StringComparer.Ordinal)];
    }

    public static float ComputeMeanExcitatoryDegree(
        IReadOnlyList<WeightedSynapse> synapses,
        IReadOnlyCollection<NeuronId> neurons)
    {
        ArgumentNullException.ThrowIfNull(synapses);
        ArgumentNullException.ThrowIfNull(neurons);
        if (neurons.Count == 0) { return 0f; }

        var positiveCount = 0;
        for (var i = 0; i < synapses.Count; i++)
        {
            if (synapses[i].EffectiveWeight > 0f) { positiveCount++; }
        }

        return (float)positiveCount / neurons.Count;
    }

    private static void BuildRowSynapses(
        NeuronId source,
        NeuronId[] ordered,
        IReadOnlyDictionary<NeuronId, float[]> coordinates,
        MexicanHatOptions cfg,
        bool useCosine,
        List<WeightedSynapse> results)
    {
        var positives = new List<(NeuronId Target, float Weight)>();
        var negatives = new List<(NeuronId Target, float Weight)>();
        var srcVec = coordinates[source];

        for (var j = 0; j < ordered.Length; j++)
        {
            var target = ordered[j];
            if (source == target) { continue; }
            var dist = useCosine
                ? CosineDistance(srcVec, coordinates[target])
                : EuclideanDistance(srcVec, coordinates[target]);
            var weight = Math.Clamp(ComputeKernelDelta(dist, cfg), -1f, 1f);
            if (weight >= cfg.MinPositiveWeight) { positives.Add((target, weight)); }
            else if (weight < 0f) { negatives.Add((target, weight)); }
        }

        EmitNormalizedPositives(source, positives, cfg, results);
        for (var i = 0; i < negatives.Count; i++)
        {
            results.Add(CreateGridSynapse(source, negatives[i].Target, negatives[i].Weight));
        }
    }

    private static void EmitNormalizedPositives(
        NeuronId source,
        List<(NeuronId Target, float Weight)> positives,
        MexicanHatOptions cfg,
        List<WeightedSynapse> results)
    {
        var selected = positives
            .OrderByDescending(static p => p.Weight)
            .ThenBy(static p => p.Target.ToString(), StringComparer.Ordinal)
            .Take(cfg.MaxExcitatoryDegree)
            .ToArray();

        var sum = 0f;
        for (var i = 0; i < selected.Length; i++) { sum += selected[i].Weight; }
        var scale = sum > cfg.RowExcitatoryBudget ? cfg.RowExcitatoryBudget / sum : 1f;

        for (var i = 0; i < selected.Length; i++)
        {
            var scaled = Math.Clamp(selected[i].Weight * scale, cfg.MinPositiveWeight, 1f);
            results.Add(CreateGridSynapse(source, selected[i].Target, scaled));
        }
    }

    private static WeightedSynapse CreateGridSynapse(NeuronId source, NeuronId target, float weight)
    {
        var id = new SynapseId($"mhat:{source.Type}:{source.Key}->{target.Type}:{target.Key}");
        return new WeightedSynapse(id, NeuronTarget.Of(source), NeuronTarget.Of(target), weight, 0f, isPlastic: true);
    }
}
