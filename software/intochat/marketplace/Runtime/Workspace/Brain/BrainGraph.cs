using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using IntoChat.Sdk.Sandbox;
using AppGrainType = IntoChat.Sdk.Sandbox.Primitives.AppGrainType;
using HostAppRef = IntoChat.Sdk.Sandbox.Primitives.AppRef;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Brain;

internal static class BrainGraph
{
    public const string Unit = BrainTopologyNode.UnitRole;
    public const string App = BrainTopologyNode.AppRole;
    public const string Script = BrainTopologyNode.ScriptRole;
    public const string Control = BrainTopologyNode.ControlRole;
    public const string Relate = BrainTopologyNode.RelateRole;
    public const string Kernel = BrainTopologyNode.KernelRole;
    public const string Draft = "draft";
    public const string GateSuffix = "#gate";
    public const double Spacing = 150;
    public const double MinRadius = 160;

    private static readonly HashSet<string> NoUnits = [];
    private static readonly string[] Communities = [Kernel, Relate, App, Control, Script, Unit, Draft];

    public static string NodeKey(string id) => $"node:{id}";

    public static string RoleOf(DigitalBrain.NeuronId id, IReadOnlySet<string> units)
    {
        ArgumentNullException.ThrowIfNull(units);
        return id.Key == BrainTopologyNode.UnitStateKey && units.Contains(id.Type) ? Unit
            : id.Type.StartsWith(BrainTopologyNode.ControlTypePrefix, StringComparison.Ordinal) ? Control
            : HostAppRef.TryParse(id.Brain, id.ToString(), out _) || id.Type == AppGrainType.Name || id.Type.StartsWith(HostAppRef.ScreenTypePrefix, StringComparison.Ordinal) ? App
            : id.Type == IScriptCursor.SubscriberType ? Script
            : Kernel;
    }

    public static string RoleOf(string id, IReadOnlySet<string> units)
        => DigitalBrain.NeuronId.TryParse(id, null, out var neuron) ? RoleOf(neuron, units) : Kernel;

    public static IReadOnlySet<string> UnitsOf(BrainTopology topology)
    {
        ArgumentNullException.ThrowIfNull(topology);
        return topology.Nodes.Where(node => node.Role == Unit).Select(node => AliasOf(node.Id)).OfType<string>().ToHashSet(StringComparer.Ordinal);
    }

    public static bool IsScript(string id, string script)
        => DigitalBrain.NeuronId.TryParse(id, null, out var neuron) && RoleOf(neuron, NoUnits) == Script && IScriptCursor.ScriptOf(neuron) == script;

    public static (string From, string To, string Alias)? ParseEdge(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!key.StartsWith("edge:", StringComparison.Ordinal)) { return null; }
        var body = key["edge:".Length..];
        var arrow = body.IndexOf('→', StringComparison.Ordinal);
        if (arrow <= 0) { return null; }
        var rest = body[(arrow + 1)..];
        var colon = rest.LastIndexOf(':');
        return colon <= 0 || colon == rest.Length - 1 ? null : (body[..arrow], rest[..colon], rest[(colon + 1)..]);
    }

    public static string EdgeKey(string from, string to, string alias) => $"edge:{from}→{to}:{alias}";

    public static string EdgeLabel(string alias, string kind) => kind == "gate" ? alias + GateSuffix : alias;

    public static string? AliasOf(string id)
    {
        var parts = id.Split('/');
        return parts.Length == 3 && parts[2] == BrainTopologyNode.UnitStateKey ? parts[1] : null;
    }

    public static string PulseKey(string traceId) => $"pulse:{traceId}";

    public static string DraftId(string alias) => $"draft:{alias}";

    public static BrainSceneNode Build(BrainTopology topology, string? selection, Func<string?, Command> select)
    {
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(select);
        var (members, seen) = CollectMembers(topology);
        var placed = members
            .Select((member, order) => (Member: member, Order: order))
            .OrderBy(static m => Array.IndexOf(Communities, m.Member.Kind))
            .ThenBy(static m => m.Order)
            .ToArray();
        var layout = Layout(placed.Length);
        var nodes = new BrainGraphNode[members.Count];
        for (var i = 0; i < placed.Length; i++)
        {
            var (id, label, kind, subtitle, status) = placed[i].Member;
            var (x, y, z) = layout[i];
            nodes[placed[i].Order] = new BrainGraphNode(id, label, $"neuron://{id}", kind, x, y, z,
                Status: status ?? (kind == Draft ? "building" : "idle"), Subtitle: subtitle,
                Select: new Button(NodeKey(id), label, select(NodeKey(id))));
        }
        var synapses = topology.Edges
            .Where(edge => seen.Contains(edge.TargetId))
            .Select(edge => new BrainGraphSynapse(edge.SourceId, edge.TargetId, EdgeLabel(edge.SignalType, edge.Kind)))
            .Distinct()
            .ToArray();
        return new BrainSceneNode(nodes, synapses, selection is not null && seen.Contains(selection) ? selection : null) { Select = select(null) };
    }

    private static (List<(string Id, string Label, string Kind, string? Subtitle, string? Status)> Members, HashSet<string> Seen) CollectMembers(BrainTopology topology)
    {
        List<(string Id, string Label, string Kind, string? Subtitle, string? Status)> members = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (var node in topology.Nodes)
        {
            if (!seen.Add(node.Id)) { continue; }
            var kind = Communities.Contains(node.Role) ? node.Role : Kernel;
            members.Add((node.Id, node.Label, kind, node.Subtitle, node.Status));
        }
        return (members, seen);
    }

    public static (double X, double Y, double Z)[] Layout(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (count == 0) { return []; }
        if (count == 1) { return [(0, 0, 0)]; }
        var radius = Math.Max(MinRadius, Spacing * Math.Sqrt(count / (4 * Math.PI)) * 1.25);
        var golden = Math.PI * (3 - Math.Sqrt(5));
        var points = new (double, double, double)[count];
        for (var i = 0; i < count; i++)
        {
            var y = 1 - (2.0 * i + 1) / count;
            var ring = Math.Sqrt(1 - y * y);
            var theta = golden * i;
            points[i] = (Math.Round(radius * ring * Math.Cos(theta), 2), Math.Round(radius * y, 2), Math.Round(radius * ring * Math.Sin(theta), 2));
        }
        return points;
    }
}