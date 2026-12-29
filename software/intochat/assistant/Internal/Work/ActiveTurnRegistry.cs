using System.Collections.Concurrent;

namespace IntoChat.Software.Assistant.Internal.Work;

/// <summary>
/// Process-wide registry of in-flight assistant turns so <see cref="Assistant"/> (which is a
/// <c>[StatelessWorker]</c>) can cancel a running turn from any activation.
/// </summary>
internal sealed class ActiveTurnRegistry
{
    private readonly ConcurrentDictionary<Guid, ActiveTurnEntry> _entries = new();

    public ActiveTurnLease Register(BrainId brain, string? initialRunId, CancellationToken callerToken)
    {
        var id = Guid.NewGuid();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
        var entry = new ActiveTurnEntry(brain, initialRunId, cts);
        _entries[id] = entry;
        return new ActiveTurnLease(this, id, entry);
    }

    public bool TryCancel(BrainId brain, string? runId)
    {
        var cancelled = false;
        foreach (var (_, entry) in _entries)
        {
            if (entry.Brain != brain)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(runId)
                || string.Equals(entry.InitialRunId, runId, StringComparison.Ordinal)
                || string.Equals(entry.BoundRunId, runId, StringComparison.Ordinal))
            {
                try
                {
                    entry.Cts.Cancel();
                    cancelled = true;
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }

        return cancelled;
    }

    private void Release(Guid id)
    {
        if (_entries.TryRemove(id, out var entry))
        {
            entry.Cts.Dispose();
        }
    }

    internal sealed class ActiveTurnEntry(BrainId brain, string? initialRunId, CancellationTokenSource cts)
    {
        public BrainId Brain { get; } = brain;

        public string? InitialRunId { get; } = initialRunId;

        public string? BoundRunId { get; set; }

        public CancellationTokenSource Cts { get; } = cts;
    }

    internal sealed class ActiveTurnLease : IDisposable
    {
        private readonly ActiveTurnRegistry _registry;
        private readonly Guid _id;
        private readonly ActiveTurnEntry _entry;
        private int _disposed;

        internal ActiveTurnLease(ActiveTurnRegistry registry, Guid id, ActiveTurnEntry entry)
        {
            _registry = registry;
            _id = id;
            _entry = entry;
        }

        public CancellationToken Token => _entry.Cts.Token;

        public void BindRunId(string replyId) => _entry.BoundRunId = replyId;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _registry.Release(_id);
            }
        }
    }
}
