namespace IntoChat.OS.Modules.Flutter.Screens;

/// <summary>
/// 100% Native AOT deterministic compiler for compact A2UI Express DSL (<c>&lt;a2ui&gt;...&lt;/a2ui&gt;</c>)
/// into a <see cref="ComposedViewSpec"/> validated fail-closed by <see cref="DynamicScreenGate"/>.
/// </summary>
public static class A2uiExpressCompiler
{
    public static bool IsExpressDsl(string? input)
        => !string.IsNullOrWhiteSpace(input)
            && input.TrimStart().StartsWith("<a2ui", StringComparison.OrdinalIgnoreCase);

    public static bool TryCompile(
        string input,
        string screenId,
        out ComposedViewSpec? spec,
        out string? error)
    {
        spec = null;
        error = null;

        if (string.IsNullOrWhiteSpace(input))
        {
            error = "A2UI Express DSL input must not be empty.";
            return false;
        }

        var trimmed = input.Trim();
        var openEnd = trimmed.IndexOf('>');
        var closeStart = trimmed.LastIndexOf("</a2ui>", StringComparison.OrdinalIgnoreCase);
        if (!trimmed.StartsWith("<a2ui", StringComparison.OrdinalIgnoreCase) || openEnd < 0 || closeStart < openEnd)
        {
            error = "A2UI Express DSL must be wrapped in <a2ui>...</a2ui> tags.";
            return false;
        }

        var header = trimmed[5..openEnd];
        var body = trimmed[(openEnd + 1)..closeStart].Trim();
        if (body.Length == 0)
        {
            error = "A2UI Express DSL body must not be empty.";
            return false;
        }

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
            if (!parser.TryParseExpr(out var expr, out error))
            {
                return false;
            }

            EmitExpr(expr!, nodes, actions, state, rowGroup: null);
        }

        if (nodes.Count == 0)
        {
            error = "A2UI Express DSL produced zero UI nodes.";
            return false;
        }

        spec = new ComposedViewSpec(
            ScreenId: string.IsNullOrWhiteSpace(screenId) ? IDynamicScreen.DefaultKey : screenId.Trim(),
            Title: title,
            Nodes: [.. nodes],
            Actions: [.. actions.Values],
            SurfaceToken: surface);
        return true;
    }

    private static void EmitExpr(
        ExprNode expr,
        List<ComposedNodeSpec> target,
        Dictionary<string, ActionBinding> actions,
        CompileState state,
        string? rowGroup)
    {
        var name = expr.Name;
        if (name.Equals("Column", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var child in expr.Children)
            {
                EmitExpr(child, target, actions, state, rowGroup: null);
            }
            return;
        }

        if (name.Equals("Row", StringComparison.OrdinalIgnoreCase))
        {
            var group = expr.Named.GetValueOrDefault("group") ?? $"row{++state.RowCounter}";
            foreach (var child in expr.Children)
            {
                EmitExpr(child, target, actions, state, rowGroup: group);
            }
            return;
        }

        if (name.Equals("Card", StringComparison.OrdinalIgnoreCase))
        {
            var cardTitle = expr.Named.GetValueOrDefault("title")
                ?? expr.Named.GetValueOrDefault("label")
                ?? expr.Positionals.FirstOrDefault();
            var cardChildren = new List<ComposedNodeSpec>();
            foreach (var child in expr.Children)
            {
                EmitExpr(child, cardChildren, actions, state, rowGroup: null);
            }

            if (string.IsNullOrWhiteSpace(cardTitle))
            {
                target.AddRange(cardChildren);
                return;
            }

            var cardKey = expr.Named.GetValueOrDefault("key") ?? $"card_{++state.NodeCounter}";
            var cardToken = expr.Named.GetValueOrDefault("token")
                ?? expr.Named.GetValueOrDefault("semanticToken")
                ?? "surfaceCard";
            target.Add(new ComposedNodeSpec(
                Key: cardKey,
                Component: "Display/StatusChip",
                Label: cardTitle,
                SemanticToken: cardToken,
                RowGroup: rowGroup,
                Children: cardChildren.Count > 0 ? [.. cardChildren] : null));
            return;
        }

        var component = ResolveComponent(name);
        var key = expr.Named.GetValueOrDefault("key") ?? $"n{++state.NodeCounter}";
        var label = expr.Named.GetValueOrDefault("label") ?? (expr.Positionals.Count > 0 ? expr.Positionals[0] : string.Empty);
        var value = expr.Named.GetValueOrDefault("value") ?? (expr.Positionals.Count > 1 ? expr.Positionals[1] : null);
        var bindPath = expr.Named.GetValueOrDefault("bind") ?? expr.BindPath;
        var token = expr.Named.GetValueOrDefault("token") ?? expr.Named.GetValueOrDefault("semanticToken");
        var enabled = !string.Equals(expr.Named.GetValueOrDefault("enabled"), "false", StringComparison.OrdinalIgnoreCase);
        var effectiveRowGroup = expr.Named.GetValueOrDefault("rowGroup") ?? rowGroup;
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
            foreach (var child in expr.Children)
            {
                EmitExpr(child, childList, actions, state, rowGroup: null);
            }
            if (childList.Count > 0)
            {
                nestedChildren = [.. childList];
            }
        }

        target.Add(new ComposedNodeSpec(
            Key: key,
            Component: component,
            Label: label,
            Value: value,
            SemanticToken: token,
            ActionKey: actionKey,
            Enabled: enabled,
            RowGroup: effectiveRowGroup,
            Children: nestedChildren,
            BindPath: bindPath));
    }

    private static (string Contract, string Operation) ParseTarget(string? target, string? contract, string? op, string actionKey)
    {
        if (!string.IsNullOrWhiteSpace(target))
        {
            var dot = target.IndexOf('.');
            if (dot > 0 && dot < target.Length - 1)
            {
                return (target[..dot].Trim(), target[(dot + 1)..].Trim());
            }
            return (target.Trim(), actionKey);
        }

        return (
            string.IsNullOrWhiteSpace(contract) ? IDynamicScreen.TypeName : contract.Trim(),
            string.IsNullOrWhiteSpace(op) ? actionKey : op.Trim());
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
            : string.Join(' ', screenId.Split(['-', '_'], StringSplitOptions.RemoveEmptyEntries)
                .Select(static part => char.ToUpperInvariant(part[0]) + part[1..]));

    private static Dictionary<string, string> ParseHeaderAttributes(string header)
    {
        var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var i = 0;
        while (i < header.Length)
        {
            while (i < header.Length && char.IsWhiteSpace(header[i])) { i++; }
            var nameStart = i;
            while (i < header.Length && (char.IsLetterOrDigit(header[i]) || header[i] is '_' or '-')) { i++; }
            if (i == nameStart) { i++; continue; }
            var attrName = header[nameStart..i];
            while (i < header.Length && char.IsWhiteSpace(header[i])) { i++; }
            if (i >= header.Length || header[i] != '=') { continue; }
            i++;
            while (i < header.Length && char.IsWhiteSpace(header[i])) { i++; }
            if (i < header.Length && header[i] is '"' or '\'')
            {
                var quote = header[i++];
                var valStart = i;
                while (i < header.Length && header[i] != quote) { i++; }
                attrs[attrName] = header[valStart..i];
                if (i < header.Length) { i++; }
            }
        }
        return attrs;
    }

    private sealed class CompileState
    {
        public int NodeCounter;
        public int RowCounter;
    }

    private sealed record ExprNode(
        string Name,
        List<string> Positionals,
        Dictionary<string, string> Named,
        List<ExprNode> Children,
        string? BindPath);

    private ref struct Parser(string source)
    {
        private readonly string _src = source;
        private int _pos = 0;

        public bool SkipWhitespaceAndSeparators()
        {
            while (_pos < _src.Length && (char.IsWhiteSpace(_src[_pos]) || _src[_pos] == ';')) { _pos++; }
            return _pos < _src.Length;
        }

        public void SkipOptionalAssignmentPrefix()
        {
            var save = _pos;
            while (_pos < _src.Length && (char.IsLetterOrDigit(_src[_pos]) || _src[_pos] is '_' or '-')) { _pos++; }
            while (_pos < _src.Length && char.IsWhiteSpace(_src[_pos])) { _pos++; }
            if (_pos < _src.Length && _src[_pos] == '=')
            {
                _pos++;
                while (_pos < _src.Length && char.IsWhiteSpace(_src[_pos])) { _pos++; }
                return;
            }
            _pos = save;
        }

        public bool TryParseExpr(out ExprNode? node, out string? error)
        {
            node = null;
            error = null;
            SkipWs();

            var nameStart = _pos;
            while (_pos < _src.Length && (char.IsLetterOrDigit(_src[_pos]) || _src[_pos] is '/' or '_' or '-')) { _pos++; }
            if (_pos == nameStart)
            {
                error = $"Expected component name at position {_pos}.";
                return false;
            }

            var name = _src[nameStart.._pos];
            SkipWs();
            if (_pos >= _src.Length || _src[_pos] != '(')
            {
                error = $"Expected '(' after '{name}' at position {_pos}.";
                return false;
            }
            _pos++; // consume '('

            var positionals = new List<string>();
            var named = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var children = new List<ExprNode>();
            string? bindPath = null;

            while (true)
            {
                SkipWs();
                if (_pos >= _src.Length)
                {
                    error = $"Unterminated '(' for '{name}'.";
                    return false;
                }
                if (_src[_pos] == ')')
                {
                    _pos++;
                    break;
                }

                if (_src[_pos] is '"' or '\'')
                {
                    if (!TryParseString(out var str, out error)) { return false; }
                    positionals.Add(str!);
                }
                else if (_src[_pos] == '$')
                {
                    var bStart = _pos;
                    while (_pos < _src.Length && !char.IsWhiteSpace(_src[_pos]) && _src[_pos] is not ',' and not ')') { _pos++; }
                    bindPath = _src[bStart.._pos];
                }
                else
                {
                    var save = _pos;
                    var tokStart = _pos;
                    while (_pos < _src.Length && (char.IsLetterOrDigit(_src[_pos]) || _src[_pos] is '/' or '_' or '-')) { _pos++; }
                    var token = _src[tokStart.._pos];
                    SkipWs();

                    if (_pos < _src.Length && _src[_pos] == '=')
                    {
                        _pos++;
                        SkipWs();
                        if (_pos < _src.Length && _src[_pos] is '"' or '\'')
                        {
                            if (!TryParseString(out var val, out error)) { return false; }
                            named[token] = val!;
                        }
                        else
                        {
                            var vStart = _pos;
                            while (_pos < _src.Length && !char.IsWhiteSpace(_src[_pos]) && _src[_pos] is not ',' and not ')') { _pos++; }
                            named[token] = _src[vStart.._pos];
                        }
                    }
                    else if (_pos < _src.Length && _src[_pos] == '(')
                    {
                        _pos = save;
                        if (!TryParseExpr(out var child, out error)) { return false; }
                        children.Add(child!);
                    }
                    else
                    {
                        error = $"Unexpected token '{token}' at position {save}.";
                        return false;
                    }
                }

                SkipWs();
                if (_pos < _src.Length && _src[_pos] == ',') { _pos++; }
            }

            node = new ExprNode(name, positionals, named, children, bindPath);
            return true;
        }

        private bool TryParseString(out string? value, out string? error)
        {
            value = null;
            error = null;
            var quote = _src[_pos++];
            var sb = new System.Text.StringBuilder();
            while (_pos < _src.Length)
            {
                var c = _src[_pos++];
                if (c == '\\' && _pos < _src.Length)
                {
                    sb.Append(_src[_pos++]);
                    continue;
                }
                if (c == quote)
                {
                    value = sb.ToString();
                    return true;
                }
                sb.Append(c);
            }
            error = "Unterminated string literal in A2UI Express DSL.";
            return false;
        }

        private void SkipWs()
        {
            while (_pos < _src.Length && char.IsWhiteSpace(_src[_pos])) { _pos++; }
        }
    }
}
