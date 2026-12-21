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
    public SignalTypeId SignalType => SignalTypeId.FromClrType(Payload.GetType());

    public bool IsEphemeral => Attribute.IsDefined(Payload.GetType(), typeof(EphemeralSignalAttribute));
}

public sealed record StimulusOptions(
    CausalTraceId? TraceId = null,
    SignalId? ParentId = null,
    NeuronId? Publisher = null,
    int MaxPropagationHops = 6,
    int MaxFrontierWidth = 12);

[EphemeralSignal]
[SignalContract("digitalbrain.synapse-vetoed@1")]
public sealed record SynapseVetoed(
    SynapseId SynapseId,
    NeuronId BlockedNeuronId,
    CausalTraceId TraceId,
    string Reason) : Signal;
