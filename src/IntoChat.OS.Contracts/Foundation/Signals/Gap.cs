namespace DigitalBrain;

[Signal("synapse.gap")]
public sealed record Gap(NeuronId Source, long From, long To) : Signal;
