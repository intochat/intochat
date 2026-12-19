using System.Globalization;
using System.Text.RegularExpressions;
using DigitalBrain.UI;

namespace IntoChat.OS.Modules.UI.Controls;

internal static partial class CanvasMermaidLayout
{
    public static (IReadOnlyList<CanvasElement> Elements, IReadOnlyList<CanvasEdge> Edges) ParseAndLayoutMermaid(string source)
    {
        var graph = new MermaidGraphState();
        foreach (var rawLine in source.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            ProcessLine(rawLine.Trim(), graph);
        }

        if (graph.NodeOrder.Count == 0) { return ([], []); }
        var byLayer = ComputeLayers(graph);
        var positioned = PositionNodes(graph, byLayer);
        var resultElements = BuildResultElements(graph, positioned);
        return (resultElements, graph.Edges);
    }

    private static void ProcessLine(string line, MermaidGraphState graph)
    {
        if (line.StartsWith("%%", StringComparison.Ordinal) || line.StartsWith("```", StringComparison.Ordinal)) { return; }

        var headerMatch = MermaidHeaderRegex().Match(line);
        if (headerMatch.Success)
        {
            var dir = headerMatch.Groups["dir"].Value.ToUpperInvariant();
            graph.LeftToRight = dir is "LR" or "RL";
            return;
        }

        var subMatch = MermaidSubgraphRegex().Match(line);
        if (subMatch.Success)
        {
            PushSubgraph(subMatch, graph);
            return;
        }

        if (string.Equals(line, "end", StringComparison.OrdinalIgnoreCase))
        {
            if (graph.SubgraphStack.Count > 0) { graph.SubgraphStack.Pop(); }
            return;
        }

        var edgeMatches = MermaidEdgeOpRegex().Matches(line);
        if (edgeMatches.Count > 0)
        {
            ParseEdges(line, edgeMatches, graph);
            return;
        }

        if (MermaidNodeRegex().IsMatch(line)) { ParseNodeToken(line, graph); }
    }

    private static void PushSubgraph(Match subMatch, MermaidGraphState graph)
    {
        var subId = subMatch.Groups["id"].Value;
        var rawTitle = subMatch.Groups["bracketTitle"].Success
            ? subMatch.Groups["bracketTitle"].Value
            : subMatch.Groups["plainTitle"].Success
                ? subMatch.Groups["plainTitle"].Value
                : subId;
        var subTitle = string.IsNullOrWhiteSpace(rawTitle) ? subId : rawTitle.Trim('"', ' ');
        var sg = ($"frame-{subId}", subTitle, new List<string>());
        graph.Subgraphs.Add(sg);
        graph.SubgraphStack.Push(sg);
    }

    private static void ParseEdges(string line, MatchCollection edgeMatches, MermaidGraphState graph)
    {
        var lhsStart = 0;
        var previousNodeId = string.Empty;
        for (var i = 0; i < edgeMatches.Count; i++)
        {
            var opMatch = edgeMatches[i];
            var lhs = line[lhsStart..opMatch.Index].Trim();
            if (!string.IsNullOrEmpty(lhs)) { previousNodeId = ParseNodeToken(lhs, graph); }
            var rhsStart = opMatch.Index + opMatch.Length;
            var rhsEnd = i + 1 < edgeMatches.Count ? edgeMatches[i + 1].Index : line.Length;
            var rhsId = ParseNodeToken(line[rhsStart..rhsEnd].Trim(), graph);
            if (!string.IsNullOrEmpty(previousNodeId))
            {
                graph.EdgeCounter++;
                var op = opMatch.Groups["op"].Value;
                var label = opMatch.Groups["label"].Success ? opMatch.Groups["label"].Value.Trim() : null;
                var edgeId = string.Create(CultureInfo.InvariantCulture, $"edge-{graph.EdgeCounter}-{previousNodeId}-{rhsId}");
                graph.Edges.Add(new CanvasEdge(edgeId, previousNodeId, rhsId, string.IsNullOrEmpty(label) ? null : label, !op.StartsWith("---", StringComparison.Ordinal)));
            }
            previousNodeId = rhsId;
            lhsStart = rhsEnd;
        }
    }

    private static string ParseNodeToken(string token, MermaidGraphState graph)
    {
        var clean = token.Trim();
        var m = MermaidNodeRegex().Match(clean);
        if (!m.Success)
        {
            var bareId = clean.Split([' ', ';'], StringSplitOptions.RemoveEmptyEntries)[0];
            graph.RegisterNode(bareId, null, null);
            return bareId;
        }

        var id = m.Groups["id"].Value;
        var (shape, label) = ExtractNodeShape(m);
        graph.RegisterNode(id, shape, label);
        return id;
    }

    private static (CanvasShape? Shape, string? Label) ExtractNodeShape(Match m)
    {
        if (m.Groups["circle"].Success) { return (CanvasShape.Ellipse, m.Groups["circle"].Value.Trim('"', ' ')); }
        if (m.Groups["round"].Success) { return (CanvasShape.Rect, m.Groups["round"].Value.Trim('"', ' ')); }
        if (m.Groups["diamond"].Success) { return (CanvasShape.Diamond, m.Groups["diamond"].Value.Trim('"', ' ')); }
        if (m.Groups["rect"].Success) { return (CanvasShape.Rect, m.Groups["rect"].Value.Trim('"', ' ')); }
        return (null, null);
    }

    private static Dictionary<int, List<string>> ComputeLayers(MermaidGraphState graph)
    {
        var inDegree = graph.NodeOrder.ToDictionary(id => id, _ => 0, StringComparer.Ordinal);
        var outgoing = graph.NodeOrder.ToDictionary(id => id, _ => new List<string>(), StringComparer.Ordinal);
        foreach (var edge in graph.Edges)
        {
            if (edge.FromNodeId != edge.ToNodeId && outgoing.TryGetValue(edge.FromNodeId, out var targets))
            {
                targets.Add(edge.ToNodeId);
                inDegree[edge.ToNodeId] = inDegree.GetValueOrDefault(edge.ToNodeId) + 1;
            }
        }

        var layerOf = RunLayerBfs(graph.NodeOrder, inDegree, outgoing);
        var byLayer = new Dictionary<int, List<string>>();
        foreach (var id in graph.NodeOrder)
        {
            var layer = layerOf[id];
            if (!byLayer.TryGetValue(layer, out var bucket)) { bucket = []; byLayer[layer] = bucket; }
            bucket.Add(id);
        }
        return byLayer;
    }

    private static Dictionary<string, int> RunLayerBfs(
        List<string> nodeOrder,
        Dictionary<string, int> inDegree,
        Dictionary<string, List<string>> outgoing)
    {
        var layerOf = new Dictionary<string, int>(StringComparer.Ordinal);
        var queue = new Queue<string>(nodeOrder.Where(id => inDegree[id] == 0));
        foreach (var root in queue) { layerOf[root] = 0; }
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            var nextLayer = layerOf[current] + 1;
            foreach (var target in outgoing[current])
            {
                if (!layerOf.TryGetValue(target, out var existing) || nextLayer > existing) { layerOf[target] = nextLayer; }
                if (--inDegree[target] <= 0 && !queue.Contains(target)) { queue.Enqueue(target); }
            }
        }
        foreach (var id in nodeOrder) { layerOf.TryAdd(id, 0); }
        return layerOf;
    }

    private static Dictionary<string, CanvasElement> PositionNodes(MermaidGraphState graph, Dictionary<int, List<string>> byLayer)
    {
        var positioned = new Dictionary<string, CanvasElement>(StringComparer.Ordinal);
        foreach (var (layer, ids) in byLayer.OrderBy(kv => kv.Key))
        {
            for (var idx = 0; idx < ids.Count; idx++)
            {
                var id = ids[idx];
                var (shape, label, _) = graph.Nodes[id];
                var x = graph.LeftToRight ? 64 + layer * 240.0 : 64 + idx * 220.0;
                var y = graph.LeftToRight ? 64 + idx * 110.0 : 64 + layer * 130.0;
                positioned[id] = new CanvasElement(id, shape, label, x, y, 180, 68, CanvasSceneMutator.DefaultColorFor(shape));
            }
        }
        return positioned;
    }

    private static List<CanvasElement> BuildResultElements(MermaidGraphState graph, Dictionary<string, CanvasElement> positioned)
    {
        var result = new List<CanvasElement>();
        foreach (var sg in graph.Subgraphs)
        {
            var members = sg.NodeIds.Distinct(StringComparer.Ordinal).Where(positioned.ContainsKey).Select(id => positioned[id]).ToArray();
            if (members.Length == 0) { continue; }
            var minX = members.Min(m => m.X) - 24;
            var minY = members.Min(m => m.Y) - 42;
            var maxX = members.Max(m => m.X + m.Width) + 24;
            var maxY = members.Max(m => m.Y + m.Height) + 24;
            result.Add(new CanvasElement(sg.Id, CanvasShape.Frame, sg.Title, minX, minY, maxX - minX, maxY - minY, "#64748b"));
        }

        foreach (var id in graph.NodeOrder) { result.Add(positioned[id]); }
        return result;
    }

    [GeneratedRegex(@"^(?:flowchart|graph)\s+(?<dir>TD|TB|BT|LR|RL)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex MermaidHeaderRegex();

    [GeneratedRegex(@"^subgraph\s+(?<id>[A-Za-z0-9_\-]+)(?:\s+\[(?<bracketTitle>[^\]]+)\]|\s+(?<plainTitle>.+))?$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex MermaidSubgraphRegex();

    [GeneratedRegex(@"\s*(?<op>-->|-\.->|---|==>)(?:\|(?<label>[^|]+)\|)?\s*", RegexOptions.Compiled)]
    private static partial Regex MermaidEdgeOpRegex();

    [GeneratedRegex(@"^(?<id>[A-Za-z0-9_\-]+)(?:\(\((?<circle>[^)]+)\)\)|\((?<round>[^)]+)\)|\{(?<diamond>[^}]+)\}|\[(?<rect>[^\]]+)\])?$", RegexOptions.Compiled)]
    private static partial Regex MermaidNodeRegex();

    private sealed class MermaidGraphState
    {
        public bool LeftToRight { get; set; }
        public Dictionary<string, (CanvasShape Shape, string Label, string? SubgraphId)> Nodes { get; } = new(StringComparer.Ordinal);
        public List<string> NodeOrder { get; } = [];
        public List<CanvasEdge> Edges { get; } = [];
        public List<(string Id, string Title, List<string> NodeIds)> Subgraphs { get; } = [];
        public Stack<(string Id, string Title, List<string> NodeIds)> SubgraphStack { get; } = [];
        public int EdgeCounter { get; set; }

        public void RegisterNode(string id, CanvasShape? shape, string? label)
        {
            var currentSubgraph = SubgraphStack.Count > 0 ? SubgraphStack.Peek().Id : null;
            if (!Nodes.TryGetValue(id, out var existing))
            {
                Nodes[id] = (shape ?? CanvasShape.Rect, string.IsNullOrWhiteSpace(label) ? id : label, currentSubgraph);
                NodeOrder.Add(id);
                if (SubgraphStack.Count > 0) { SubgraphStack.Peek().NodeIds.Add(id); }
                return;
            }

            Nodes[id] = (shape ?? existing.Shape, !string.IsNullOrWhiteSpace(label) ? label : existing.Label, existing.SubgraphId ?? currentSubgraph);
            if (existing.SubgraphId is null && currentSubgraph is not null && SubgraphStack.Count > 0)
            {
                SubgraphStack.Peek().NodeIds.Add(id);
            }
        }
    }
}
