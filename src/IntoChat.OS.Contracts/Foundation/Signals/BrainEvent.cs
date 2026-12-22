namespace DigitalBrain;

public sealed record BrainEvent<TSignal>(
    long Sequence,
    NeuronId Publisher,
    string TraceId,
    DateTimeOffset Timestamp,
    TSignal Signal) where TSignal : Signal;
