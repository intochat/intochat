using System.Buffers;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;

namespace IntoChat.OS.Modules.Web.Reading;

internal static partial class HtmlTextExtractor
{
    private static readonly SearchValues<char> AngleBrackets = SearchValues.Create(['<', '>']);

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRuns();

    public static int FindTagEnd(string text, int from)
    {
        var quote = '\0';
        for (var i = from; i < text.Length; i++)
        {
            var c = text[i];
            if (quote != '\0')
            {
                if (c == quote) { quote = '\0'; }
            }
            else if (c is '"' or '\'') { quote = c; }
            else if (c == '>') { return i; }
        }
        return -1;
    }

    public static string? ExtractAttribute(ReadOnlySpan<char> tagOrAttrs, string name, bool skipLeadingTagName = false)
    {
        var i = 0;
        if (skipLeadingTagName)
        {
            while (i < tagOrAttrs.Length && !char.IsWhiteSpace(tagOrAttrs[i])) { i++; }
        }
        while (i < tagOrAttrs.Length)
        {
            while (i < tagOrAttrs.Length && char.IsWhiteSpace(tagOrAttrs[i])) { i++; }
            var attrName = ReadToken(tagOrAttrs, ref i, stopAtEquals: true);
            while (i < tagOrAttrs.Length && char.IsWhiteSpace(tagOrAttrs[i])) { i++; }
            var value = i < tagOrAttrs.Length && tagOrAttrs[i] == '=' ? ReadAttrValue(tagOrAttrs, ref i) : ReadOnlySpan<char>.Empty;
            if (attrName.Equals(name, StringComparison.OrdinalIgnoreCase)) { return value.ToString(); }
        }
        return null;
    }

    public static string CollapseRuns(string text)
        => string.IsNullOrEmpty(text) ? string.Empty : WhitespaceRuns().Replace(text, " ");

    public static string CollapseWhitespace(string text) => CollapseRuns(text).Trim();

    public static string StripHtmlAndDecode(string? rawHtml)
    {
        if (string.IsNullOrWhiteSpace(rawHtml)) { return string.Empty; }
        var sb = new StringBuilder(rawHtml.Length);
        var span = rawHtml.AsSpan();
        while (!span.IsEmpty)
        {
            var lt = span.IndexOfAny(AngleBrackets);
            if (lt < 0)
            {
                sb.Append(span);
                break;
            }
            if (span[lt] == '>')
            {
                sb.Append(span[..(lt + 1)]);
                span = span[(lt + 1)..];
                continue;
            }
            sb.Append(span[..lt]);
            var gt = span[(lt + 1)..].IndexOf('>');
            if (gt < 0) { break; }
            sb.Append(' ');
            span = span[(lt + gt + 2)..];
        }
        return CollapseWhitespace(WebUtility.HtmlDecode(sb.ToString()));
    }

    public static string? ExtractQueryParameter(string query, string key)
    {
        if (string.IsNullOrEmpty(query)) { return null; }
        return HttpUtility.ParseQueryString(query).Get(key);
    }

    public static int IndexOfClassToken(string html, string className, int startIndex)
    {
        var idx = startIndex;
        while (idx < html.Length)
        {
            var found = html.IndexOf(className, idx, StringComparison.OrdinalIgnoreCase);
            if (found < 0) { return -1; }
            var beforeOk = found == 0 || IsClassDelimiter(html[found - 1]);
            var afterPos = found + className.Length;
            var afterOk = afterPos >= html.Length || IsClassDelimiter(html[afterPos]);
            if (beforeOk && afterOk) { return found; }
            idx = afterPos;
        }
        return -1;
    }

    public static int FindClosingElementEnd(string html, int openNameStart, int contentStart, int limit)
    {
        var span = html.AsSpan(openNameStart);
        var nameLen = 0;
        while (nameLen < span.Length && !char.IsWhiteSpace(span[nameLen]) && span[nameLen] is not ('>' or '/')) { nameLen++; }
        if (nameLen == 0) { return -1; }
        var closeIdx = html.IndexOf("</" + span[..nameLen].ToString(), contentStart, StringComparison.OrdinalIgnoreCase);
        return closeIdx >= 0 && closeIdx <= limit ? closeIdx : -1;
    }

    private static ReadOnlySpan<char> ReadToken(ReadOnlySpan<char> span, ref int i, bool stopAtEquals)
    {
        var start = i;
        while (i < span.Length && !char.IsWhiteSpace(span[i]) && span[i] != '/' && (!stopAtEquals || span[i] != '=')) { i++; }
        return span[start..i];
    }

    private static ReadOnlySpan<char> ReadAttrValue(ReadOnlySpan<char> span, ref int i)
    {
        i++;
        while (i < span.Length && char.IsWhiteSpace(span[i])) { i++; }
        if (i < span.Length && span[i] is '"' or '\'')
        {
            var quote = span[i++];
            var start = i;
            while (i < span.Length && span[i] != quote) { i++; }
            var value = span[start..i];
            if (i < span.Length) { i++; }
            return value;
        }
        return ReadToken(span, ref i, stopAtEquals: false);
    }

    private static bool IsClassDelimiter(char ch) => char.IsWhiteSpace(ch) || ch is '"' or '\'';
}
