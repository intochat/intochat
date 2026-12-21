using System.Text.Json.Serialization;
using DigitalBrain.Propagation;
using DigitalBrain.Specifications;
using DigitalBrain.Synapses;
using DigitalBrain.Vectors;

namespace DigitalBrain.Decisions;

public sealed record DecisionHeadSynapse : ISynapse
{
    [JsonConstructor]
    public DecisionHeadSynapse(
        SynapseId id,
        INeuronSpecification source,
        INeuronSpecification target,
        ISignalSpecification signalFilter,
        CalibratedDecisionHead head,
        string? requiredAction = null,
        float gain = 1.0f,
        AuthorityRing ring = AuthorityRing.Owner,
        PackId? packId = null)
    {
        SynapseGuard.EnsureValidEndpoint(id, source, target, signalFilter, nameof(DecisionHeadSynapse));
        ArgumentNullException.ThrowIfNull(head);
        if (!float.IsFinite(gain) || gain <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(gain), "DecisionHeadSynapse gain must be finite and > 0.");
        }

        Id = id;
        Source = source;
        Target = target;
        SignalFilter = signalFilter;
        Head = head;
        RequiredAction = requiredAction;
        Gain = gain;
        Ring = ring;
        PackId = packId;
    }

    public SynapseId Id { get; }
    public INeuronSpecification Source { get; }
    public INeuronSpecification Target { get; }
    public ISignalSpecification SignalFilter { get; }
    public CalibratedDecisionHead Head { get; }
    public string? RequiredAction { get; }
    public float Gain { get; }
    public AuthorityRing Ring { get; }
    public PackId? PackId { get; }

    public ISynapse WithProvenance(AuthorityRing ring, PackId? packId)
        => new DecisionHeadSynapse(Id, Source, Target, SignalFilter, Head, RequiredAction, Gain, ring, packId);

    public void Propagate(in SynapsePropagationContext context, ISynapseTargetAccumulator target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!SignalFilter.IsSatisfiedBy(context.Stimulus)) { return; }

        var meaning = context.Stimulus.Meaning ?? (context.Stimulus.Payload as ISemanticSignal)?.Meaning;
        if (meaning is null) { return; }

        var evaluation = Head.Evaluate(meaning);
        if (evaluation.Abstained) { return; }
        if (RequiredAction is not null && !string.Equals(evaluation.ChosenAction, RequiredAction, StringComparison.Ordinal))
        {
            return;
        }

        target.AddCurrent(context.SourceActivation * evaluation.Interval.Mean * Gain);
    }
}
