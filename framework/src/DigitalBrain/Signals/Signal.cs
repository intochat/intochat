using System.Text.Json.Serialization;

namespace DigitalBrain;

public abstract record Signal;

public interface ITextSignal
{
    string Text { get; }
}

public sealed record SignalEnvelope
{
    private readonly SignalTypeMetadata _metadata;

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
        _metadata = SignalTypeId.InspectClrType(payload.GetType());
    }

    public SignalId Id { get; }

    public CausalTraceId TraceId { get; }

    public SignalId? ParentId { get; }

    public DateTimeOffset OccurredAt { get; }

    public NeuronId? Publisher { get; }

    public Signal Payload { get; }

    [JsonIgnore]
    public SignalTypeId SignalType => _metadata.TypeId;

    [JsonIgnore]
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
    SignalId TriggeringSignalId,
    NeuronId? TriggeringPublisher,
    string Reason) : Signal;
