using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Capabilities;

namespace IntoChat.OS.Modules.AI.Memory;

// The one entity graph of a memory scope: its facts, entities and the relations between them, and the one recall over them.
[Neuron("ai.knowledge-store", State = "knowledge")]
internal sealed class KnowledgeStoreNeuron : Neuron<KnowledgeStoreState>, IKnowledgeStore
{
    // A scope's memory keeps every fact and entity link here (up to 4096 facts and 4096 links, each link naming two entities).
    private const int MaxNodes = 16_384;
    private const int MaxEdges = 4096;
    // The cosine of the query's local embedding to a node's label at which the node seeds recall without a word in common.
    private const double MinSemanticSeed = 0.22;
    // How many relations from a seed a node is still reached however the walk ranks it.
    private const int MaxReachHops = 2;

    public async Task RecordNodeAsync(KnowledgeNode node, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentException.ThrowIfNullOrWhiteSpace(node.Id);
        ct.ThrowIfCancellationRequested();

        var record = Record(node, Context.Time.GetUtcNow());
        var existing = State.Nodes.Where(n => !string.Equals(n.Id, record.Id, StringComparison.Ordinal)).ToList();
        existing.Add(record);
        var nodes = existing.TakeLast(MaxNodes).ToArray();

        var next = new KnowledgeStoreState(State.Revision + 1, nodes, State.Edges);
        await Save(next, new KnowledgeGraphChanged(next.Revision, next.Nodes.Length, next.Edges.Length, "store-node", record.Id)).ConfigureAwait(true);
    }

    public Task<KnowledgeNode?> GetAsync(string id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(id))
        {
            return Task.FromResult<KnowledgeNode?>(null);
        }

        var record = State.Nodes.FirstOrDefault(n => string.Equals(n.Id, id, StringComparison.Ordinal));
        if (record == null)
        {
            return Task.FromResult<KnowledgeNode?>(null);
        }

        return Task.FromResult<KnowledgeNode?>(ToModel(record));
    }

    public async Task DeleteNodeAsync(string id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(id))
        {
            return;
        }

        var nodes = State.Nodes.Where(n => !string.Equals(n.Id, id, StringComparison.Ordinal)).ToArray();
        // Cascading deletion: remove all incident edges
        var edges = State.Edges.Where(e => !string.Equals(e.SourceId, id, StringComparison.Ordinal)
                                        && !string.Equals(e.TargetId, id, StringComparison.Ordinal)).ToArray();

        var next = new KnowledgeStoreState(State.Revision + 1, nodes, edges);
        await Save(next, new KnowledgeGraphChanged(next.Revision, next.Nodes.Length, next.Edges.Length, "delete-node", id)).ConfigureAwait(true);
    }

    public async Task RecordEdgeAsync(KnowledgeEdge edge, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(edge);
        ArgumentException.ThrowIfNullOrWhiteSpace(edge.SourceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(edge.TargetId);
        ArgumentException.ThrowIfNullOrWhiteSpace(edge.Relation);
        ct.ThrowIfCancellationRequested();

        var record = Record(edge, Context.Time.GetUtcNow());
        var key = EdgeKey(record);
        var existing = State.Edges.Where(e => !string.Equals(EdgeKey(e), key, StringComparison.Ordinal)).ToList();
        existing.Add(record);
        var edges = existing.TakeLast(MaxEdges).ToArray();

        var next = new KnowledgeStoreState(State.Revision + 1, State.Nodes, edges);
        await Save(next, new KnowledgeGraphChanged(next.Revision, next.Nodes.Length, next.Edges.Length, "store-edge")).ConfigureAwait(true);
    }

    public async Task<int> AddMissingAsync(KnowledgeNode[] nodes, KnowledgeEdge[] edges, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(edges);
        ct.ThrowIfCancellationRequested();

        var now = Context.Time.GetUtcNow();
        var nodeIds = State.Nodes.Select(static n => n.Id).ToHashSet(StringComparer.Ordinal);
        var newNodes = nodes
            .Where(static n => n is not null && !string.IsNullOrWhiteSpace(n.Id))
            .Where(n => nodeIds.Add(n.Id.Trim()))
            .Select(n => Record(n, now))
            .ToArray();
        var edgeKeys = State.Edges.Select(EdgeKey).ToHashSet(StringComparer.Ordinal);
        var newEdges = edges
            .Where(static e => e is not null && !string.IsNullOrWhiteSpace(e.SourceId) && !string.IsNullOrWhiteSpace(e.TargetId) && !string.IsNullOrWhiteSpace(e.Relation))
            .Select(e => Record(e, now))
            .Where(e => edgeKeys.Add(EdgeKey(e)))
            .ToArray();
        if (newNodes.Length == 0 && newEdges.Length == 0)
        {
            return 0;
        }

        // What is added is older than what the store holds, so at the cap it is what goes first.
        var next = new KnowledgeStoreState(
            State.Revision + 1,
            [.. newNodes.Concat(State.Nodes).TakeLast(MaxNodes)],
            [.. newEdges.Concat(State.Edges).TakeLast(MaxEdges)]);
        await Save(next, new KnowledgeGraphChanged(next.Revision, next.Nodes.Length, next.Edges.Length, "add-missing")).ConfigureAwait(true);
        return newNodes.Length + newEdges.Length;
    }

    public Task<IReadOnlyList<KnowledgeEdge>> QueryEdgesAsync(string nodeId, EdgeDirection direction = EdgeDirection.Both, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(nodeId))
        {
            return Task.FromResult<IReadOnlyList<KnowledgeEdge>>([]);
        }

        var edges = State.Edges.Where(e => direction switch
        {
            EdgeDirection.Outgoing => string.Equals(e.SourceId, nodeId, StringComparison.Ordinal),
            EdgeDirection.Incoming => string.Equals(e.TargetId, nodeId, StringComparison.Ordinal),
            _ => string.Equals(e.SourceId, nodeId, StringComparison.Ordinal) || string.Equals(e.TargetId, nodeId, StringComparison.Ordinal),
        });
        return Task.FromResult<IReadOnlyList<KnowledgeEdge>>([.. edges.Select(ToModel)]);
    }

    public async Task DeleteEdgeAsync(string sourceId, string targetId, string relation, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(sourceId) || string.IsNullOrWhiteSpace(targetId) || string.IsNullOrWhiteSpace(relation))
        {
            return;
        }

        var edges = State.Edges.Where(e => !(string.Equals(e.SourceId, sourceId, StringComparison.Ordinal)
                                          && string.Equals(e.TargetId, targetId, StringComparison.Ordinal)
                                          && string.Equals(e.Relation, relation, StringComparison.OrdinalIgnoreCase))).ToArray();

        var next = new KnowledgeStoreState(State.Revision + 1, State.Nodes, edges);
        await Save(next, new KnowledgeGraphChanged(next.Revision, next.Nodes.Length, next.Edges.Length, "delete-edge")).ConfigureAwait(true);
    }

    public Task<KnowledgeGraphView> QueryGraphAsync(string rootId, int depth = 2, CancellationToken ct = default)
        => GetGraphViewAsync(rootId, depth, ct);

    public Task<KnowledgeGraphView> GetGraphViewAsync(string? rootId = null, int depth = 2, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var nodes = State.Nodes.Select(ToModel).ToList();
        var edges = State.Edges.Select(ToModel).ToList();
        return Task.FromResult(TraverseSubgraph(nodes, edges, rootId, depth));
    }

    // Breadth-first from the root along edges in either direction, at most depth hops (0 to 10); no root is the whole graph.
    private static KnowledgeGraphView TraverseSubgraph(List<KnowledgeNode> nodes, List<KnowledgeEdge> edges, string? rootId, int depth)
    {
        if (string.IsNullOrWhiteSpace(rootId))
        {
            return new KnowledgeGraphView(nodes, edges, rootId);
        }

        if (!nodes.Any(n => string.Equals(n.Id, rootId, StringComparison.Ordinal)))
        {
            return new KnowledgeGraphView([], [], rootId);
        }

        var maxDepth = Math.Clamp(depth, 0, 10);
        var visited = new HashSet<string>(StringComparer.Ordinal) { rootId };
        var traversed = new List<KnowledgeEdge>();
        var currentLevel = new HashSet<string>(StringComparer.Ordinal) { rootId };

        for (var d = 0; d < maxDepth && currentLevel.Count > 0; d++)
        {
            var nextLevel = new HashSet<string>(StringComparer.Ordinal);
            foreach (var currentId in currentLevel)
            {
                foreach (var edge in edges)
                {
                    if (string.Equals(edge.SourceId, currentId, StringComparison.Ordinal))
                    {
                        traversed.Add(edge);
                        if (visited.Add(edge.TargetId)) { nextLevel.Add(edge.TargetId); }
                    }
                    else if (string.Equals(edge.TargetId, currentId, StringComparison.Ordinal))
                    {
                        traversed.Add(edge);
                        if (visited.Add(edge.SourceId)) { nextLevel.Add(edge.SourceId); }
                    }
                }
            }
            currentLevel = nextLevel;
        }

        var resultNodes = nodes.Where(n => visited.Contains(n.Id)).ToList();
        var distinctEdges = traversed.GroupBy(e => (e.SourceId, e.TargetId, e.Relation)).Select(g => g.First()).ToList();
        return new KnowledgeGraphView(resultNodes, distinctEdges, rootId);
    }

    // Hybrid recall over this store's own graph: lexical seeds and local-embedding seeds, stored vectors that look like a seed, then
    // personalized PageRank from the seeds along the relations, then the shortest path back to a seed as the explanation. Linear in
    // nodes and edges; the graph snapshot is cached by revision and each node's local embedding while its label is unchanged.
    public Task<IReadOnlyList<KnowledgeRecallHit>> SemanticSearchAsync(string query, int limit = 10, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(query) || limit <= 0 || State.Nodes.Length == 0)
        {
            return Task.FromResult<IReadOnlyList<KnowledgeRecallHit>>([]);
        }

        var terms = HybridMemoryScorer.Tokenize(query);
        var queryVector = HybridMemoryEmbedder.LocalDeterministicEmbed(query);
        var graph = Graph();
        var seeds = new float[graph.NodeCount];
        var seeded = new List<int>();
        for (var i = 0; i < State.Nodes.Length; i++)
        {
            var node = State.Nodes[i];
            var text = $"{node.Label} {node.Type} {string.Join(" ", node.Properties.Select(p => $"{p.Key} {p.Value}"))}";
            var lexical = LexicalScore(text, terms, node.Importance);
            var cosine = HybridMemoryScorer.Cosine(queryVector, LocalVector(node));
            var semantic = cosine >= MinSemanticSeed ? 0.7 * cosine * (1.0 + (node.Importance / 10.0)) : 0;
            var score = (float)Math.Max(lexical, semantic);
            if (score > 0) { seeds[i] = score; seeded.Add(i); }
        }
        if (seeded.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<KnowledgeRecallHit>>([]);
        }
        // Nodes that look like a seed (cosine over stored vectors) join the seed set at half weight.
        foreach (var s in seeded.ToArray())
        {
            if (State.Nodes[s].Vector is not { Length: > 0 } seedVector) { continue; }
            for (var i = 0; i < State.Nodes.Length; i++)
            {
                if (i == s || seeds[i] > 0 || State.Nodes[i].Vector is not { Length: > 0 } candidate || candidate.Length != seedVector.Length) { continue; }
                var similarity = HybridMemoryScorer.CosineSimilarity(seedVector, candidate);
                if (similarity > 0.5) { seeds[i] = (float)(seeds[s] * similarity * 0.5); }
            }
        }

        var rank = DigitalBrain.Graph.GraphCompute.PageRank(graph, seeds);
        // A node is reached when the walk favours it over a uniform one, or when it sits at most two relations from a seed.
        var near = new HashSet<int>();
        foreach (var s in seeded)
        {
            near.UnionWith(DigitalBrain.Graph.GraphCompute.Neighbourhood(graph, s, MaxReachHops));
        }
        var scored = new List<(int Index, double Score)>(graph.NodeCount);
        for (var i = 0; i < graph.NodeCount; i++)
        {
            var spread = rank[i] * graph.NodeCount;
            var score = (0.6 * seeds[i]) + (0.3 * spread) + (0.1 * State.Nodes[i].Importance / 10.0);
            if (seeds[i] > 0 || spread > 1.0 || near.Contains(i)) { scored.Add((i, (double)score)); }
        }
        var hits = new List<KnowledgeRecallHit>();
        foreach (var (index, score) in scored.OrderByDescending(x => x.Score).ThenBy(x => State.Nodes[x.Index].Id, StringComparer.Ordinal).Take(limit))
        {
            IReadOnlyList<string>? path = null;
            if (seeds[index] <= 0)
            {
                path = seeded
                    .Select(s => DigitalBrain.Graph.GraphCompute.ShortestPath(graph, s, index, 3))
                    .Where(p => p is not null)
                    .MinBy(p => p!.Nodes.Length)?.Nodes;
            }
            hits.Add(new KnowledgeRecallHit(ToModel(State.Nodes[index]), score, path));
        }
        return Task.FromResult<IReadOnlyList<KnowledgeRecallHit>>(hits);
    }

    private DigitalBrain.Graph.GraphSnapshot? _graph;
    private readonly Dictionary<string, (string Label, float[] Vector)> _localVectors = new(StringComparer.Ordinal);

    // The store's own graph in compressed sparse row form: node i is State.Nodes[i]; relations are edges with their weight.
    private DigitalBrain.Graph.GraphSnapshot Graph()
    {
        if (_graph is { } cached && cached.Revision == State.Revision) { return cached; }
        var sink = new DigitalBrain.Graph.GraphSink();
        foreach (var node in State.Nodes)
        {
            sink.Node(node.Id, string.Equals(node.Type, "entity", StringComparison.OrdinalIgnoreCase) ? DigitalBrain.Graph.GraphNodeKind.Entity : DigitalBrain.Graph.GraphNodeKind.Fact, node.Label);
        }
        foreach (var edge in State.Edges)
        {
            var from = sink.IndexOf(edge.SourceId);
            var to = sink.IndexOf(edge.TargetId);
            if (from >= 0 && to >= 0) { sink.Edge(from, to, DigitalBrain.Graph.GraphEdgeKind.Relates, (float)edge.Weight); }
        }
        _graph = DigitalBrain.Graph.GraphCompute.Build(sink, State.Revision);
        return _graph;
    }

    // The local embedding of a node's label, kept while the label is unchanged so a recall does not embed the whole store again.
    private float[] LocalVector(KnowledgeNodeRecord node)
    {
        if (_localVectors.TryGetValue(node.Id, out var known) && string.Equals(known.Label, node.Label, StringComparison.Ordinal))
        {
            return known.Vector;
        }

        if (_localVectors.Count > 2 * Math.Max(State.Nodes.Length, 64))
        {
            _localVectors.Clear();
        }

        var vector = HybridMemoryEmbedder.LocalDeterministicEmbed(node.Label);
        _localVectors[node.Id] = (node.Label, vector);
        return vector;
    }

    private string? StampedCaller() => DigitalBrain.Access.CallerRules.ActsFor(Context.Caller);

    private KnowledgeNodeRecord Record(KnowledgeNode node, DateTimeOffset now) => new()
    {
        Id = node.Id.Trim(),
        Label = node.Label?.Trim() ?? node.Id.Trim(),
        Type = node.Type?.Trim() ?? "entity",
        Properties = (node.Properties ?? new Dictionary<string, string>(StringComparer.Ordinal))
            .Select(p => new KnowledgePropertyRecord { Key = p.Key, Value = p.Value })
            .ToArray(),
        Vector = node.Vector,
        Importance = Math.Clamp(node.Importance, 0.1, 10.0),
        CreatedAt = node.CreatedAt == default ? now : node.CreatedAt,
        UpdatedAt = now,
        Writer = Id.ToString(),
        Caller = StampedCaller(),
        StampedAt = now
    };

    private KnowledgeEdgeRecord Record(KnowledgeEdge edge, DateTimeOffset now) => new()
    {
        SourceId = edge.SourceId.Trim(),
        TargetId = edge.TargetId.Trim(),
        Relation = edge.Relation.Trim(),
        Weight = Math.Clamp(edge.Weight, 0.01, 100.0),
        Metadata = (edge.Metadata ?? new Dictionary<string, string>(StringComparer.Ordinal))
            .Select(m => new KnowledgePropertyRecord { Key = m.Key, Value = m.Value })
            .ToArray(),
        CreatedAt = edge.CreatedAt == default ? now : edge.CreatedAt,
        Writer = Id.ToString(),
        Caller = StampedCaller(),
        StampedAt = now
    };

    // One relation between two nodes: the ids as written, the relation in any case.
    private static string EdgeKey(KnowledgeEdgeRecord e) => $"{e.SourceId}\u001f{e.TargetId}\u001f{e.Relation.ToLowerInvariant()}";

    private static KnowledgeNode ToModel(KnowledgeNodeRecord r) => new(
        r.Id,
        r.Label,
        r.Type,
        r.Properties.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal),
        r.Vector,
        r.Importance,
        r.CreatedAt,
        r.UpdatedAt,
        r.Writer is { } writer ? new Provenance(writer, r.Caller, r.StampedAt) : null);

    private static KnowledgeEdge ToModel(KnowledgeEdgeRecord r) => new(
        r.SourceId,
        r.TargetId,
        r.Relation,
        r.Weight,
        r.Metadata.ToDictionary(m => m.Key, m => m.Value, StringComparer.Ordinal),
        r.CreatedAt,
        r.Writer is { } writer ? new Provenance(writer, r.Caller, r.StampedAt) : null);

    private static double LexicalScore(string document, string[] queryTerms, double importance)
    {
        var lexical = HybridMemoryScorer.LexicalScore(document, queryTerms);
        return lexical <= 0 ? 0 : lexical * (1.0 + (importance / 10.0));
    }
}
