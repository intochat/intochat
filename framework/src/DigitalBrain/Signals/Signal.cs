using System.Text.Json.Serialization;

namespace DigitalBrain;

public abstract record Signal;

public interface ITextSignal
{
    string Text { get; }
}

public sealed record SignalEnvelope
{
    [JsonConstructor]
    public SignalEnvelope(
        SignalId id,
        CausalTraceId traceId,
        SignalId? parentId,
        DateTimeOffset occurredAt,
        NeuronId? publisher,
        Signal payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        Id = id;
        TraceId = traceId;
        ParentId = parentId;
        OccurredAt = occurredAt;
        Publisher = publisher;
        Payload = payload;
    }

    public SignalId Id { get; }

    public CausalTraceId TraceId { get; }

    public SignalId? ParentId { get; }

    public DateTimeOffset OccurredAt { get; }

    public NeuronId? Publisher { get; }

    public Signal Payload { get; }

    [JsonIgnore]
    public SignalTypeId SignalType => SignalTypeId.Of(Payload);
}

public sealed record StimulusOptions(
    CausalTraceId? TraceId = null,
    SignalId? ParentId = null,
    NeuronId? Publisher = null,
    int? MaxPropagationHops = null,
    int? MaxFrontierWidth = null);

[SignalContract("digitalbrain.synapse-vetoed@1")]
public sealed record SynapseVetoed(
    SynapseId SynapseId,
    NeuronId BlockedNeuronId,
    CausalTraceId TraceId,
    SignalId TriggeringSignalId,
    NeuronId? TriggeringPublisher,
    string Reason) : Signal
{
    public static SignalTypeId ContractId { get; } = new("digitalbrain.synapse-vetoed@1");
}
