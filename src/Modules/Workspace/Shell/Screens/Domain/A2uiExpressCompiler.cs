namespace IntoChat.OS.Modules.Flutter.Screens;

public static partial class A2uiExpressCompiler
{
    public static bool IsExpressDsl(string? input)
        => !string.IsNullOrWhiteSpace(input) && input.TrimStart().StartsWith("<a2ui", StringComparison.OrdinalIgnoreCase);

    public static bool TryCompile(string input, string screenId, out ComposedViewSpec? spec, out string? error)
    {
        spec = null;
        if (!TryExtractEnvelope(input, out var header, out var body, out error)) { return false; }

        var headerAttrs = ParseHeaderAttributes(header);
        var title = headerAttrs.GetValueOrDefault("title") ?? FormatTitle(screenId);
        var surface = headerAttrs.GetValueOrDefault("surface") ?? headerAttrs.GetValueOrDefault("surfaceToken");

        var parser = new Parser(body);
        var nodes = new List<ComposedNodeSpec>();
        var actions = new Dictionary<string, ActionBinding>(StringComparer.Ordinal);
        var state = new CompileState();

        while (parser.SkipWhitespaceAndSeparators())
        {
            parser.SkipOptionalAssignmentPrefix();
            if (!parser.TryParseExpr(out var expr, out error)) { return false; }
            EmitExpr(expr!, nodes, actions, state, rowGroup: null);
        }

        if (nodes.Count == 0) { error = "A2UI Express DSL produced zero UI nodes."; return false; }
        spec = new ComposedViewSpec(string.IsNullOrWhiteSpace(screenId) ? IDynamicScreen.DefaultKey : screenId.Trim(), title, [.. nodes], [.. actions.Values], surface);
        return true;
    }

    private static bool TryExtractEnvelope(string input, out string header, out string body, out string? error)
    {
        header = string.Empty;
        body = string.Empty;
        error = null;
        if (string.IsNullOrWhiteSpace(input)) { error = "A2UI Express DSL input must not be empty."; return false; }

        var trimmed = input.Trim();
        var openEnd = trimmed.IndexOf('>');
        var closeStart = trimmed.LastIndexOf("</a2ui>", StringComparison.OrdinalIgnoreCase);
        if (!trimmed.StartsWith("<a2ui", StringComparison.OrdinalIgnoreCase) || openEnd < 0 || closeStart < openEnd)
        {
            error = "A2UI Express DSL must be wrapped in <a2ui>...</a2ui> tags.";
            return false;
        }

        header = trimmed[5..openEnd];
        body = trimmed[(openEnd + 1)..closeStart].Trim();
        if (body.Length == 0) { error = "A2UI Express DSL body must not be empty."; return false; }
        return true;
    }

    private static void EmitExpr(ExprNode expr, List<ComposedNodeSpec> target, Dictionary<string, ActionBinding> actions, CompileState state, string? rowGroup)
    {
        if (expr.Name.Equals("Column", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var child in expr.Children) { EmitExpr(child, target, actions, state, null); }
            return;
        }
        if (expr.Name.Equals("Row", StringComparison.OrdinalIgnoreCase))
        {
            var group = expr.Named.GetValueOrDefault("group") ?? $"row{++state.RowCounter}";
            foreach (var child in expr.Children) { EmitExpr(child, target, actions, state, group); }
            return;
        }
        if (expr.Name.Equals("Card", StringComparison.OrdinalIgnoreCase))
        {
            EmitCardExpr(expr, target, actions, state, rowGroup);
            return;
        }
        EmitLeafExpr(expr, target, actions, state, rowGroup);
    }

    private static void EmitCardExpr(ExprNode expr, List<ComposedNodeSpec> target, Dictionary<string, ActionBinding> actions, CompileState state, string? rowGroup)
    {
        var cardTitle = expr.Named.GetValueOrDefault("title") ?? expr.Named.GetValueOrDefault("label") ?? expr.Positionals.FirstOrDefault();
        var cardChildren = new List<ComposedNodeSpec>();
        foreach (var child in expr.Children) { EmitExpr(child, cardChildren, actions, state, null); }
        if (string.IsNullOrWhiteSpace(cardTitle)) { target.AddRange(cardChildren); return; }

        var cardKey = expr.Named.GetValueOrDefault("key") ?? $"card_{++state.NodeCounter}";
        var cardToken = expr.Named.GetValueOrDefault("token") ?? expr.Named.GetValueOrDefault("semanticToken") ?? "surfaceCard";
        target.Add(new ComposedNodeSpec(cardKey, "Display/StatusChip", cardTitle, SemanticToken: cardToken, RowGroup: rowGroup, Children: cardChildren.Count > 0 ? [.. cardChildren] : null));
    }

    private static void EmitLeafExpr(ExprNode expr, List<ComposedNodeSpec> target, Dictionary<string, ActionBinding> actions, CompileState state, string? rowGroup)
    {
        var key = expr.Named.GetValueOrDefault("key") ?? $"n{++state.NodeCounter}";
        var label = expr.Named.GetValueOrDefault("label") ?? (expr.Positionals.Count > 0 ? expr.Positionals[0] : string.Empty);
        var value = expr.Named.GetValueOrDefault("value") ?? (expr.Positionals.Count > 1 ? expr.Positionals[1] : null);
        var actionKey = expr.Named.GetValueOrDefault("action") ?? expr.Named.GetValueOrDefault("actionKey");
        if (!string.IsNullOrWhiteSpace(actionKey) && !actions.ContainsKey(actionKey))
        {
            var (contract, op) = ParseTarget(expr.Named.GetValueOrDefault("target"), expr.Named.GetValueOrDefault("contract"), expr.Named.GetValueOrDefault("op"), actionKey);
            var consented = !string.Equals(expr.Named.GetValueOrDefault("consented"), "false", StringComparison.OrdinalIgnoreCase);
            actions[actionKey] = new ActionBinding(actionKey, contract, op, consented, value);
        }

        ComposedNodeSpec[]? nestedChildren = null;
        if (expr.Children.Count > 0)
        {
            var childList = new List<ComposedNodeSpec>();
            foreach (var child in expr.Children) { EmitExpr(child, childList, actions, state, null); }
            if (childList.Count > 0) { nestedChildren = [.. childList]; }
        }

        target.Add(new ComposedNodeSpec(
            key, ResolveComponent(expr.Name), label, value,
            expr.Named.GetValueOrDefault("token") ?? expr.Named.GetValueOrDefault("semanticToken"),
            actionKey, !string.Equals(expr.Named.GetValueOrDefault("enabled"), "false", StringComparison.OrdinalIgnoreCase),
            expr.Named.GetValueOrDefault("rowGroup") ?? rowGroup, nestedChildren,
            expr.Named.GetValueOrDefault("bind") ?? expr.BindPath));
    }

    private static (string Contract, string Operation) ParseTarget(string? target, string? contract, string? op, string actionKey)
    {
        if (!string.IsNullOrWhiteSpace(target))
        {
            var dot = target.IndexOf('.');
            return dot > 0 && dot < target.Length - 1
                ? (target[..dot].Trim(), target[(dot + 1)..].Trim())
                : (target.Trim(), actionKey);
        }
        return (string.IsNullOrWhiteSpace(contract) ? IDynamicScreen.TypeName : contract.Trim(), string.IsNullOrWhiteSpace(op) ? actionKey : op.Trim());
    }

    private static string ResolveComponent(string name) => name switch
    {
        "Text" or "text" or "Status" or "Chip" => "Display/StatusChip",
        "Badge" or "badge" => "Display/MasteryBadge",
        "Button" or "button" => "Control/Button",
        "IconButton" or "iconbutton" => "Control/IconButton",
        "Input" or "Field" or "TextField" or "textfield" => "Control/Field",
        "Metric" or "metric" => "Data/MetricTile",
        _ => name,
    };

    private static string FormatTitle(string screenId)
        => string.IsNullOrWhiteSpace(screenId)
            ? "Dynamic Screen"
            : string.Join(' ', screenId.Split(['-', '_'], StringSplitOptions.RemoveEmptyEntries).Select(static part => char.ToUpperInvariant(part[0]) + part[1..]));
}
