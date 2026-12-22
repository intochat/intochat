namespace DigitalBrain;

public readonly record struct Impulse<TSignal>(CauseId Cause, NeuronId? Source, TSignal Signal)
    where TSignal : Signal;
