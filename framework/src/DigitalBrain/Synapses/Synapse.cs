using System.Text.Json.Serialization;

namespace DigitalBrain;

public sealed record NeuronSelector(
    string? Type = null,
    string? Key = null,
    Embedding? NearMeaning = null,
    float MinSimilarity = 0f)
{
    public static NeuronSelector Any { get; } = new();

    public static NeuronSelector For(NeuronId id) => new(id.Type, id.Key);

    public static NeuronSelector ForAddress(string type, string key) => new(type, key);

    public static NeuronSelector ForType(string type) => new(type);

    public static NeuronSelector Near(Embedding meaning, float minSimilarity)
    {
        ArgumentNullException.ThrowIfNull(meaning);
        return new NeuronSelector(NearMeaning: meaning, MinSimilarity: Math.Clamp(minSimilarity, -1f, 1f));
    }

    [JsonIgnore]
    public bool MatchesExternal => Type is null && Key is null && NearMeaning is null;

    public bool Matches(NeuronId id, Embedding? meaning = null)
        => (Type is null || string.Equals(id.Type, Type, StringComparison.Ordinal))
            && (Key is null || string.Equals(id.Key, Key, StringComparison.Ordinal))
            && (NearMeaning is null || NearMeaning.Matches(meaning, MinSimilarity));
}

public readonly record struct SynapseContext(
    SignalEnvelope Stimulus,
    float SourceActivation,
    NeuronDescriptor Target,
    int HopDepth);

public readonly record struct SynapseEffect(
    float Current = 0f,
    bool Veto = false,
    bool RecordPlasticity = false)
{
    public static SynapseEffect None => default;

    public static SynapseEffect Block => new(Veto: true);

    public static SynapseEffect Conduct(float current, bool plastic = false)
        => new(current, false, plastic);
}

public interface ISynapse
{
    SynapseId Id { get; }

    NeuronSelector Source { get; }

    NeuronSelector Target { get; }

    SynapseEffect Evaluate(in SynapseContext context);

    ISynapse Reinforce(float outcome, float eligibility, float learningRate) => this;
}

public sealed record Synapse : ISynapse
{
    [JsonConstructor]
    public Synapse(
        SynapseId id,
        NeuronSelector source,
        NeuronSelector target,
        float baseWeight,
        float learnedDelta = 0f,
        bool plastic = false,
        string? signalType = null)
    {
        if (string.IsNullOrEmpty(id.Value)) { throw new ArgumentException("Synapse requires a valid SynapseId.", nameof(id)); }
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        if (!float.IsFinite(baseWeight) || MathF.Abs(baseWeight) <= DgiMath.Epsilon || baseWeight < -1f || baseWeight > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(baseWeight), "BaseWeight must be a non-zero finite value in [-1, 1].");
        }

        if (!float.IsFinite(learnedDelta)) { throw new ArgumentOutOfRangeException(nameof(learnedDelta)); }
        Id = id;
        Source = source;
        Target = target;
        BaseWeight = baseWeight;
        LearnedDelta = Math.Clamp(learnedDelta, -2f, 2f);
        Plastic = plastic;
        SignalType = signalType;
    }

    public SynapseId Id { get; }

    public NeuronSelector Source { get; }

    public NeuronSelector Target { get; }

    public float BaseWeight { get; }

    public float LearnedDelta { get; }

    public bool Plastic { get; }

    public string? SignalType { get; }

    [JsonIgnore]
    public float EffectiveWeight => Math.Clamp(BaseWeight + LearnedDelta, -1f, 1f);

    public SynapseEffect Evaluate(in SynapseContext context)
    {
        if (SignalType is not null && !string.Equals(context.Stimulus.SignalType, SignalType, StringComparison.Ordinal))
        {
            return SynapseEffect.None;
        }

        var current = context.SourceActivation * EffectiveWeight;
        return MathF.Abs(current) <= DgiMath.Epsilon ? SynapseEffect.None : SynapseEffect.Conduct(current, Plastic);
    }

    public ISynapse Reinforce(float outcome, float eligibility, float learningRate)
    {
        if (!Plastic) { return this; }
        var step = learningRate * outcome * eligibility * (1f - MathF.Abs(EffectiveWeight));
        var nextEffective = Math.Clamp(EffectiveWeight + step, -1f, 1f);
        var nextDelta = nextEffective - BaseWeight;
        return MathF.Abs(nextDelta - LearnedDelta) <= DgiMath.Epsilon
            ? this
            : new Synapse(Id, Source, Target, BaseWeight, nextDelta, Plastic, SignalType);
    }
}

public sealed record VetoSynapse : ISynapse
{
    [JsonConstructor]
    public VetoSynapse(SynapseId id, NeuronSelector source, NeuronSelector target, string? signalType = null)
    {
        if (string.IsNullOrEmpty(id.Value)) { throw new ArgumentException("VetoSynapse requires a valid SynapseId.", nameof(id)); }
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        Id = id;
        Source = source;
        Target = target;
        SignalType = signalType;
    }

    public SynapseId Id { get; }

    public NeuronSelector Source { get; }

    public NeuronSelector Target { get; }

    public string? SignalType { get; }

    public SynapseEffect Evaluate(in SynapseContext context)
        => SignalType is null || string.Equals(context.Stimulus.SignalType, SignalType, StringComparison.Ordinal)
            ? SynapseEffect.Block
            : SynapseEffect.None;
}
