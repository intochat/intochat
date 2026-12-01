using DigitalBrain.Flows;
using DigitalBrain.UI;
using HostAppRef = IntoChat.OS.Host.Primitives.AppRef;
using AppGrainType = IntoChat.OS.Host.Primitives.AppGrainType;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Apps.Scripts;

namespace IntoChat.OS.Modules.Apps;

// The Creator's brain graph (its select commands go to the view's own neuron): a sphere per unit, compiled app and kernel neuron, a ghost per unit under construction, an edge per
// reaction or gate labelled with its alias. The inspector reads three keys: `node:<id>` (a node's select button), `edge:<from>→<to>:<alias>`
// and `pulse:<traceId>`. Edges and pulses are not nodes of the view: the renderer sends the scene's Select with their key as the value.
public static class BrainGraph
{
    public const string Unit = BrainTopologyNode.UnitRole, App = BrainTopologyNode.AppRole, Script = BrainTopologyNode.ScriptRole, Control = BrainTopologyNode.ControlRole, Relate = BrainTopologyNode.RelateRole, Kernel = BrainTopologyNode.KernelRole, Draft = "draft";
    // Mean centre-to-centre spacing between neighbouring spheres; the sphere grows with sqrt(n) to keep it.
    public const double Spacing = 150, MinRadius = 160;

    public static string NodeKey(string id) => $"node:{id}";

    // The one role rule for a neuron, given the brain's installed unit aliases: an installed unit's state neuron ({brain}/{alias}/default
    // for one of units, whatever its alias looks like), a control (every control contract's DefaultNeuronType has the control prefix),
    // a compiled app (its AppRef key, its neuron or its screen), a script's follow, or else a kernel neuron, though it be keyed default.
    public static string RoleOf(DigitalBrain.NeuronId id, IReadOnlySet<string> units)
    {
        ArgumentNullException.ThrowIfNull(units);
        return id.Key == BrainTopologyNode.UnitStateKey && units.Contains(id.Type) ? Unit
            : id.Type.StartsWith(BrainTopologyNode.ControlTypePrefix, StringComparison.Ordinal) ? Control
            : HostAppRef.TryParse(id.Brain, id.ToString(), out _) || id.Type == AppGrainType.Name || id.Type.StartsWith(HostAppRef.ScreenTypePrefix, StringComparison.Ordinal) ? App
            : id.Type == IScriptCursor.SubscriberType ? Script
            : Kernel;
    }

    // RoleOf a node id that is a neuron id; anything else is a kernel node.
    public static string RoleOf(string id, IReadOnlySet<string> units)
        => DigitalBrain.NeuronId.TryParse(id, out var neuron) ? RoleOf(neuron, units) : Kernel;

    // The installed unit aliases a topology carries: its unit nodes' aliases.
    public static IReadOnlySet<string> UnitsOf(BrainTopology topology)
    {
        ArgumentNullException.ThrowIfNull(topology);
        return topology.Nodes.Where(node => node.Role == Unit).Select(node => AliasOf(node.Id)).OfType<string>().ToHashSet(StringComparer.Ordinal);
    }

    // A hosted script that holds no follow yet has no topology node; Creator selects it by its acting-app key.
    public static string HostedScriptKey(string script) => $"script.{script}";

    // Whether a node or selection id is the named script: its topology node ({brain}/script/{name}) or its hosted key.
    public static bool IsScript(string id, string script)
        => id == HostedScriptKey(script)
            || DigitalBrain.NeuronId.TryParse(id, out var neuron) && RoleOf(neuron, NoUnits) == Script && IScriptCursor.ScriptOf(neuron) == script;

    private static readonly HashSet<string> NoUnits = [];

    // An edge key back into its parts: split on the arrow first (ids hold ':'), then on the last ':' (an alias holds none).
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

    // A gate's label carries `#gate` after the alias, so a reaction and a gate on one alias stay two edges (and two keys); the
    // renderer matches pulses on the part before `#`.
    public const string GateSuffix = "#gate";

    public static string EdgeLabel(string alias, string kind) => kind == "gate" ? alias + GateSuffix : alias;

    // An installed unit's state neuron is `{brain}/{alias}/default`; its alias is the middle segment.
    public static string? AliasOf(string id)
    {
        var parts = id.Split('/');
        return parts.Length == 3 && parts[2] == BrainTopologyNode.UnitStateKey ? parts[1] : null;
    }

    public static string PulseKey(string traceId) => $"pulse:{traceId}";

    public static string DraftId(string alias) => $"draft:{alias}";

    // select(key) is the command that selects the node of that key; select(null) the scene's, which carries the picked edge or pulse key as its value.
    public static BrainSceneNode Build(BrainTopology topology, string? selection, Func<string?, Command> select)
    {
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(select);
        List<(string Id, string Label, string Kind, string? Subtitle, string? Status)> members = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        HashSet<string> units = new(StringComparer.Ordinal);
        foreach (var node in topology.Nodes)
        {
            if (!seen.Add(node.Id)) { continue; }
            var kind = Communities.Contains(node.Role) ? node.Role : Kernel;
            if (kind == Unit && AliasOf(node.Id) is { } installed) { units.Add(installed); }
            members.Add((node.Id, node.Label, kind, node.Subtitle, node.Status));
        }
        foreach (var flow in topology.Flows)
        {
            if (flow.Type != BuildInner.Flow || flow.Subject is not { Length: > 0 } alias || !flow.Done.Contains("author")) { continue; }
            if (flow.Status is FlowStatus.Failed or FlowStatus.Cancelled || units.Contains(alias)) { continue; }
            var id = DraftId(alias);
            if (seen.Add(id)) { members.Add((id, alias, Draft, flow.Current, "building")); }
        }
        // Communities, in Communities order, sit in neighbouring latitude bands of one Fibonacci sphere.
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

    // n points on a Fibonacci sphere whose radius grows with sqrt(n), so neighbours keep ~Spacing apart at any size.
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

    // The one role -> community table: a node's kind is its role when listed here (any other role draws as a kernel neuron),
    // and its community is its place in this order.
    private static readonly string[] Communities = [Kernel, Relate, App, Control, Script, Unit, Draft];
}
