using System.Collections.Concurrent;
using IntoChat.Modules.AI.Resonance;

namespace IntoChat.Knowledge;

public sealed class InMemoryKnowledgeCsrStore : IGraphBCsrStore
{
    private readonly ConcurrentDictionary<string, byte[]> _snapshots = new(StringComparer.Ordinal);

    public ValueTask SaveSnapshotAsync(BrainId brain, ReadOnlyMemory<byte> payload, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _snapshots[brain.Value] = payload.ToArray();
        return ValueTask.CompletedTask;
    }

    public ValueTask<byte[]?> TryLoadSnapshotAsync(BrainId brain, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_snapshots.TryGetValue(brain.Value, out var data) ? data : null);
    }
}
