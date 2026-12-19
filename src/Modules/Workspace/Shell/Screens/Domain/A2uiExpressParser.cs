using System.Text;

namespace IntoChat.OS.Modules.Flutter.Screens;

public static partial class A2uiExpressCompiler
{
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
            SkipWs();
            if (_pos < _src.Length && _src[_pos] == '=') { _pos++; SkipWs(); return; }
            _pos = save;
        }

        public bool TryParseExpr(out ExprNode? node, out string? error)
        {
            node = null;
            error = null;
            SkipWs();
            var nameStart = _pos;
            while (_pos < _src.Length && (char.IsLetterOrDigit(_src[_pos]) || _src[_pos] is '/' or '_' or '-')) { _pos++; }
            if (_pos == nameStart) { error = $"Expected component name at position {_pos}."; return false; }

            var name = _src[nameStart.._pos];
            SkipWs();
            if (_pos >= _src.Length || _src[_pos] != '(') { error = $"Expected '(' after '{name}' at position {_pos}."; return false; }
            _pos++;

            return TryParseExprBody(name, out node, out error);
        }

        private bool TryParseExprBody(string name, out ExprNode? node, out string? error)
        {
            node = null;
            error = null;
            var positionals = new List<string>();
            var named = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var children = new List<ExprNode>();
            string? bindPath = null;

            while (true)
            {
                SkipWs();
                if (_pos >= _src.Length) { error = $"Unterminated '(' for '{name}'."; return false; }
                if (_src[_pos] == ')') { _pos++; break; }
                if (!TryParseArgument(positionals, named, children, ref bindPath, out error)) { return false; }
                SkipWs();
                if (_pos < _src.Length && _src[_pos] == ',') { _pos++; }
            }

            node = new ExprNode(name, positionals, named, children, bindPath);
            return true;
        }

        private bool TryParseArgument(
            List<string> positionals, Dictionary<string, string> named, List<ExprNode> children, ref string? bindPath, out string? error)
        {
            error = null;
            if (_src[_pos] is '"' or '\'')
            {
                if (!TryParseString(out var str, out error)) { return false; }
                positionals.Add(str!);
                return true;
            }
            if (_src[_pos] == '$')
            {
                var bStart = _pos;
                while (_pos < _src.Length && !char.IsWhiteSpace(_src[_pos]) && _src[_pos] is not ',' and not ')') { _pos++; }
                bindPath = _src[bStart.._pos];
                return true;
            }
            return TryParseNamedOrChild(named, children, out error);
        }

        private bool TryParseNamedOrChild(Dictionary<string, string> named, List<ExprNode> children, out string? error)
        {
            error = null;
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
                    return true;
                }
                var vStart = _pos;
                while (_pos < _src.Length && !char.IsWhiteSpace(_src[_pos]) && _src[_pos] is not ',' and not ')') { _pos++; }
                named[token] = _src[vStart.._pos];
                return true;
            }
            if (_pos < _src.Length && _src[_pos] == '(')
            {
                _pos = save;
                if (!TryParseExpr(out var child, out error)) { return false; }
                children.Add(child!);
                return true;
            }
            error = $"Unexpected token '{token}' at position {save}.";
            return false;
        }

        private bool TryParseString(out string? value, out string? error)
        {
            value = null;
            error = null;
            var quote = _src[_pos++];
            var sb = new StringBuilder();
            while (_pos < _src.Length)
            {
                var c = _src[_pos++];
                if (c == '\\' && _pos < _src.Length) { sb.Append(_src[_pos++]); continue; }
                if (c == quote) { value = sb.ToString(); return true; }
                sb.Append(c);
            }
            error = "Unterminated string literal in A2UI Express DSL.";
            return false;
        }

        private void SkipWs() { while (_pos < _src.Length && char.IsWhiteSpace(_src[_pos])) { _pos++; } }
    }
}
