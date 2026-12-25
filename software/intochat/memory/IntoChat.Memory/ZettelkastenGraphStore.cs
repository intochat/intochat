using System.Collections.Concurrent;
using System.Numerics.Tensors;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using IntoChat.Modules.RelateDb;
using Microsoft.Extensions.Options;

namespace IntoChat.Memory;

internal sealed record ZettelNeighbor(string MemoryId, int Hops, double Weight, string Relation);
internal sealed record ZettelNodeRecord(string BrainId, string MemoryId, string ScopeId, string Kind, string Title, string? InformationCid, bool Active);
internal sealed record ZettelEdgeRecord(string BrainId, string FromId, string ToId, string Relation, double Weight);
internal sealed record ZettelGraphSnapshot(ZettelNodeRecord[] Nodes, ZettelEdgeRecord[] Edges, Dictionary<string, string[]> EntitiesByMemory);

[JsonSerializable(typeof(ZettelGraphSnapshot))]
internal sealed partial class ZettelGraphJsonContext : JsonSerializerContext;

internal sealed partial class ZettelkastenGraphStore
{
    private const string SnapshotFileName = "zettelkasten-graph.v1.json";
    private const double SemanticLinkThreshold = 0.82;

    private readonly IRelateGraphs? _relateGraphs;
    private readonly string? _storageDirectory;
    private readonly string? _snapshotPath;
    private readonly SemaphoreSlim _saveGate = new(1, 1);

    private readonly ConcurrentDictionary<(string BrainId, string MemoryId), ZettelNodeRecord> _nodes = new();
    private readonly ConcurrentDictionary<(string BrainId, string FromId, string ToId, string Relation), double> _edges = new();
    private readonly ConcurrentDictionary<(string BrainId, string MemoryId), string[]> _entities = new();

    public ZettelkastenGraphStore(IRelateGraphs? relateGraphs = null, IOptions<MemoryOptions>? options = null)
    {
        _relateGraphs = relateGraphs;
        var dir = options?.Value.StorageDirectory;
        if (!string.IsNullOrWhiteSpace(dir))
        {
            _storageDirectory = dir;
            _snapshotPath = Path.Combine(dir, SnapshotFileName);
            LoadSnapshot();
        }
    }

    public bool IsActive(string brainId, string memoryId)
        => !_nodes.TryGetValue((brainId, memoryId), out var node) || node.Active;

    public async Task<string[]> IndexAsync(MemoryItem item, IReadOnlyCollection<MemoryItem> brainItems, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var node = new ZettelNodeRecord(item.BrainId, item.Id, item.ScopeId, item.Kind.ToString(), item.Title, item.InformationCid, true);
        _nodes[(item.BrainId, item.Id)] = node;

        var entities = ExtractEntities(item.Title, item.Content);
        _entities[(item.BrainId, item.Id)] = entities;

        var superseded = SupersedeConflicts(item);
        var createdEdges = new List<(string From, string To, string Rel, double Weight)>();
        foreach (var oldId in superseded)
        {
            AddEdge(item.BrainId, item.Id, oldId, "SUPERSEDES", 1.0);
            AddEdge(item.BrainId, item.Id, oldId, "CONTRADICTS", 1.0);
            createdEdges.Add((item.Id, oldId, "SUPERSEDES", 1.0));
        }

        var wikiTargets = ExtractWikiLinks(item.Content);
        foreach (var peer in brainItems)
        {
            if (string.Equals(peer.Id, item.Id, StringComparison.Ordinal)) { continue; }
            if (wikiTargets.Any(t => string.Equals(t, peer.Id, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(t, peer.Title, StringComparison.OrdinalIgnoreCase)))
            {
                AddEdge(item.BrainId, item.Id, peer.Id, "TIED_TO", 1.0);
                createdEdges.Add((item.Id, peer.Id, "TIED_TO", 1.0));
            }

            if (ExtractWikiLinks(peer.Content).Any(t => string.Equals(t, item.Id, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(t, item.Title, StringComparison.OrdinalIgnoreCase)))
            {
                AddEdge(item.BrainId, peer.Id, item.Id, "TIED_TO", 1.0);
                createdEdges.Add((peer.Id, item.Id, "TIED_TO", 1.0));
            }

            if (!string.IsNullOrWhiteSpace(item.InformationCid)
                && string.Equals(item.InformationCid, peer.InformationCid, StringComparison.Ordinal))
            {
                AddEdge(item.BrainId, item.Id, peer.Id, "TIED_TO", 0.9);
                createdEdges.Add((item.Id, peer.Id, "TIED_TO", 0.9));
            }

            if (item.Embedding is { Length: DeterministicMemoryEmbedder.Dimensions } a
                && peer.Embedding is { Length: DeterministicMemoryEmbedder.Dimensions } b)
            {
                var cos = (double)TensorPrimitives.CosineSimilarity(a, b);
                if (cos >= SemanticLinkThreshold)
                {
                    AddEdge(item.BrainId, item.Id, peer.Id, "TIED_TO", cos);
                    createdEdges.Add((item.Id, peer.Id, "TIED_TO", cos));
                }
            }
        }

        await SaveSnapshotAsync(ct);
        await TrySyncRelateAsync(node, entities, createdEdges, superseded, ct);
        return superseded;
    }

    public async Task DeleteAsync(string brainId, string memoryId, CancellationToken ct = default)
    {
        _nodes.TryRemove((brainId, memoryId), out _);
        _entities.TryRemove((brainId, memoryId), out _);
        foreach (var key in _edges.Keys.Where(k => string.Equals(k.BrainId, brainId, StringComparison.Ordinal)
                     && (string.Equals(k.FromId, memoryId, StringComparison.Ordinal)
                         || string.Equals(k.ToId, memoryId, StringComparison.Ordinal))).ToArray())
        {
            _edges.TryRemove(key, out _);
        }

        await SaveSnapshotAsync(ct);
        if (_relateGraphs is null || string.IsNullOrWhiteSpace(brainId)) { return; }
        var graph = _relateGraphs.For(new BrainId(brainId));
        if (!graph.IsAvailable) { return; }
        await graph.QueryAsync(
            "MATCH (n:Zettel {memoryId: $memoryId}) DETACH DELETE n",
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["memoryId"] = memoryId },
            ct);
    }

    public ZettelNeighbor[] TraverseNeighbors(string brainId, IReadOnlyCollection<string> seedIds, int maxHops = 2, int limit = 16)
    {
        if (seedIds.Count == 0 || maxHops <= 0) { return []; }
        var seedSet = new HashSet<string>(seedIds, StringComparer.Ordinal);
        var visited = new Dictionary<string, (int Hops, double Weight, string Rel)>(StringComparer.Ordinal);
        var queue = new Queue<(string Id, int Hops, double Weight)>();
        foreach (var s in seedSet) { queue.Enqueue((s, 0, 1.0)); }

        while (queue.Count > 0)
        {
            var (cur, hops, weight) = queue.Dequeue();
            if (hops >= maxHops) { continue; }
            foreach (var (nextId, rel, edgeW) in GetAdjacent(brainId, cur))
            {
                if (seedSet.Contains(nextId) || !IsActive(brainId, nextId)) { continue; }
                var nextHops = hops + 1;
                var nextW = weight * edgeW * (nextHops == 1 ? 1.0 : 0.7);
                if (!visited.TryGetValue(nextId, out var prev) || nextHops < prev.Hops || (nextHops == prev.Hops && nextW > prev.Weight))
                {
                    visited[nextId] = (nextHops, nextW, rel);
                    queue.Enqueue((nextId, nextHops, nextW));
                }
            }
        }

        return visited
            .OrderBy(static kv => kv.Value.Hops)
            .ThenByDescending(static kv => kv.Value.Weight)
            .Take(Math.Clamp(limit, 1, 64))
            .Select(static kv => new ZettelNeighbor(kv.Key, kv.Value.Hops, kv.Value.Weight, kv.Value.Rel))
            .ToArray();
    }

    public (string[] Entities, string[] RelatedZettelIds) GetLinkedDetails(string brainId, string memoryId)
    {
        var ents = _entities.TryGetValue((brainId, memoryId), out var e) ? e : [];
        var related = TraverseNeighbors(brainId, [memoryId], maxHops: 2, limit: 12).Select(static n => n.MemoryId).ToArray();
        return (ents, related);
    }

    private string[] SupersedeConflicts(MemoryItem item)
    {
        if (item.Kind is not (MemoryKind.Fact or MemoryKind.Decision or MemoryKind.Preference or MemoryKind.Rule))
        {
            return [];
        }

        var normTitle = item.Title.Trim();
        var superseded = new List<string>();
        foreach (var kv in _nodes)
        {
            var n = kv.Value;
            if (!n.Active || !string.Equals(n.BrainId, item.BrainId, StringComparison.Ordinal)
                || !string.Equals(n.ScopeId, item.ScopeId, StringComparison.OrdinalIgnoreCase)
                || string.Equals(n.MemoryId, item.Id, StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(n.Title.Trim(), normTitle, StringComparison.OrdinalIgnoreCase))
            {
                _nodes[kv.Key] = n with { Active = false };
                superseded.Add(n.MemoryId);
            }
        }

        return superseded.ToArray();
    }

    private IEnumerable<(string NextId, string Rel, double Weight)> GetAdjacent(string brainId, string id)
    {
        foreach (var kv in _edges)
        {
            if (!string.Equals(kv.Key.BrainId, brainId, StringComparison.Ordinal)) { continue; }
            if (kv.Key.Relation is "SUPERSEDES" or "CONTRADICTS") { continue; }
            if (string.Equals(kv.Key.FromId, id, StringComparison.Ordinal)) { yield return (kv.Key.ToId, kv.Key.Relation, kv.Value); }
            else if (string.Equals(kv.Key.ToId, id, StringComparison.Ordinal)) { yield return (kv.Key.FromId, kv.Key.Relation, kv.Value); }
        }
    }

    private void AddEdge(string brainId, string fromId, string toId, string relation, double weight)
        => _edges[(brainId, fromId, toId, relation)] = weight;

    private async Task TrySyncRelateAsync(
        ZettelNodeRecord node, string[] entities, List<(string From, string To, string Rel, double Weight)> edges, string[] superseded, CancellationToken ct)
    {
        if (_relateGraphs is null || string.IsNullOrWhiteSpace(node.BrainId)) { return; }
        var graph = _relateGraphs.For(new BrainId(node.BrainId));
        if (!graph.IsAvailable) { return; }

        await graph.UpsertNodeAsync("Zettel", "memoryId", node.MemoryId, new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["scopeId"] = node.ScopeId, ["kind"] = node.Kind, ["title"] = node.Title, ["active"] = node.Active,
        }, ct);

        foreach (var oldId in superseded)
        {
            await graph.UpsertNodeAsync("Zettel", "memoryId", oldId, new Dictionary<string, object?>(StringComparer.Ordinal) { ["active"] = false }, ct);
        }

        foreach (var ent in entities)
        {
            await graph.UpsertNodeAsync("Entity", "name", ent, new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = ent }, ct);
            await graph.UpsertRelationshipAsync("Zettel", "memoryId", node.MemoryId, "MENTIONS", "Entity", "name", ent, null, ct);
        }

        if (!string.IsNullOrWhiteSpace(node.InformationCid))
        {
            await graph.UpsertNodeAsync("InfoRef", "cid", node.InformationCid, new Dictionary<string, object?>(StringComparer.Ordinal) { ["cid"] = node.InformationCid }, ct);
            await graph.UpsertRelationshipAsync("Zettel", "memoryId", node.MemoryId, "INDEXES", "InfoRef", "cid", node.InformationCid, null, ct);
        }

        foreach (var (from, to, rel, w) in edges)
        {
            await graph.UpsertRelationshipAsync("Zettel", "memoryId", from, rel, "Zettel", "memoryId", to,
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["weight"] = w }, ct);
        }
    }

    private void LoadSnapshot()
    {
        if (_snapshotPath is null || !File.Exists(_snapshotPath)) { return; }
        using var stream = File.OpenRead(_snapshotPath);
        var snap = JsonSerializer.Deserialize(stream, ZettelGraphJsonContext.Default.ZettelGraphSnapshot);
        if (snap is null) { return; }
        foreach (var n in snap.Nodes) { _nodes[(n.BrainId, n.MemoryId)] = n; }
        foreach (var e in snap.Edges) { _edges[(e.BrainId, e.FromId, e.ToId, e.Relation)] = e.Weight; }
        foreach (var kv in snap.EntitiesByMemory)
        {
            var sep = kv.Key.IndexOf('\0');
            if (sep > 0) { _entities[(kv.Key[..sep], kv.Key[(sep + 1)..])] = kv.Value; }
        }
    }

    private async Task SaveSnapshotAsync(CancellationToken ct)
    {
        if (_snapshotPath is null) { return; }
        var snap = new ZettelGraphSnapshot(
            _nodes.Values.ToArray(),
            _edges.Select(static kv => new ZettelEdgeRecord(kv.Key.BrainId, kv.Key.FromId, kv.Key.ToId, kv.Key.Relation, kv.Value)).ToArray(),
            _entities.ToDictionary(static kv => $"{kv.Key.BrainId}\0{kv.Key.MemoryId}", static kv => kv.Value, StringComparer.Ordinal));
        await _saveGate.WaitAsync(ct);
        try
        {
            Directory.CreateDirectory(_storageDirectory!);
            var tmp = _snapshotPath + ".tmp";
            await using (var s = File.Create(tmp))
            {
                await JsonSerializer.SerializeAsync(s, snap, ZettelGraphJsonContext.Default.ZettelGraphSnapshot, ct);
                await s.FlushAsync(ct);
            }

            File.Move(tmp, _snapshotPath, overwrite: true);
        }
        finally { _saveGate.Release(); }
    }

    private static string[] ExtractWikiLinks(string content)
        => WikiLinkRegex().Matches(content).Select(static m => m.Groups[1].Value.Trim()).Where(static s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private static string[] ExtractEntities(string title, string content)
        => EntityRegex().Matches($"{title} {content}").Select(static m => m.Groups[1].Value.Trim()).Where(static s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    [GeneratedRegex(@"\[\[([^\[\]]+)\]\]")]
    private static partial Regex WikiLinkRegex();

    [GeneratedRegex(@"(?<!\w)@([A-Za-z0-9_.\-]+)")]
    private static partial Regex EntityRegex();
}
