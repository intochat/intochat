using Orleans;

namespace DigitalBrain;

[GenerateSerializer, Immutable]
public readonly record struct Impulse<TSignal>(
    [property: Id(0)] CauseId Cause,
    [property: Id(1)] NeuronId? Source,
    [property: Id(2)] TSignal Signal,
    [property: Id(3)] float Weight = 1.0f)
    where TSignal : Signal;
