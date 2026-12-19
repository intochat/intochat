using DigitalBrain.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Modules.Flutter.Screens;

internal static class DynamicScreenRenderer
{
    public static View Render(DynamicScreenState state, Func<DynamicScreenAct, Command>? commandFactory = null)
    {
        var spec = state.Spec;
        if (spec is null) { return new View(IDynamicScreen.TypeName, new Column([new Text("Dynamic screen is empty.")])); }

        var children = new List<Node>(spec.Nodes.Length + 1) { new Text(spec.Title) };
        var values = state.Values;
        var hasDisplayValue = values is not null && values.TryGetValue("display", out _);
        var usedDisplayFallback = false;
        RenderNodeList(spec.Nodes, values, hasDisplayValue, ref usedDisplayFallback, commandFactory, children);
        return new View(spec.ScreenId, new Column([.. children]));
    }

    private static void RenderNodeList(
        ComposedNodeSpec[] nodes, Dictionary<string, string>? values, bool hasDisplayValue,
        ref bool usedDisplayFallback, Func<DynamicScreenAct, Command>? commandFactory, List<Node> output)
    {
        string? activeRowGroup = null;
        var rowBuffer = new List<Node>();
        foreach (var node in nodes)
        {
            var rendered = RenderNode(node, values, hasDisplayValue, ref usedDisplayFallback, commandFactory);
            var group = ResolveRowGroup(node);
            if (group is not null)
            {
                if (activeRowGroup is not null && !string.Equals(activeRowGroup, group, StringComparison.Ordinal)) { FlushRow(output, rowBuffer); }
                activeRowGroup = group;
                rowBuffer.Add(rendered);
            }
            else { FlushRow(output, rowBuffer); activeRowGroup = null; output.Add(rendered); }
        }
        FlushRow(output, rowBuffer);
    }

    private static void FlushRow(List<Node> output, List<Node> rowBuffer)
    {
        if (rowBuffer.Count == 0) { return; }
        output.Add(new Row([.. rowBuffer]));
        rowBuffer.Clear();
    }

    private static Node RenderNode(
        ComposedNodeSpec node, Dictionary<string, string>? values, bool hasDisplayValue,
        ref bool usedDisplayFallback, Func<DynamicScreenAct, Command>? commandFactory)
    {
        Node self;
        if (node.Component.StartsWith("Control/", StringComparison.Ordinal))
        {
            var btn = Button(node.Label).Key(node.Key).Disabled(!node.Enabled);
            self = commandFactory is not null ? btn.Sends(commandFactory(new DynamicScreenAct(node.ActionKey!, node.Value))) : btn;
        }
        else
        {
            var liveValue = ResolveDisplayValue(node, values, hasDisplayValue, ref usedDisplayFallback);
            var content = string.IsNullOrWhiteSpace(liveValue)
                ? node.Label
                : (string.Equals(node.Label, liveValue, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(node.Label)
                    ? liveValue
                    : $"{node.Label}: {liveValue}");
            self = new Text(content);
        }

        if (node.Children is not { Length: > 0 }) { return self; }
        var nested = new List<Node>(node.Children.Length + 1) { self };
        RenderNodeList(node.Children, values, hasDisplayValue, ref usedDisplayFallback, commandFactory, nested);
        return new Column([.. nested]);
    }

    private static string? ResolveDisplayValue(
        ComposedNodeSpec node, Dictionary<string, string>? values, bool hasDisplayValue, ref bool usedDisplayFallback)
    {
        var bindKey = DynamicScreenReducer.NormalizeBindKey(node.BindPath);
        if (values is not null && bindKey is not null && values.TryGetValue(bindKey, out var byBind)) { return byBind; }
        if (values is not null && values.TryGetValue(node.Key, out var byKey)) { return byKey; }
        if (hasDisplayValue && !usedDisplayFallback && node.Component.StartsWith("Display/", StringComparison.Ordinal))
        {
            usedDisplayFallback = true;
            return values!["display"];
        }
        return node.Value;
    }

    private static string? ResolveRowGroup(ComposedNodeSpec node)
    {
        if (!string.IsNullOrWhiteSpace(node.RowGroup)) { return node.RowGroup.Trim(); }
        var underscore = node.Key.IndexOf('_', StringComparison.Ordinal);
        if (underscore <= 1) { return null; }
        var prefix = node.Key[..underscore];
        return (prefix.StartsWith("row", StringComparison.OrdinalIgnoreCase) && prefix.Length > 3 && char.IsDigit(prefix[3]))
            || (prefix.StartsWith("r", StringComparison.OrdinalIgnoreCase) && prefix.Length > 1 && char.IsDigit(prefix[1]))
            ? prefix
            : null;
    }
}
