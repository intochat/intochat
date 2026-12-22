namespace IntoChat.OS.Neurons;

public sealed record StoredState(ReadOnlyMemory<byte> Bytes, long Version);
