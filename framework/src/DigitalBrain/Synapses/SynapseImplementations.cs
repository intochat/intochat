using DigitalBrain.Information;
using DigitalBrain.Specifications;

namespace DigitalBrain.Synapses;

public sealed class ExcitatorySynapse : ISynapse
{
    private readonly ISignalAdapter? _adapter;

    public ExcitatorySynapse(
        string id,
        INeuronSpecification source,
        INeuronSpecification target,
        float baseWeight,
        ISignalSpecification? signalFilter = null,
        AuthorityRing ring = AuthorityRing.Owner,
        bool isPlastic = true,
        float initialLearnedDelta = 0f,
        string? knowledgePackId = null,
        ContentSlice? supportingEvidence = null,
        ISignalAdapter? adapter = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(baseWeight);

        Id = id;
        Source = source;
        Target = target;
        SignalFilter = signalFilter ?? SignalSpecifications.Any();
        Ring = ring;
        IsPlastic = isPlastic;
        KnowledgePackId = knowledgePackId;
        SupportingEvidence = supportingEvidence;
        Weight = new SynapseWeight(Math.Clamp(baseWeight, 0.001f, 1f), initialLearnedDelta);
        _adapter = adapter;
    }

    public string Id { get; }
    public string? KnowledgePackId { get; }
    public AuthorityRing Ring { get; }
    public INeuronSpecification Source { get; }
    public INeuronSpecification Target { get; }
    public ISignalSpecification SignalFilter { get; }
    public SynapseWeight Weight { get; private set; }
    public bool IsPlastic { get; }
    public bool IsExcitatory => true;
    public bool IsExportable => true;
    public ContentSlice? SupportingEvidence { get; }

    public ValueTask<SynapseConductionResult> ConductAsync(
        SignalEnvelope stimulus,
        float preSynapticActivation,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!SignalFilter.IsSatisfiedBy(stimulus))
        {
            return ValueTask.FromResult(SynapseConductionResult.Silent);
        }

        var adapted = _adapter?.Adapt(stimulus);
        var current = preSynapticActivation * MathF.Max(0f, Weight.EffectiveWeight);
        return ValueTask.FromResult(SynapseConductionResult.Conduct(current, adapted, SupportingEvidence));
    }

    public void ApplyPlasticityOutcome(float outcomeValence, float eligibilityStrength, float learningRate)
    {
        if (!IsPlastic) { return; }
        var step = learningRate * outcomeValence * eligibilityStrength;
        Weight = Weight.WithAddedDelta(step, minEffective: 0f, maxEffective: 1f);
    }

    public SynapseDescriptor ToDescriptor()
        => new ExcitatorySynapseDescriptor(
            Id, Source, Target, SignalFilter, Weight.BaseWeight, Weight.LearnedDelta, IsPlastic, SupportingEvidence);
}

public sealed class InhibitorySynapse : ISynapse
{
    public InhibitorySynapse(
        string id,
        INeuronSpecification source,
        INeuronSpecification target,
        float negativeBaseWeight,
        ISignalSpecification? signalFilter = null,
        AuthorityRing ring = AuthorityRing.Owner,
        bool isPlastic = true,
        float initialLearnedDelta = 0f,
        string? knowledgePackId = null,
        ContentSlice? supportingEvidence = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);

        var clampedNegative = negativeBaseWeight > 0f
            ? -Math.Clamp(negativeBaseWeight, 0.001f, 1f)
            : -MathF.Abs(Math.Clamp(negativeBaseWeight, -1f, -0.001f));

        Id = id;
        Source = source;
        Target = target;
        SignalFilter = signalFilter ?? SignalSpecifications.Any();
        Ring = ring;
        IsPlastic = isPlastic;
        KnowledgePackId = knowledgePackId;
        SupportingEvidence = supportingEvidence;
        Weight = new SynapseWeight(clampedNegative, initialLearnedDelta);
    }

    public string Id { get; }
    public string? KnowledgePackId { get; }
    public AuthorityRing Ring { get; }
    public INeuronSpecification Source { get; }
    public INeuronSpecification Target { get; }
    public ISignalSpecification SignalFilter { get; }
    public SynapseWeight Weight { get; private set; }
    public bool IsPlastic { get; }
    public bool IsExcitatory => false;
    public bool IsExportable => true;
    public ContentSlice? SupportingEvidence { get; }

    public ValueTask<SynapseConductionResult> ConductAsync(
        SignalEnvelope stimulus,
        float preSynapticActivation,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!SignalFilter.IsSatisfiedBy(stimulus))
        {
            return ValueTask.FromResult(SynapseConductionResult.Silent);
        }

        var current = preSynapticActivation * MathF.Min(0f, Weight.EffectiveWeight);
        return ValueTask.FromResult(SynapseConductionResult.Conduct(current, attachedEvidence: SupportingEvidence));
    }

    public void ApplyPlasticityOutcome(float outcomeValence, float eligibilityStrength, float learningRate)
    {
        if (!IsPlastic) { return; }
        var step = -learningRate * outcomeValence * eligibilityStrength;
        Weight = Weight.WithAddedDelta(step, minEffective: -1f, maxEffective: -0.001f);
    }

    public SynapseDescriptor ToDescriptor()
        => new InhibitorySynapseDescriptor(
            Id, Source, Target, SignalFilter, Weight.BaseWeight, Weight.LearnedDelta, IsPlastic, SupportingEvidence);
}

public sealed class VetoGuardSynapse : ISynapse
{
    public VetoGuardSynapse(
        string id,
        INeuronSpecification source,
        INeuronSpecification target,
        ISignalSpecification violationCondition,
        string vetoReason,
        AuthorityRing ring = AuthorityRing.Kernel,
        string? knowledgePackId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(violationCondition);
        ArgumentException.ThrowIfNullOrWhiteSpace(vetoReason);

        Id = id;
        Source = source;
        Target = target;
        SignalFilter = violationCondition;
        VetoReason = vetoReason;
        Ring = ring;
        KnowledgePackId = knowledgePackId;
        Weight = new SynapseWeight(-1f, 0f);
    }

    public string Id { get; }
    public string? KnowledgePackId { get; }
    public AuthorityRing Ring { get; }
    public INeuronSpecification Source { get; }
    public INeuronSpecification Target { get; }
    public ISignalSpecification SignalFilter { get; }
    public string VetoReason { get; }
    public SynapseWeight Weight { get; }
    public bool IsPlastic => false;
    public bool IsExcitatory => false;
    public bool IsExportable => true;
    public ContentSlice? SupportingEvidence => null;

    public ValueTask<SynapseConductionResult> ConductAsync(
        SignalEnvelope stimulus,
        float preSynapticActivation,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(
            SignalFilter.IsSatisfiedBy(stimulus)
                ? SynapseConductionResult.Veto(VetoReason)
                : SynapseConductionResult.Silent);
    }

    public void ApplyPlasticityOutcome(float outcomeValence, float eligibilityStrength, float learningRate)
    {
    }

    public SynapseDescriptor ToDescriptor()
        => new VetoGuardSynapseDescriptor(Id, Source, Target, SignalFilter, VetoReason);
}

public sealed class ReactiveSubscriptionSynapse(
    string subscriptionId,
    INeuronSpecification source,
    NeuronId cursorNeuronId,
    ISignalSpecification signalFilter) : ISynapse
{
    public string Id { get; } = subscriptionId;
    public string? KnowledgePackId => null;
    public AuthorityRing Ring => AuthorityRing.Owner;
    public INeuronSpecification Source { get; } = source;
    public INeuronSpecification Target { get; } = NeuronSpecifications.ForNeuron(cursorNeuronId);
    public ISignalSpecification SignalFilter { get; } = signalFilter;
    public SynapseWeight Weight => new(1f, 0f);
    public bool IsPlastic => false;
    public bool IsExcitatory => true;
    public bool IsExportable => false;
    public ContentSlice? SupportingEvidence => null;

    public ValueTask<SynapseConductionResult> ConductAsync(
        SignalEnvelope stimulus,
        float preSynapticActivation,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(
            SignalFilter.IsSatisfiedBy(stimulus)
                ? SynapseConductionResult.Conduct(preSynapticActivation)
                : SynapseConductionResult.Silent);
    }

    public void ApplyPlasticityOutcome(float outcomeValence, float eligibilityStrength, float learningRate)
    {
    }

    public SynapseDescriptor ToDescriptor()
        => throw new InvalidOperationException($"Runtime ReactiveSubscriptionSynapse '{Id}' is non-exportable.");
}
