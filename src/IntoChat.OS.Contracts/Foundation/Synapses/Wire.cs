namespace DigitalBrain.Kernel;

public sealed record Wire(NeuronId From, Type Signal, NeuronId To);

public sealed record ObservedWire(string From, string To, string Signal);

public sealed record SignalDelivery(string From, string To, string Signal, long Sequence);
