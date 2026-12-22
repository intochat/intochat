namespace IntoChat.Kernel;

public sealed record SynapseRequest(NeuronId Subscriber, IReadOnlyList<Type> Signals);
