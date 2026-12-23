using DigitalBrain;

namespace IntoChat.Modules.AI.Resonance;

public interface IGraphBCsrStore
{
    ValueTask SaveSnapshotAsync(BrainId brain, ReadOnlyMemory<byte> payload, CancellationToken ct = default);
    ValueTask<byte[]?> TryLoadSnapshotAsync(BrainId brain, CancellationToken ct = default);
}

public interface ICompactableVectorStore
{
    ValueTask CompactSlabAsync(BrainId brain, CancellationToken ct = default);
}
