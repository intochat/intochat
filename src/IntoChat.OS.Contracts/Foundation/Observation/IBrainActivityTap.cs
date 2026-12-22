namespace DigitalBrain.Kernel;

public enum BrainActivityKind
{
    NeuronInvoke,

    SignalPublished,

    SignalDelivered,

    MemoryRead,

    MemoryWrite,

    ConfirmationGate,

    Fault,
}

public readonly record struct BrainActivityEvent(
    BrainActivityKind Kind,
    BrainId BrainId,
    NeuronId? SourceNeuron,
    NeuronId TargetNeuron,
    string ContractOrSignal,
    string? Method,
    string? TraceId,
    long DurationUs,
    bool IsError,
    DateTimeOffset Timestamp);

public interface IBrainActivityTap
{
    bool IsEnabled { get; }

    void Record(in BrainActivityEvent activity);
}

public sealed class NoOpBrainActivityTap : IBrainActivityTap
{
    public static readonly NoOpBrainActivityTap Instance = new();

    public bool IsEnabled => false;

    public void Record(in BrainActivityEvent activity)
    {
    }
}
