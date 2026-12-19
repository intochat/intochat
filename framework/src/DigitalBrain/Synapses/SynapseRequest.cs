namespace DigitalBrain.Kernel;

public sealed record SynapseRequest(NeuronId Subscriber, IReadOnlyList<Type> Signals);
