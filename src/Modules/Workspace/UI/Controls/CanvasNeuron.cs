/*
# Canvas

A control neuron: an interactive diagram canvas supporting geometric shapes, directed/undirected edges, optimistic-revision
element updates, and deterministic Mermaid flowchart/graph layout import.
*/
using System.Globalization;
using System.Text.RegularExpressions;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.UI.Controls;
using DigitalBrain.Units;

namespace IntoChat.OS.Modules.UI.Controls;

/// <summary>Interactive canvas control neuron (<c>control.canvas</c>).</summary>
[Neuron("control.canvas")]
[Publishes(typeof(CanvasElementAdded))]
[Publishes(typeof(CanvasEdgeConnected))]
[Publishes(typeof(CanvasElementUpdated))]
[Publishes(typeof(CanvasSceneImported))]
[Publishes(typeof(CanvasCleared))]
[Publishes(typeof(SelectionChanged))]
public sealed partial class CanvasNeuron : ControlNeuron<CanvasState, CanvasProps>, IMarkdrawCanvas
{
    /// <summary>Adds or replaces a node on the canvas.</summary>
    [On]
    public Task AddNode(AddNode command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Label);
        if (command.Width <= 0 || command.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(command), "Node width and height must be positive.");
        }

        var id = command.Id.Trim();
        var shape = ParseShape(command.Shape);
        var element = new CanvasElement(id, shape, command.Label.Trim(), command.X, command.Y, command.Width, command.Height, command.Color);

        var nextElements = State.Elements.Where(existing => existing.Id != id).Append(element).TakeLast(CanvasState.MaxElements).ToArray();
        var nextRev = State.Revision + 1;
        return Show(
            State with { Revision = nextRev, Elements = nextElements, LastError = null },
            new CanvasElementAdded(id, nextRev));
    }

    /// <summary>Connects two existing nodes on the canvas with an edge.</summary>
    [On]
    public Task ConnectEdge(ConnectEdge command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.FromNodeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.ToNodeId);

        var fromId = command.FromNodeId.Trim();
        var toId = command.ToNodeId.Trim();
        if (!State.Elements.Any(e => e.Id == fromId) || !State.Elements.Any(e => e.Id == toId))
        {
            throw new ActivationRefusedException(CanvasRefusals.UnknownNode);
        }

        var id = command.Id.Trim();
        var edge = new CanvasEdge(id, fromId, toId, string.IsNullOrWhiteSpace(command.Label) ? null : command.Label.Trim(), command.Directed);
        var nextEdges = State.Edges.Where(existing => existing.Id != id).Append(edge).ToArray();
        var nextRev = State.Revision + 1;
        return Show(
            State with { Revision = nextRev, Edges = nextEdges, LastError = null },
            new CanvasEdgeConnected(id, fromId, toId, nextRev));
    }

    /// <summary>Updates an existing element's coordinates or label using optional optimistic revision concurrency.</summary>
    [On]
    public Task UpdateElement(UpdateElement command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Id);

        if (command.ExpectedRevision is { } expected && expected != State.Revision)
        {
            throw new ActivationRefusedException(CanvasRefusals.RevisionConflict);
        }

        var id = command.Id.Trim();
        var index = -1;
        for (var i = 0; i < State.Elements.Count; i++)
        {
            if (State.Elements[i].Id == id) { index = i; break; }
        }
        if (index < 0)
        {
            throw new ActivationRefusedException(CanvasRefusals.UnknownNode);
        }

        var current = State.Elements[index];
        var updated = current with
        {
            X = command.X ?? current.X,
            Y = command.Y ?? current.Y,
            Label = command.Label is null ? current.Label : command.Label.Trim(),
        };

        var nextElements = State.Elements.ToArray();
        nextElements[index] = updated;
        var nextRev = State.Revision + 1;
        return Show(
            State with { Revision = nextRev, Elements = nextElements, LastError = null },
            new CanvasElementUpdated(id, nextRev));
    }

    /// <summary>Clears all elements and edges from the canvas.</summary>
    [On]
    public Task Clear(Clear command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var nextRev = State.Revision + 1;
        return Show(
            State with { Revision = nextRev, Elements = [], Edges = [], SelectedElementId = null, LastError = null },
            new CanvasCleared(nextRev));
    }

    /// <summary>Selects a canvas element by id.</summary>
    [On]
    public Task Select(DigitalBrain.UI.Commands.Select command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Id);
        if (Props?.SelectedElementId is not null) { return Publish(new SelectionChanged(command.Id)); }
        return command.Id == State.SelectedElementId ? Task.CompletedTask : Show(State with { SelectedElementId = command.Id }, new SelectionChanged(command.Id));
    }

    /// <summary>Parses a Mermaid <c>flowchart</c> or <c>graph</c> diagram and lays out shapes and edges deterministically.</summary>
    [On]
    public Task ImportMermaid(ImportMermaid command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.MermaidSource);

        var (elements, edges) = ParseAndLayoutMermaid(command.MermaidSource);
        if (elements.Count == 0)
        {
            throw new ActivationRefusedException(CanvasRefusals.InvalidMermaid);
        }

        var nextRev = State.Revision + 1;
        return Show(
            State with
            {
                Revision = nextRev,
                Elements = elements.Take(CanvasState.MaxElements).ToArray(),
                Edges = edges,
                SelectedElementId = null,
                LastError = null,
            },
            new CanvasSceneImported(elements.Count, edges.Count, nextRev));
    }

    /// <summary>Synchronizes serialized Markdraw DSL edits from the client canvas widget without doubling child paths.</summary>
    [On]
    public Task Sync(SyncCanvas command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (string.IsNullOrWhiteSpace(command.Markdraw))
        {
            return Task.CompletedTask;
        }

        var (elements, edges) = ParseMarkdrawDsl(command.Markdraw);
        if (elements.SequenceEqual(State.Elements) && edges.SequenceEqual(State.Edges))
        {
            return Task.CompletedTask;
        }

        var nextRev = State.Revision + 1;
        return Show(
            State with
            {
                Revision = nextRev,
                Elements = elements.Take(CanvasState.MaxElements).ToArray(),
                Edges = edges,
                LastError = null,
            },
            new CanvasSceneImported(elements.Count, edges.Count, nextRev));
    }

    private static (IReadOnlyList<CanvasElement> Elements, IReadOnlyList<CanvasEdge> Edges) ParseMarkdrawDsl(string markdraw)
    {
        var elements = new List<CanvasElement>();
        var edges = new List<CanvasEdge>();
        var edgeIdx = 0;
        var lines = markdraw.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        foreach (var line in lines)
        {
            var shapeMatch = MarkdrawShapeLineRegex().Match(line);
            if (shapeMatch.Success)
            {
                var shape = ParseShape(shapeMatch.Groups["shape"].Value);
                var id = shapeMatch.Groups["id"].Value;
                var x = double.Parse(shapeMatch.Groups["x"].Value, CultureInfo.InvariantCulture);
                var y = double.Parse(shapeMatch.Groups["y"].Value, CultureInfo.InvariantCulture);
                var w = double.Parse(shapeMatch.Groups["w"].Value, CultureInfo.InvariantCulture);
                var h = double.Parse(shapeMatch.Groups["h"].Value, CultureInfo.InvariantCulture);
                var label = shapeMatch.Groups["label"].Value.Replace("\\\"", "\"", StringComparison.Ordinal);
                elements.Add(new CanvasElement(id, shape, label, x, y, Math.Max(1, w), Math.Max(1, h), DefaultColorFor(shape)));
                continue;
            }

            var arrowMatch = MarkdrawArrowLineRegex().Match(line);
            if (arrowMatch.Success)
            {
                edgeIdx++;
                var fromId = arrowMatch.Groups["from"].Value;
                var toId = arrowMatch.Groups["to"].Value;
                var label = arrowMatch.Groups["label"].Success
                    ? arrowMatch.Groups["label"].Value.Replace("\\\"", "\"", StringComparison.Ordinal)
                    : null;
                edges.Add(new CanvasEdge($"edge-{edgeIdx}-{fromId}-{toId}", fromId, toId, label));
            }
        }

        return (elements, edges);
    }

    protected override View Render(CanvasState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new(Key, new CanvasView(Key, state.Revision, state.Elements, state.Edges, state.SelectedElementId, state.LastError));
    }

    private static CanvasShape ParseShape(string raw) => (raw ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "rect" or "rectangle" => CanvasShape.Rect,
        "diamond" => CanvasShape.Diamond,
        "ellipse" or "circle" => CanvasShape.Ellipse,
        "frame" or "subgraph" => CanvasShape.Frame,
        "text" => CanvasShape.Text,
        "note" => CanvasShape.Note,
        "freedraw" => CanvasShape.Freedraw,
        _ when Enum.TryParse<CanvasShape>(raw, ignoreCase: true, out var parsed) => parsed,
        _ => throw new ArgumentException($"Unsupported canvas shape '{raw}'.", nameof(raw)),
    };

    /// <summary>Deterministic Mermaid <c>flowchart TD/LR</c> and <c>graph TD/LR</c> parser and layered layout engine.</summary>
    public static (IReadOnlyList<CanvasElement> Elements, IReadOnlyList<CanvasEdge> Edges) ParseAndLayoutMermaid(string source)
    {
        var lines = source.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        var leftToRight = false;
        var nodes = new Dictionary<string, (CanvasShape Shape, string Label, string? SubgraphId)>(StringComparer.Ordinal);
        var nodeOrder = new List<string>();
        var edges = new List<CanvasEdge>();
        var subgraphs = new List<(string Id, string Title, List<string> NodeIds)>();
        var subgraphStack = new Stack<(string Id, string Title, List<string> NodeIds)>();
        var edgeCounter = 0;

        void RegisterNode(string id, CanvasShape? shape, string? label)
        {
            var currentSubgraph = subgraphStack.Count > 0 ? subgraphStack.Peek().Id : null;
            if (!nodes.TryGetValue(id, out var existing))
            {
                nodes[id] = (shape ?? CanvasShape.Rect, string.IsNullOrWhiteSpace(label) ? id : label, currentSubgraph);
                nodeOrder.Add(id);
                if (subgraphStack.Count > 0)
                {
                    subgraphStack.Peek().NodeIds.Add(id);
                }
            }
            else
            {
                var updatedShape = shape ?? existing.Shape;
                var updatedLabel = !string.IsNullOrWhiteSpace(label) ? label : existing.Label;
                var updatedSubgraph = existing.SubgraphId ?? currentSubgraph;
                nodes[id] = (updatedShape, updatedLabel, updatedSubgraph);
                if (existing.SubgraphId is null && currentSubgraph is not null && subgraphStack.Count > 0)
                {
                    subgraphStack.Peek().NodeIds.Add(id);
                }
            }
        }

        string ParseNodeToken(string token)
        {
            var clean = token.Trim();
            var m = MermaidNodeRegex().Match(clean);
            if (!m.Success)
            {
                var bareId = clean.Split([' ', ';'], StringSplitOptions.RemoveEmptyEntries)[0];
                RegisterNode(bareId, null, null);
                return bareId;
            }

            var id = m.Groups["id"].Value;
            if (m.Groups["circle"].Success)
            {
                RegisterNode(id, CanvasShape.Ellipse, m.Groups["circle"].Value.Trim('"', ' '));
            }
            else if (m.Groups["round"].Success)
            {
                RegisterNode(id, CanvasShape.Rect, m.Groups["round"].Value.Trim('"', ' '));
            }
            else if (m.Groups["diamond"].Success)
            {
                RegisterNode(id, CanvasShape.Diamond, m.Groups["diamond"].Value.Trim('"', ' '));
            }
            else if (m.Groups["rect"].Success)
            {
                RegisterNode(id, CanvasShape.Rect, m.Groups["rect"].Value.Trim('"', ' '));
            }
            else
            {
                RegisterNode(id, null, null);
            }
            return id;
        }

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.StartsWith("%%", StringComparison.Ordinal) || line.StartsWith("```", StringComparison.Ordinal))
            {
                continue;
            }

            var headerMatch = MermaidHeaderRegex().Match(line);
            if (headerMatch.Success)
            {
                var dir = headerMatch.Groups["dir"].Value.ToUpperInvariant();
                leftToRight = dir is "LR" or "RL";
                continue;
            }

            var subMatch = MermaidSubgraphRegex().Match(line);
            if (subMatch.Success)
            {
                var subId = subMatch.Groups["id"].Value;
                var rawTitle = subMatch.Groups["bracketTitle"].Success
                    ? subMatch.Groups["bracketTitle"].Value
                    : subMatch.Groups["plainTitle"].Success
                        ? subMatch.Groups["plainTitle"].Value
                        : subId;
                var subTitle = string.IsNullOrWhiteSpace(rawTitle) ? subId : rawTitle.Trim('"', ' ');
                var sg = (Id: $"frame-{subId}", Title: subTitle, NodeIds: new List<string>());
                subgraphs.Add(sg);
                subgraphStack.Push(sg);
                continue;
            }

            if (string.Equals(line, "end", StringComparison.OrdinalIgnoreCase))
            {
                if (subgraphStack.Count > 0) { subgraphStack.Pop(); }
                continue;
            }

            var edgeMatches = MermaidEdgeOpRegex().Matches(line);
            if (edgeMatches.Count > 0)
            {
                var lhsStart = 0;
                var previousNodeId = string.Empty;
                for (var i = 0; i < edgeMatches.Count; i++)
                {
                    var opMatch = edgeMatches[i];
                    var lhs = line[lhsStart..opMatch.Index].Trim();
                    if (!string.IsNullOrEmpty(lhs))
                    {
                        previousNodeId = ParseNodeToken(lhs);
                    }

                    var rhsStart = opMatch.Index + opMatch.Length;
                    var rhsEnd = i + 1 < edgeMatches.Count ? edgeMatches[i + 1].Index : line.Length;
                    var rhsSegment = line[rhsStart..rhsEnd].Trim();
                    var rhsId = ParseNodeToken(rhsSegment);

                    if (!string.IsNullOrEmpty(previousNodeId))
                    {
                        edgeCounter++;
                        var op = opMatch.Groups["op"].Value;
                        var label = opMatch.Groups["label"].Success ? opMatch.Groups["label"].Value.Trim() : null;
                        var directed = !op.StartsWith("---", StringComparison.Ordinal);
                        var edgeId = string.Create(CultureInfo.InvariantCulture, $"edge-{edgeCounter}-{previousNodeId}-{rhsId}");
                        edges.Add(new CanvasEdge(edgeId, previousNodeId, rhsId, string.IsNullOrEmpty(label) ? null : label, directed));
                    }

                    previousNodeId = rhsId;
                    lhsStart = rhsEnd;
                }
                continue;
            }

            if (MermaidNodeRegex().IsMatch(line))
            {
                ParseNodeToken(line);
            }
        }

        if (nodeOrder.Count == 0)
        {
            return ([], []);
        }

        // Compute deterministic topological layers (cycle-safe BFS).
        var inDegree = nodeOrder.ToDictionary(id => id, _ => 0, StringComparer.Ordinal);
        var outgoing = nodeOrder.ToDictionary(id => id, _ => new List<string>(), StringComparer.Ordinal);
        foreach (var edge in edges)
        {
            if (edge.FromNodeId != edge.ToNodeId && outgoing.TryGetValue(edge.FromNodeId, out var targets))
            {
                targets.Add(edge.ToNodeId);
                inDegree[edge.ToNodeId] = inDegree.GetValueOrDefault(edge.ToNodeId) + 1;
            }
        }

        var layerOf = new Dictionary<string, int>(StringComparer.Ordinal);
        var queue = new Queue<string>(nodeOrder.Where(id => inDegree[id] == 0));
        foreach (var root in queue) { layerOf[root] = 0; }

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            var nextLayer = layerOf[current] + 1;
            foreach (var target in outgoing[current])
            {
                if (!layerOf.TryGetValue(target, out var existing) || nextLayer > existing)
                {
                    layerOf[target] = nextLayer;
                }
                inDegree[target]--;
                if (inDegree[target] <= 0 && !queue.Contains(target))
                {
                    queue.Enqueue(target);
                }
            }
        }

        foreach (var id in nodeOrder)
        {
            layerOf.TryAdd(id, 0);
        }

        var byLayer = new Dictionary<int, List<string>>();
        foreach (var id in nodeOrder)
        {
            var layer = layerOf[id];
            if (!byLayer.TryGetValue(layer, out var bucket))
            {
                bucket = [];
                byLayer[layer] = bucket;
            }
            bucket.Add(id);
        }

        var positioned = new Dictionary<string, CanvasElement>(StringComparer.Ordinal);
        const double NodeW = 180;
        const double NodeH = 68;
        const double PadX = 64;
        const double PadY = 64;

        foreach (var (layer, ids) in byLayer.OrderBy(kv => kv.Key))
        {
            for (var idx = 0; idx < ids.Count; idx++)
            {
                var id = ids[idx];
                var (shape, label, _) = nodes[id];
                var x = leftToRight ? PadX + layer * 240.0 : PadX + idx * 220.0;
                var y = leftToRight ? PadY + idx * 110.0 : PadY + layer * 130.0;
                positioned[id] = new CanvasElement(id, shape, label, x, y, NodeW, NodeH, DefaultColorFor(shape));
            }
        }

        var resultElements = new List<CanvasElement>();
        foreach (var sg in subgraphs)
        {
            var members = sg.NodeIds.Distinct(StringComparer.Ordinal).Where(positioned.ContainsKey).Select(id => positioned[id]).ToArray();
            if (members.Length == 0) { continue; }
            var minX = members.Min(m => m.X) - 24;
            var minY = members.Min(m => m.Y) - 42;
            var maxX = members.Max(m => m.X + m.Width) + 24;
            var maxY = members.Max(m => m.Y + m.Height) + 24;
            resultElements.Add(new CanvasElement(sg.Id, CanvasShape.Frame, sg.Title, minX, minY, maxX - minX, maxY - minY, "#64748b"));
        }

        foreach (var id in nodeOrder)
        {
            resultElements.Add(positioned[id]);
        }

        return (resultElements, edges);
    }

    private static string DefaultColorFor(CanvasShape shape) => shape switch
    {
        CanvasShape.Diamond => "#f59e0b",
        CanvasShape.Ellipse => "#10b981",
        CanvasShape.Frame => "#64748b",
        _ => "#38bdf8",
    };

    [GeneratedRegex(@"^(?:flowchart|graph)\s+(?<dir>TD|TB|BT|LR|RL)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex MermaidHeaderRegex();

    [GeneratedRegex(@"^subgraph\s+(?<id>[A-Za-z0-9_\-]+)(?:\s+\[(?<bracketTitle>[^\]]+)\]|\s+(?<plainTitle>.+))?$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex MermaidSubgraphRegex();

    [GeneratedRegex(@"\s*(?<op>-->|-\.->|---|==>)(?:\|(?<label>[^|]+)\|)?\s*", RegexOptions.Compiled)]
    private static partial Regex MermaidEdgeOpRegex();

    [GeneratedRegex(@"^(?<id>[A-Za-z0-9_\-]+)(?:\(\((?<circle>[^)]+)\)\)|\((?<round>[^)]+)\)|\{(?<diamond>[^}]+)\}|\[(?<rect>[^\]]+)\])?$", RegexOptions.Compiled)]
    private static partial Regex MermaidNodeRegex();

    [GeneratedRegex(@"^(?<shape>rect|diamond|ellipse|frame|text|note|freedraw)\s+id=(?<id>[A-Za-z0-9_\-:]+)\s+at\s+(?<x>-?\d+(?:\.\d+)?),(?<y>-?\d+(?:\.\d+)?)\s+size\s+(?<w>\d+(?:\.\d+)?)x(?<h>\d+(?:\.\d+)?)\s+""(?<label>(?:\\.|[^""])*)""", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex MarkdrawShapeLineRegex();

    [GeneratedRegex(@"^arrow\s+from\s+(?<from>[A-Za-z0-9_\-:]+)\s+to\s+(?<to>[A-Za-z0-9_\-:]+)(?:\s+""(?<label>(?:\\.|[^""])*)"")?", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex MarkdrawArrowLineRegex();
}
