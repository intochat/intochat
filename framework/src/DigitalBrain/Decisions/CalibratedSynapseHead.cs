using DigitalBrain.Dgi;
using DigitalBrain.Geometry;

namespace DigitalBrain.Decisions;

public readonly record struct VennAbersInterval(float LowerP0, float UpperP1)
{
    public float MeanConfidence => (LowerP0 + UpperP1) * 0.5f;

    public float EpistemicDisagreement => MathF.Max(0f, UpperP1 - LowerP0);

    public bool ShouldAbstain(float minLowerConfidence = 0.55f, float maxDisagreement = 0.18f)
        => LowerP0 < minLowerConfidence || EpistemicDisagreement > maxDisagreement;
}

public sealed record VennCalibrationSample(float[] GaugeVector384, bool PositiveOutcome);

public sealed class CalibratedSynapseHead : IDgiSynapse
{
    private readonly float[] _positiveCentroid;
    private readonly float[] _negativeCentroid;
    private readonly float _temperature;
    private readonly float _minLowerConfidence;
    private readonly float _maxDisagreement;

    public CalibratedSynapseHead(
        string id,
        NeuronSelector from,
        NeuronSelector to,
        float[] positiveCentroid,
        float[] negativeCentroid,
        float baseWeight = 0.85f,
        float temperature = 0.25f,
        float minLowerConfidence = 0.55f,
        float maxDisagreement = 0.18f,
        AuthorityRing ring = AuthorityRing.OwnerTrusted,
        string? packId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        Id = id;
        From = from;
        To = to;
        PackId = packId;
        Ring = ring;
        Polarity = SynapsePolarity.Excitatory;
        Plasticity = PlasticityMode.ThreeFactorVerified;
        BaseWeight = Math.Clamp(baseWeight, 0.05f, 1f);
        _positiveCentroid = (float[])positiveCentroid.Clone();
        _negativeCentroid = (float[])negativeCentroid.Clone();
        SimdVectorMath.NormalizeInPlace(_positiveCentroid);
        SimdVectorMath.NormalizeInPlace(_negativeCentroid);
        _temperature = MathF.Max(0.05f, temperature);
        _minLowerConfidence = minLowerConfidence;
        _maxDisagreement = maxDisagreement;
    }

    public string Id { get; }

    public string? PackId { get; }

    public NeuronSelector From { get; }

    public NeuronSelector To { get; }

    public SynapsePolarity Polarity { get; }

    public AuthorityRing Ring { get; }

    public PlasticityMode Plasticity { get; }

    public float BaseWeight { get; }

    public float DeltaWeight { get; set; }

    public VennAbersInterval ScoreInterval(ReadOnlySpan<float> stimulusGauge384)
    {
        if (stimulusGauge384.IsEmpty) { return new VennAbersInterval(0f, 1f); }
        var posCos = SimdVectorMath.CosineSimilarity(stimulusGauge384, _positiveCentroid);
        var negCos = SimdVectorMath.CosineSimilarity(stimulusGauge384, _negativeCentroid);
        var margin = (posCos - negCos) / _temperature;
        var hypNeg = Sigmoid(margin - 0.35f);
        var hypPos = Sigmoid(margin + 0.35f);
        return new VennAbersInterval(MathF.Min(hypNeg, hypPos), MathF.Max(hypNeg, hypPos));
    }

    public ValueTask<SynapseConduction> EvaluateAsync(
        SignalEnvelope stimulus,
        float preActivation,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var interval = ScoreInterval(stimulus.SemanticGauge384.Span);
        if (interval.ShouldAbstain(_minLowerConfidence, _maxDisagreement))
        {
            return ValueTask.FromResult(SynapseConduction.Silent);
        }

        var effectiveWeight = Math.Clamp(BaseWeight + DeltaWeight, -1f, 1f);
        return ValueTask.FromResult(SynapseConduction.Pass(preActivation * effectiveWeight * interval.LowerP0));
    }

    public static CalibratedSynapseHead Compile(
        string id,
        NeuronSelector from,
        NeuronSelector to,
        IReadOnlyList<VennCalibrationSample> samples,
        float minLowerConfidence = 0.55f,
        float maxDisagreement = 0.18f,
        string? packId = null)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (samples.Count == 0) { throw new ArgumentException("At least one calibration sample is required.", nameof(samples)); }
        var dims = samples[0].GaugeVector384.Length;
        var pos = new float[dims];
        var neg = new float[dims];
        foreach (var sample in samples)
        {
            var bucket = sample.PositiveOutcome ? pos : neg;
            for (var i = 0; i < dims; i++) { bucket[i] += sample.GaugeVector384[i]; }
        }

        return new CalibratedSynapseHead(id, from, to, pos, neg, minLowerConfidence: minLowerConfidence, maxDisagreement: maxDisagreement, packId: packId);
    }

    private static float Sigmoid(float x) => 1f / (1f + MathF.Exp(-Math.Clamp(x, -16f, 16f)));
}
