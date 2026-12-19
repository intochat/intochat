using System.Net;
using IntoChat.OS.Modules.Web.Reading;

namespace IntoChat.OS.Modules.Web.Search;

internal static class DuckDuckGoHtmlParser
{
    public static List<(string? Title, string? Url, string? Snippet)> Parse(string html)
    {
        var results = new List<(string? Title, string? Url, string? Snippet)>();
        if (string.IsNullOrWhiteSpace(html)) { return results; }
        var cursor = 0;
        while (cursor < html.Length)
        {
            var titleAnchorIdx = HtmlTextExtractor.IndexOfClassToken(html, "result__a", cursor);
            if (titleAnchorIdx < 0) { break; }
            if (!TryReadAnchorBlock(html, titleAnchorIdx, out var nextCursor, out var item))
            {
                if (nextCursor < 0) { break; }
                cursor = nextCursor;
                continue;
            }
            if (item is not null) { results.Add(item.Value); }
            cursor = nextCursor;
        }
        return results;
    }

    public static string? UnwrapUrl(string? rawHref)
    {
        if (string.IsNullOrWhiteSpace(rawHref)) { return null; }
        var decoded = WebUtility.HtmlDecode(rawHref.Trim());
        if (decoded.StartsWith("//", StringComparison.Ordinal)) { decoded = "https:" + decoded; }
        else if (decoded.StartsWith("/l/?", StringComparison.OrdinalIgnoreCase)) { decoded = "https://duckduckgo.com" + decoded; }
        if (!Uri.TryCreate(decoded, UriKind.Absolute, out var uri)) { return null; }
        if (uri.Host.EndsWith("duckduckgo.com", StringComparison.OrdinalIgnoreCase)
            && uri.AbsolutePath.StartsWith("/l/", StringComparison.OrdinalIgnoreCase))
        {
            return UnwrapRedirectTarget(uri.Query);
        }
        return uri.Scheme is "http" or "https" ? uri.AbsoluteUri : null;
    }

    private static bool TryReadAnchorBlock(
        string html,
        int titleAnchorIdx,
        out int nextCursor,
        out (string? Title, string? Url, string? Snippet)? item)
    {
        item = null;
        var tagStart = html.LastIndexOf('<', titleAnchorIdx);
        if (tagStart < 0) { nextCursor = titleAnchorIdx + 9; return false; }
        var tagEnd = HtmlTextExtractor.FindTagEnd(html, tagStart + 1);
        if (tagEnd < 0) { nextCursor = -1; return false; }
        var tagSpan = html.AsSpan(tagStart + 1, tagEnd - tagStart - 1);
        if (!StartsWithAnchorTag(tagSpan)) { nextCursor = tagEnd + 1; return false; }
        var closeAnchor = html.IndexOf("</a>", tagEnd + 1, StringComparison.OrdinalIgnoreCase);
        if (closeAnchor < 0) { nextCursor = -1; return false; }
        var resolvedUrl = UnwrapUrl(HtmlTextExtractor.ExtractAttribute(tagSpan, "href", skipLeadingTagName: true));
        if (resolvedUrl is not null && !IsAdOrInternalUrl(resolvedUrl))
        {
            var title = HtmlTextExtractor.StripHtmlAndDecode(html.Substring(tagEnd + 1, closeAnchor - tagEnd - 1));
            var snippet = ExtractSnippet(html, closeAnchor + 4);
            item = (title, resolvedUrl, snippet ?? string.Empty);
        }
        nextCursor = closeAnchor + 4;
        return true;
    }

    private static string? ExtractSnippet(string html, int afterCloseAnchor)
    {
        var nextAnchorIdx = HtmlTextExtractor.IndexOfClassToken(html, "result__a", afterCloseAnchor);
        var blockLimit = nextAnchorIdx >= 0 ? nextAnchorIdx : html.Length;
        var snippetClassIdx = HtmlTextExtractor.IndexOfClassToken(html, "result__snippet", afterCloseAnchor);
        if (snippetClassIdx < 0 || snippetClassIdx >= blockLimit) { return null; }
        var snippetTagStart = html.LastIndexOf('<', snippetClassIdx);
        if (snippetTagStart < afterCloseAnchor - 4) { return null; }
        var snippetTagEnd = HtmlTextExtractor.FindTagEnd(html, snippetTagStart + 1);
        if (snippetTagEnd <= 0 || snippetTagEnd >= blockLimit) { return null; }
        var snippetClose = HtmlTextExtractor.FindClosingElementEnd(html, snippetTagStart + 1, snippetTagEnd + 1, blockLimit);
        return snippetClose > snippetTagEnd
            ? HtmlTextExtractor.StripHtmlAndDecode(html.Substring(snippetTagEnd + 1, snippetClose - snippetTagEnd - 1))
            : null;
    }

    private static string? UnwrapRedirectTarget(string query)
    {
        var uddg = HtmlTextExtractor.ExtractQueryParameter(query, "uddg");
        if (string.IsNullOrWhiteSpace(uddg)) { return null; }
        try
        {
            var unescaped = Uri.UnescapeDataString(uddg.Replace('+', ' ')).Trim();
            return Uri.TryCreate(unescaped, UriKind.Absolute, out var target) && target.Scheme is "http" or "https"
                ? target.AbsoluteUri
                : null;
        }
        catch (UriFormatException)
        {
            return null;
        }
    }

    private static bool IsAdOrInternalUrl(string url)
        => !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Host.EndsWith("duckduckgo.com", StringComparison.OrdinalIgnoreCase)
                && (uri.AbsolutePath.StartsWith("/y.js", StringComparison.OrdinalIgnoreCase)
                    || uri.Query.Contains("ad_provider=", StringComparison.OrdinalIgnoreCase)
                    || uri.Query.Contains("ad_domain=", StringComparison.OrdinalIgnoreCase)));

    private static bool StartsWithAnchorTag(ReadOnlySpan<char> tagSpan)
    {
        var trimmed = tagSpan.TrimStart();
        return trimmed.Length >= 2 && trimmed[0] is 'a' or 'A' && char.IsWhiteSpace(trimmed[1]);
    }
}
