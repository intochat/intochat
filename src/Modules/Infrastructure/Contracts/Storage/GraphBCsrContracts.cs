using DigitalBrain;
using DigitalBrain.Graph;

namespace IntoChat.OS.Modules.AI.Resonance;

public interface IGraphBCsrStore
{
    ValueTask SaveArenaSnapshotAsync(BrainId brain, ResonanceArena arena, CancellationToken ct = default);
    ValueTask<bool> TryHydrateArenaAsync(BrainId brain, ResonanceArena arena, CancellationToken ct = default);
}

public interface ICompactableVectorStore
{
    ValueTask CompactSlabAsync(BrainId brain, CancellationToken ct = default);
}
