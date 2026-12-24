using System.Collections.Concurrent;
using IntoChat.Modules.AI.Resonance;

namespace IntoChat.Persistence.Postgres;

public sealed class InMemoryGraphBCsrStore : IGraphBCsrStore
{
    private readonly ConcurrentDictionary<string, byte[]> _snapshots = new(StringComparer.Ordinal);

    public ValueTask SaveSnapshotAsync(BrainId brain, ReadOnlyMemory<byte> payload, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _snapshots[NormalizeBrainId(brain)] = payload.ToArray();
        return ValueTask.CompletedTask;
    }

    public ValueTask<byte[]?> TryLoadSnapshotAsync(BrainId brain, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(
            _snapshots.TryGetValue(NormalizeBrainId(brain), out var payload) && payload.Length >= 32
                ? payload
                : null);
    }

    private static string NormalizeBrainId(BrainId brain)
        => string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value;
}
