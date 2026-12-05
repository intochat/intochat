namespace DigitalBrain.Kernel;

/// <summary>Classifies a runtime activity recorded by <see cref="IBrainActivityTap"/>.</summary>
public enum BrainActivityKind
{
    /// <summary>A typed contract method call or one-way post from a caller to a target neuron.</summary>
    NeuronInvoke,

    /// <summary>A signal appended to a brain's journal.</summary>
    SignalPublished,

    /// <summary>A journaled signal delivered to a subscriber neuron's reaction.</summary>
    SignalDelivered,

    /// <summary>A neuron state load from durable or ephemeral storage.</summary>
    MemoryRead,

    /// <summary>A neuron state write committed to storage.</summary>
    MemoryWrite,

    /// <summary>A confirmation gate check or wait.</summary>
    ConfirmationGate,

    /// <summary>An unhandled fault during invocation or reaction delivery.</summary>
    Fault,
}

/// <summary>Zero-allocation value record describing one live brain activity hop or state event.</summary>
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

/// <summary>Lightweight non-blocking sink for live 3D brain topology and activity telemetry.</summary>
public interface IBrainActivityTap
{
    /// <summary>False when no listener is active so callers skip timing and event construction with zero overhead.</summary>
    bool IsEnabled { get; }

    /// <summary>Records one activity event without blocking the caller's turn.</summary>
    void Record(in BrainActivityEvent activity);
}

/// <summary>Default no-op <see cref="IBrainActivityTap"/> used when no observation tap is registered.</summary>
public sealed class NoOpBrainActivityTap : IBrainActivityTap
{
    /// <summary>Shared singleton instance.</summary>
    public static readonly NoOpBrainActivityTap Instance = new();

    /// <inheritdoc />
    public bool IsEnabled => false;

    /// <inheritdoc />
    public void Record(in BrainActivityEvent activity)
    {
    }
}
