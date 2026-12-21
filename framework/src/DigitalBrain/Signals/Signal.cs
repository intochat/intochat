using System.Text.Json.Serialization;
using DigitalBrain.Information;
using DigitalBrain.Vectors;

namespace DigitalBrain;

public abstract record Signal
{
    [JsonIgnore]
    public virtual SignalTypeId TypeId => SignalTypeId.ForType(GetType());

    [JsonIgnore]
    public virtual bool IsEphemeral => false;
}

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
        Signal payload,
        InformationSpan? information = null,
        EmbeddingVector? meaning = null)
    {
        ArgumentNullException.ThrowIfNull(payload);
        Id = id;
        TraceId = traceId;
        ParentId = parentId;
        OccurredAt = occurredAt;
        Publisher = publisher;
        Payload = payload;
        Information = information;
        Meaning = meaning ?? (payload as ISemanticSignal)?.Meaning;
    }

    public SignalId Id { get; }

    public CausalTraceId TraceId { get; }

    public SignalId? ParentId { get; }

    public DateTimeOffset OccurredAt { get; }

    public NeuronId? Publisher { get; }

    public Signal Payload { get; }

    public InformationSpan? Information { get; init; }

    public EmbeddingVector? Meaning { get; init; }

    [JsonIgnore]
    public SignalTypeId SignalType => Payload.TypeId;

    [JsonIgnore]
    public bool IsEphemeral => Payload.IsEphemeral;
}

public sealed record StimulusOptions(
    CausalTraceId? TraceId = null,
    SignalId? ParentId = null,
    NeuronId? Publisher = null,
    int? MaxPropagationHops = null,
    int? MaxFrontierWidth = null,
    InformationSpan? Information = null,
    EmbeddingVector? Meaning = null);

[EphemeralSignal]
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

    public override SignalTypeId TypeId => ContractId;

    public override bool IsEphemeral => true;
}
