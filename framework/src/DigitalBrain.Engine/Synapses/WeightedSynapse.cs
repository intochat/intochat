using System.Text.Json.Serialization;

namespace DigitalBrain.Engine.Synapses;

public sealed record WeightedSynapse : ISynapse
{
    public WeightedSynapse(
        SynapseId id,
        NeuronTarget source,
        NeuronTarget target,
        float baseWeight,
        float personalDelta = 0f,
        bool isPlastic = false,
        string? signalType = null,
        KnowledgeId? knowledge = null)
    {
        ValidateArgs(id, baseWeight, personalDelta);
        Id = id;
        Source = source;
        Target = target;
        BaseWeight = baseWeight;
        PersonalDelta = personalDelta;
        IsPlastic = isPlastic;
        SignalType = string.IsNullOrWhiteSpace(signalType) ? null : signalType;
        Knowledge = knowledge is { IsEmpty: false } k ? k : null;
    }

    private static void ValidateArgs(SynapseId id, float baseWeight, float personalDelta)
    {
        if (id.IsEmpty) { throw new ArgumentException("SynapseId cannot be empty.", nameof(id)); }
        if (!float.IsFinite(baseWeight) || baseWeight < -1f || baseWeight > 1f) { throw new ArgumentOutOfRangeException(nameof(baseWeight)); }
        if (!float.IsFinite(personalDelta) || personalDelta < -2f || personalDelta > 2f) { throw new ArgumentOutOfRangeException(nameof(personalDelta)); }
        if (baseWeight == 0f && personalDelta == 0f) { throw new ArgumentException("Requires non-zero BaseWeight or PersonalDelta.", nameof(baseWeight)); }
    }

    public SynapseId Id { get; }
    public NeuronTarget Source { get; }
    public NeuronTarget Target { get; }
    public float BaseWeight { get; }
    public float PersonalDelta { get; }
    public bool IsPlastic { get; }
    public string? SignalType { get; }
    public KnowledgeId? Knowledge { get; }

    [JsonIgnore]
    public float EffectiveWeight => Math.Clamp(BaseWeight + PersonalDelta, -1f, 1f);

    public static WeightedSynapse For<TSignal>(
        SynapseId id,
        NeuronTarget source,
        NeuronTarget target,
        float baseWeight,
        float personalDelta = 0f,
        bool isPlastic = false,
        KnowledgeId? knowledge = null) where TSignal : Signal
        => new(id, source, target, baseWeight, personalDelta, isPlastic, SignalName.Of<TSignal>(), knowledge);

    public WeightedSynapse Adapt(Outcome outcome, float contribution, float learningRate)
    {
        if (!IsPlastic || !float.IsFinite(contribution) || !float.IsFinite(learningRate) || learningRate <= 0f)
        {
            return this;
        }

        var delta = outcome.Valence * contribution * learningRate;
        var nextEffective = Math.Clamp(EffectiveWeight + delta, -1f, 1f);
        var nextPersonal = nextEffective - BaseWeight;
        if (BaseWeight == 0f && nextPersonal == 0f)
        {
            nextPersonal = MathF.CopySign(1e-4f, delta != 0f ? delta : 1f);
        }

        return new WeightedSynapse(Id, Source, Target, BaseWeight, nextPersonal, IsPlastic, SignalType, Knowledge);
    }
}
