namespace DigitalBrain.Neurons;

public sealed record StoredState(ReadOnlyMemory<byte> Bytes, long Version);
