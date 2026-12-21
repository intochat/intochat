using System.Text.Json.Serialization;
using DigitalBrain.Propagation;
using DigitalBrain.Specifications;

namespace DigitalBrain.Synapses;

public sealed record VetoSynapse : ISynapse
{
    [JsonConstructor]
    public VetoSynapse(
        SynapseId id,
        INeuronSpecification source,
        INeuronSpecification target,
        ISignalSpecification signalFilter,
        string vetoReason,
        AuthorityRing ring = AuthorityRing.Owner,
        PackId? packId = null)
    {
        SynapseGuard.EnsureValidEndpoint(id, source, target, signalFilter, nameof(VetoSynapse));
        ArgumentException.ThrowIfNullOrWhiteSpace(vetoReason);
        Id = id;
        Source = source;
        Target = target;
        SignalFilter = signalFilter;
        VetoReason = vetoReason;
        Ring = ring;
        PackId = packId;
    }

    public SynapseId Id { get; }
    public INeuronSpecification Source { get; }
    public INeuronSpecification Target { get; }
    public ISignalSpecification SignalFilter { get; }
    public string VetoReason { get; }
    public AuthorityRing Ring { get; }
    public PackId? PackId { get; }

    public ISynapse WithProvenance(AuthorityRing ring, PackId? packId)
        => new VetoSynapse(Id, Source, Target, SignalFilter, VetoReason, ring, packId);

    public void Propagate(in SynapsePropagationContext context, ISynapseTargetAccumulator target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!SignalFilter.IsSatisfiedBy(context.Stimulus)) { return; }
        target.Veto();
        target.EmitDiagnostic(new SynapseVetoed(
            Id, context.Target.Id, context.Stimulus.TraceId, context.Stimulus.Id, context.Stimulus.Publisher, VetoReason));
    }
}

public sealed record RelaySynapse : ISynapse
{
    [JsonConstructor]
    public RelaySynapse(
        SynapseId id,
        INeuronSpecification source,
        INeuronSpecification target,
        ISignalSpecification signalFilter,
        float activationScore = 1.0f,
        AuthorityRing ring = AuthorityRing.Owner,
        PackId? packId = null)
    {
        SynapseGuard.EnsureValidEndpoint(id, source, target, signalFilter, nameof(RelaySynapse));
        if (!float.IsFinite(activationScore) || activationScore <= 0f || activationScore > 1.0f)
        {
            throw new ArgumentOutOfRangeException(nameof(activationScore), "RelaySynapse activationScore must lie in (0, 1].");
        }

        Id = id;
        Source = source;
        Target = target;
        SignalFilter = signalFilter;
        ActivationScore = activationScore;
        Ring = ring;
        PackId = packId;
    }

    public RelaySynapse(
        SynapseId id,
        INeuronSpecification source,
        INeuronSpecification target,
        ISignalSpecification? signalFilter = null,
        AuthorityRing ring = AuthorityRing.Owner,
        PackId? packId = null)
        : this(id, source, target, signalFilter ?? SignalSpecifications.Any(), 1.0f, ring, packId)
    {
    }

    public SynapseId Id { get; }
    public INeuronSpecification Source { get; }
    public INeuronSpecification Target { get; }
    public ISignalSpecification SignalFilter { get; }
    public float ActivationScore { get; }
    public AuthorityRing Ring { get; }
    public PackId? PackId { get; }

    public ISynapse WithProvenance(AuthorityRing ring, PackId? packId)
        => new RelaySynapse(Id, Source, Target, SignalFilter, ActivationScore, ring, packId);

    public void Propagate(in SynapsePropagationContext context, ISynapseTargetAccumulator target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!SignalFilter.IsSatisfiedBy(context.Stimulus)) { return; }
        target.ForceActivate(ActivationScore);
    }
}

public sealed record ModulatorySynapse : ISynapse
{
    [JsonConstructor]
    public ModulatorySynapse(
        SynapseId id,
        INeuronSpecification source,
        INeuronSpecification target,
        ISignalSpecification signalFilter,
        float gainMultiplier = 1.0f,
        float thresholdShift = 0.0f,
        AuthorityRing ring = AuthorityRing.Owner,
        PackId? packId = null)
    {
        SynapseGuard.EnsureValidEndpoint(id, source, target, signalFilter, nameof(ModulatorySynapse));
        if (!float.IsFinite(gainMultiplier) || gainMultiplier < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(gainMultiplier), "ModulatorySynapse gainMultiplier must be finite and >= 0.");
        }

        if (!float.IsFinite(thresholdShift) || thresholdShift < -1f || thresholdShift > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(thresholdShift), "ModulatorySynapse thresholdShift must lie in [-1, 1].");
        }

        Id = id;
        Source = source;
        Target = target;
        SignalFilter = signalFilter;
        GainMultiplier = gainMultiplier;
        ThresholdShift = thresholdShift;
        Ring = ring;
        PackId = packId;
    }

    public SynapseId Id { get; }
    public INeuronSpecification Source { get; }
    public INeuronSpecification Target { get; }
    public ISignalSpecification SignalFilter { get; }
    public float GainMultiplier { get; }
    public float ThresholdShift { get; }
    public AuthorityRing Ring { get; }
    public PackId? PackId { get; }

    public ISynapse WithProvenance(AuthorityRing ring, PackId? packId)
        => new ModulatorySynapse(Id, Source, Target, SignalFilter, GainMultiplier, ThresholdShift, ring, packId);

    public void Propagate(in SynapsePropagationContext context, ISynapseTargetAccumulator target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!SignalFilter.IsSatisfiedBy(context.Stimulus)) { return; }
        target.ScaleGain(GainMultiplier);
        target.ShiftThreshold(ThresholdShift);
    }
}
