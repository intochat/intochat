using DigitalBrain.Neurons;

namespace DigitalBrain.Kernel;

public sealed record BrainInstance(string Type, string Key, DateTimeOffset Created, string? Creator);

public enum TypeKind { Neuron, Signal, Connector }

public sealed record BrainType(
    string Name,
    string Alias,
    TypeKind Kind,
    string Origin,
    string Description,
    string[] Shape,
    string[] Implements);
