using System.Text.Json.Serialization;

namespace DigitalBrain.Engine;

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

    public static WeightedSynapse Pin<TSignal>(
        SynapseId id,
        NeuronTarget source,
        NeuronTarget target,
        KnowledgeId? knowledge = null) where TSignal : Signal
        => new(id, source, target, baseWeight: 1f, personalDelta: 0f, isPlastic: false, signalType: SignalName.Of<TSignal>(), knowledge: knowledge);

    public static WeightedSynapse Plastic<TSignal>(
        SynapseId id,
        NeuronTarget source,
        NeuronTarget target,
        float baseWeight,
        float personalDelta = 0f,
        KnowledgeId? knowledge = null) where TSignal : Signal
        => new(id, source, target, baseWeight, personalDelta, isPlastic: true, signalType: SignalName.Of<TSignal>(), knowledge: knowledge);

    public static WeightedSynapse Inhibit<TSignal>(
        SynapseId id,
        NeuronTarget source,
        NeuronTarget target,
        float inhibitoryWeight = -0.90f,
        bool isPlastic = false,
        KnowledgeId? knowledge = null) where TSignal : Signal
        => new(id, source, target, baseWeight: -MathF.Abs(inhibitoryWeight), personalDelta: 0f, isPlastic: isPlastic, signalType: SignalName.Of<TSignal>(), knowledge: knowledge);

    public static WeightedSynapse For<TSignal>(
        SynapseId id,
        NeuronTarget source,
        NeuronTarget target,
        float baseWeight,
        float personalDelta = 0f,
        bool isPlastic = false,
        KnowledgeId? knowledge = null) where TSignal : Signal
        => new(id, source, target, baseWeight, personalDelta, isPlastic, SignalName.Of<TSignal>(), knowledge);

    public WeightedSynapse Adapt(Outcome outcome, float eligibility, float learningRate)
    {
        if (!IsPlastic || !float.IsFinite(eligibility) || eligibility <= 0f || !float.IsFinite(learningRate) || learningRate <= 0f)
        {
            return this;
        }

        var nextEffective = Math.Clamp(EffectiveWeight + (outcome.Valence * eligibility * learningRate), -1f, 1f);
        return new WeightedSynapse(Id, Source, Target, BaseWeight, nextEffective - BaseWeight, IsPlastic, SignalType, Knowledge);
    }
}
