using DigitalBrain.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Modules.Flutter.Screens;

/// <summary>
/// Stateless renderer projecting a <see cref="DynamicScreenState"/> (including hierarchical
/// <see cref="ComposedNodeSpec.Children"/> and <see cref="ComposedNodeSpec.BindPath"/>) into a <see cref="View"/>.
/// </summary>
internal static class DynamicScreenRenderer
{
    public static View Render(DynamicScreenState state, Func<DynamicScreenAct, Command>? commandFactory = null)
    {
        var spec = state.Spec;
        if (spec is null)
        {
            return new View(
                IDynamicScreen.TypeName,
                new Column([new Text("Dynamic screen is empty.")]));
        }

        var children = new List<Node>(spec.Nodes.Length + 1)
        {
            new Text(spec.Title),
        };

        var values = state.Values;
        var hasDisplayValue = values is not null && values.TryGetValue("display", out _);
        var usedDisplayFallback = false;

        RenderNodeList(spec.Nodes, values, hasDisplayValue, ref usedDisplayFallback, commandFactory, children);
        return new View(spec.ScreenId, new Column([.. children]));
    }

    private static void RenderNodeList(
        ComposedNodeSpec[] nodes,
        Dictionary<string, string>? values,
        bool hasDisplayValue,
        ref bool usedDisplayFallback,
        Func<DynamicScreenAct, Command>? commandFactory,
        List<Node> output)
    {
        string? activeRowGroup = null;
        var rowBuffer = new List<Node>();

        void FlushRow()
        {
            if (rowBuffer.Count > 0)
            {
                output.Add(new Row([.. rowBuffer]));
                rowBuffer.Clear();
            }
            activeRowGroup = null;
        }

        foreach (var node in nodes)
        {
            var rendered = RenderNode(node, values, hasDisplayValue, ref usedDisplayFallback, commandFactory);
            var group = ResolveRowGroup(node);
            if (group is not null)
            {
                if (activeRowGroup is not null && !string.Equals(activeRowGroup, group, StringComparison.Ordinal))
                {
                    FlushRow();
                }
                activeRowGroup = group;
                rowBuffer.Add(rendered);
            }
            else
            {
                FlushRow();
                output.Add(rendered);
            }
        }

        FlushRow();
    }

    private static Node RenderNode(
        ComposedNodeSpec node,
        Dictionary<string, string>? values,
        bool hasDisplayValue,
        ref bool usedDisplayFallback,
        Func<DynamicScreenAct, Command>? commandFactory)
    {
        Node self;
        if (node.Component.StartsWith("Control/", StringComparison.Ordinal))
        {
            var btn = Button(node.Label).Key(node.Key).Disabled(!node.Enabled);
            if (commandFactory is not null)
            {
                btn = btn.Sends(commandFactory(new DynamicScreenAct(node.ActionKey!, node.Value)));
            }
            self = btn;
        }
        else
        {
            string? liveValue = null;
            var bindKey = DynamicScreenReducer.NormalizeBindKey(node.BindPath);
            if (values is not null && bindKey is not null && values.TryGetValue(bindKey, out var byBind))
            {
                liveValue = byBind;
            }
            else if (values is not null && values.TryGetValue(node.Key, out var byKey))
            {
                liveValue = byKey;
            }
            else if (hasDisplayValue && !usedDisplayFallback && node.Component.StartsWith("Display/", StringComparison.Ordinal))
            {
                liveValue = values!["display"];
                usedDisplayFallback = true;
            }
            else
            {
                liveValue = node.Value;
            }

            var content = string.IsNullOrWhiteSpace(liveValue)
                ? node.Label
                : string.Equals(node.Label, liveValue, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(node.Label)
                    ? liveValue
                    : $"{node.Label}: {liveValue}";
            self = new Text(content);
        }

        if (node.Children is not { Length: > 0 })
        {
            return self;
        }

        var nested = new List<Node>(node.Children.Length + 1) { self };
        RenderNodeList(node.Children, values, hasDisplayValue, ref usedDisplayFallback, commandFactory, nested);
        return new Column([.. nested]);
    }

    private static string? ResolveRowGroup(ComposedNodeSpec node)
    {
        if (!string.IsNullOrWhiteSpace(node.RowGroup))
        {
            return node.RowGroup.Trim();
        }

        var underscore = node.Key.IndexOf('_', StringComparison.Ordinal);
        if (underscore > 1)
        {
            var prefix = node.Key[..underscore];
            if ((prefix.StartsWith("row", StringComparison.OrdinalIgnoreCase) && prefix.Length > 3 && char.IsDigit(prefix[3]))
                || (prefix.StartsWith("r", StringComparison.OrdinalIgnoreCase) && prefix.Length > 1 && char.IsDigit(prefix[1])))
            {
                return prefix;
            }
        }

        return null;
    }
}
