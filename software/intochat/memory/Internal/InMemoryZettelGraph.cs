using System.Collections.Concurrent;
using IntoChat.Sdk.Memory;

namespace IntoChat.Software.Memory.Internal;

internal sealed class InMemoryZettelGraph : IMemoryGraph
{
    private readonly ConcurrentDictionary<string, ZettelNode> _nodes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, HashSet<string>> _edges = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _supersedes = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, ZettelNode> Nodes => _nodes;
    public IReadOnlyDictionary<string, string> SupersedesEdges => _supersedes;

    public Task UpsertZettelAsync(ZettelNode node, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(node);
        _nodes[node.MemoryId] = node;
        _edges.TryAdd(node.MemoryId, new HashSet<string>(StringComparer.Ordinal));
        return Task.CompletedTask;
    }

    public Task LinkSupersedesAsync(string newMemoryId, string oldMemoryId, CancellationToken ct = default)
    {
        _supersedes[newMemoryId] = oldMemoryId;
        var newSet = _edges.GetOrAdd(newMemoryId, _ => new HashSet<string>(StringComparer.Ordinal));
        lock (newSet) { newSet.Add(oldMemoryId); }
        var oldSet = _edges.GetOrAdd(oldMemoryId, _ => new HashSet<string>(StringComparer.Ordinal));
        lock (oldSet) { oldSet.Add(newMemoryId); }
        return Task.CompletedTask;
    }

    public Task<string[]> ExpandNeighborIdsAsync(string memoryId, int kHops = 2, CancellationToken ct = default)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal) { memoryId };
        var frontier = new Queue<(string Id, int Depth)>();
        frontier.Enqueue((memoryId, 0));
        var results = new List<string>();

        while (frontier.Count > 0)
        {
            var (current, depth) = frontier.Dequeue();
            if (depth >= kHops)
            {
                continue;
            }

            if (!_edges.TryGetValue(current, out var neighbors))
            {
                continue;
            }

            string[] snapshot;
            lock (neighbors) { snapshot = [.. neighbors]; }

            foreach (var next in snapshot)
            {
                if (visited.Add(next))
                {
                    results.Add(next);
                    frontier.Enqueue((next, depth + 1));
                }
            }
        }

        return Task.FromResult(results.ToArray());
    }

    Task INeuron.Fire(Impulse<Signal> impulse) => Task.CompletedTask;
    IAsyncEnumerable<Impulse<Signal>> INeuron.Propagate(Impulse<Signal> impulse, CancellationToken ct) => AsyncEnumerable.Empty<Impulse<Signal>>();
    Task INeuron.Connect(SynapseEdge edge, CancellationToken ct) => Task.CompletedTask;
    Task INeuron.Disconnect(SynapseId synapseId, CancellationToken ct) => Task.CompletedTask;
    ValueTask<SynapseEdge[]> INeuron.Synapses() => ValueTask.FromResult(Array.Empty<SynapseEdge>());
    Task INeuron.Reinforce(CauseId cause, Outcome outcome, CancellationToken ct) => Task.CompletedTask;
}
