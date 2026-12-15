namespace DigitalBrain.Neurons;

/// <summary>Persisted state record bytes of a neuron read by id, for idempotent legacy-state migration.</summary>
public sealed record StoredState(ReadOnlyMemory<byte> Bytes, long Version);
