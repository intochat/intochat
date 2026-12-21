namespace DigitalBrain;

public abstract record Signal;

public sealed record SignalEnvelope(
    SignalId Id,
    CausalTraceId TraceId,
    SignalId? ParentId,
    DateTimeOffset OccurredAt,
    NeuronId? Publisher,
    Signal Payload)
{
    private readonly SignalTypeMetadata _metadata = SignalTypeId.InspectClrType(Payload.GetType());

    public SignalTypeId SignalType => _metadata.TypeId;

    public bool IsEphemeral => _metadata.IsEphemeral;
}

public sealed record StimulusOptions(
    CausalTraceId? TraceId = null,
    SignalId? ParentId = null,
    NeuronId? Publisher = null,
    int? MaxPropagationHops = null,
    int? MaxFrontierWidth = null);

[EphemeralSignal]
[SignalContract("digitalbrain.synapse-vetoed@1")]
public sealed record SynapseVetoed(
    SynapseId SynapseId,
    NeuronId BlockedNeuronId,
    CausalTraceId TraceId,
    string Reason) : Signal;
