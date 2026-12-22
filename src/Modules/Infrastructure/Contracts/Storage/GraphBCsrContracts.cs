using DigitalBrain;
using IntoChat.OS.Graph;

namespace IntoChat.OS.Modules.AI.Resonance;

public interface IGraphBCsrStore
{
    ValueTask SaveArenaSnapshotAsync(BrainId brain, IGraphBCsrSerializable arena, CancellationToken ct = default);
    ValueTask<bool> TryHydrateArenaAsync(BrainId brain, IGraphBCsrSerializable arena, CancellationToken ct = default);
}

public interface ICompactableVectorStore
{
    ValueTask CompactSlabAsync(BrainId brain, CancellationToken ct = default);
}
