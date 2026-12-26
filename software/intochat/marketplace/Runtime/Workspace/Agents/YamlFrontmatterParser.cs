using System.Text;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Agents;

internal static class YamlFrontmatterParser
{
    public static Dictionary<string, string> ParseFrontmatter(string normalized, out string body)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!normalized.StartsWith("---\n", StringComparison.Ordinal)) { body = normalized; return values; }
        if (!TrySplitFence(normalized.AsSpan(), out var fmSpan, out var bodySpan))
        {
            throw new InvalidDataException("Skill file frontmatter is missing a closing '---' fence.");
        }
        body = bodySpan.ToString();
        ParseLines(fmSpan, values);
        return values;
    }

    private static bool TrySplitFence(ReadOnlySpan<char> text, out ReadOnlySpan<char> fm, out ReadOnlySpan<char> body)
    {
        var rest = text[4..];
        var endFence = rest.IndexOf("\n---\n", StringComparison.Ordinal);
        if (endFence >= 0) { fm = rest[..endFence]; body = rest[(endFence + 5)..]; return true; }
        if (rest.EndsWith("\n---", StringComparison.Ordinal))
        { fm = rest[..^4]; body = ReadOnlySpan<char>.Empty; return true; }
        fm = ReadOnlySpan<char>.Empty;
        body = text;
        return false;
    }

    private static void ParseLines(ReadOnlySpan<char> fm, Dictionary<string, string> values)
    {
        var pos = 0;
        while (pos < fm.Length)
        {
            var line = NextLine(fm, ref pos);
            var trimmed = line.Trim();
            if (trimmed.IsEmpty || trimmed[0] == '#') { continue; }
            var colon = trimmed.IndexOf(':');
            if (colon <= 0) { continue; }
            var key = trimmed[..colon].Trim().ToString();
            var rawVal = trimmed[(colon + 1)..].Trim();
            if (IsIgnoredListKey(key)) { SkipYamlList(fm, ref pos, rawVal); continue; }
            var val = rawVal is "|" or ">" or "|-" or ">-"
                ? ReadBlockScalar(fm, ref pos, rawVal[0] == '>')
                : Unquote(rawVal);
            if (val.Length > 0) { values[key] = val; }
        }
    }

    private static bool IsIgnoredListKey(string key)
        => key.ToLowerInvariant() is "starters" or "allowed_contracts" or "allowedcontracts" or "contracts" or "tool_sources" or "toolsources";

    private static ReadOnlySpan<char> NextLine(ReadOnlySpan<char> span, ref int pos)
    {
        var rem = span[pos..];
        var nl = rem.IndexOf('\n');
        if (nl < 0) { pos = span.Length; return rem; }
        pos += nl + 1;
        return rem[..nl];
    }

    private static void SkipYamlList(ReadOnlySpan<char> fm, ref int pos, ReadOnlySpan<char> rawVal)
    {
        if (!rawVal.IsEmpty) { return; }
        while (pos < fm.Length)
        {
            var saved = pos;
            var trimmed = NextLine(fm, ref pos).Trim();
            if (trimmed.IsEmpty || trimmed[0] == '#') { continue; }
            if (!trimmed.StartsWith("- ", StringComparison.Ordinal)) { pos = saved; break; }
        }
    }

    private static string ReadBlockScalar(ReadOnlySpan<char> fm, ref int pos, bool fold)
    {
        var lines = new List<string>();
        int? baseIndent = null;
        while (pos < fm.Length)
        {
            var saved = pos;
            var line = NextLine(fm, ref pos);
            if (line.IsWhiteSpace()) { lines.Add(string.Empty); continue; }
            var indent = 0;
            while (indent < line.Length && line[indent] == ' ') { indent++; }
            if (indent == 0) { pos = saved; break; }
            baseIndent ??= indent;
            lines.Add(line[Math.Min(baseIndent.Value, indent)..].TrimEnd().ToString());
        }
        while (lines.Count > 0 && lines[^1].Length == 0) { lines.RemoveAt(lines.Count - 1); }
        if (lines.Count == 0) { return string.Empty; }
        if (!fold) { return string.Join('\n', lines).Trim(); }
        var sb = new StringBuilder();
        foreach (var l in lines)
        {
            if (l.Length == 0) { sb.Append('\n'); continue; }
            if (sb.Length > 0 && sb[^1] != '\n') { sb.Append(' '); }
            sb.Append(l.Trim());
        }
        return sb.ToString().Trim();
    }

    private static string Unquote(ReadOnlySpan<char> text)
    {
        if (text.Length >= 2 && text[0] == '"' && text[^1] == '"')
        {
            return text[1..^1].ToString().Replace("\\\"", "\"", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal);
        }
        if (text.Length >= 2 && text[0] == '\'' && text[^1] == '\'')
        {
            return text[1..^1].ToString().Replace("''", "'", StringComparison.Ordinal);
        }
        return text.ToString();
    }
}
