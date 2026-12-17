using System.Net;
using System.Net.Sockets;
using System.Text;
using IntoChat.OS.Modules.Plugins.ConnectorKit;

namespace IntoChat.OS.Modules.Web.Search;

internal sealed class FreeWebSearch(HttpClient client, Uri? searxngUrl = null) : ISearchAdapter
{
    private const int MaxHtmlBytes = 524_288;
    private static readonly TimeSpan SearxngProbeTimeout = TimeSpan.FromSeconds(4);

    public SearchProvider Provider => SearchProvider.Free;

    public async Task<WebResult[]> Search(string query, int count, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);

        if (searxngUrl is not null && HttpsEndpoint.IsValid(searxngUrl, requireHttps: false, allowLoopbackHttp: true))
        {
            var searxngResults = await TrySearchSearxngAsync(searxngUrl, query, count, ct).ConfigureAwait(false);
            if (searxngResults.Length > 0)
            {
                return searxngResults;
            }
        }

        var ddgResults = await TrySearchDuckDuckGoHtmlAsync(query, count, ct).ConfigureAwait(false);
        if (ddgResults.Length > 0)
        {
            return ddgResults;
        }

        return await TrySearchWikipediaAsync(query, count, ct).ConfigureAwait(false);
    }

    private async Task<WebResult[]> TrySearchSearxngAsync(Uri baseUrl, string query, int count, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(SearxngProbeTimeout);
        try
        {
            var searxng = new SearxngSearch(client, baseUrl);
            return await searxng.Search(query, count, cts.Token).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            return [];
        }
        catch (SocketException)
        {
            return [];
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return [];
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return [];
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }

    private async Task<WebResult[]> TrySearchDuckDuckGoHtmlAsync(string query, int count, CancellationToken ct)
    {
        try
        {
            var endpoint = new Uri($"https://html.duckduckgo.com/html/?q={Uri.EscapeDataString(query)}");
            using var request = ConnectorHttp.Request(HttpMethod.Get, endpoint, accept: "text/html");
            using var response = await ConnectorHttp.SendAsync(client, request, ct).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                return [];
            }

            var html = await ConnectorHttp.ReadBodyAsync(response, MaxHtmlBytes, ct).ConfigureAwait(false);
            var rawItems = ParseDuckDuckGoHtml(html);
            return SearchResults.Normalize(rawItems, count);
        }
        catch (HttpRequestException)
        {
            return [];
        }
        catch (SocketException)
        {
            return [];
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return [];
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return [];
        }
    }

    private async Task<WebResult[]> TrySearchWikipediaAsync(string query, int count, CancellationToken ct)
    {
        try
        {
            var endpoint = new Uri($"https://en.wikipedia.org/w/api.php?action=query&list=search&srsearch={Uri.EscapeDataString(query)}&srlimit={count}&utf8=1&format=json");
            using var request = ConnectorHttp.Request(HttpMethod.Get, endpoint);
            var payload = await ConnectorHttp.SendJsonAsync(client, request, WebJson.Default.WikipediaSearchResponse, ct).ConfigureAwait(false);
            if (payload?.Query?.Search is not { Length: > 0 } items)
            {
                return [];
            }

            var mapped = items
                .Where(static item => !string.IsNullOrWhiteSpace(item.Title))
                .Select(static item =>
                {
                    var title = item.Title!.Trim();
                    var slug = Uri.EscapeDataString(title.Replace(' ', '_'));
                    var url = $"https://en.wikipedia.org/wiki/{slug}";
                    var snippet = StripHtmlAndDecode(item.Snippet);
                    return ((string?)title, (string?)url, (string?)snippet);
                });

            return SearchResults.Normalize(mapped, count);
        }
        catch (HttpRequestException)
        {
            return [];
        }
        catch (SocketException)
        {
            return [];
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return [];
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return [];
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }

    internal static List<(string? Title, string? Url, string? Snippet)> ParseDuckDuckGoHtml(string html)
    {
        var results = new List<(string? Title, string? Url, string? Snippet)>();
        if (string.IsNullOrWhiteSpace(html))
        {
            return results;
        }

        var cursor = 0;
        while (cursor < html.Length)
        {
            var titleAnchorIdx = IndexOfClassToken(html, "result__a", cursor);
            if (titleAnchorIdx < 0)
            {
                break;
            }

            var tagStart = html.LastIndexOf('<', titleAnchorIdx);
            if (tagStart < 0)
            {
                cursor = titleAnchorIdx + 9;
                continue;
            }

            var tagEnd = FindTagEnd(html, tagStart + 1);
            if (tagEnd < 0)
            {
                break;
            }

            var tagSpan = html.AsSpan(tagStart + 1, tagEnd - tagStart - 1);
            if (!StartsWithAnchorTag(tagSpan))
            {
                cursor = tagEnd + 1;
                continue;
            }

            var rawHref = ExtractAttribute(tagSpan, "href");
            var closeAnchor = html.IndexOf("</a>", tagEnd + 1, StringComparison.OrdinalIgnoreCase);
            if (closeAnchor < 0)
            {
                break;
            }

            var rawTitleHtml = html.Substring(tagEnd + 1, closeAnchor - tagEnd - 1);
            var nextAnchorIdx = IndexOfClassToken(html, "result__a", closeAnchor + 4);
            var blockLimit = nextAnchorIdx >= 0 ? nextAnchorIdx : html.Length;

            string? snippet = null;
            var snippetClassIdx = IndexOfClassToken(html, "result__snippet", closeAnchor + 4);
            if (snippetClassIdx >= 0 && snippetClassIdx < blockLimit)
            {
                var snippetTagStart = html.LastIndexOf('<', snippetClassIdx);
                if (snippetTagStart >= closeAnchor)
                {
                    var snippetTagEnd = FindTagEnd(html, snippetTagStart + 1);
                    if (snippetTagEnd > 0 && snippetTagEnd < blockLimit)
                    {
                        var snippetClose = FindClosingElementEnd(html, snippetTagStart + 1, snippetTagEnd + 1, blockLimit);
                        if (snippetClose > snippetTagEnd)
                        {
                            var rawSnippetHtml = html.Substring(snippetTagEnd + 1, snippetClose - snippetTagEnd - 1);
                            snippet = StripHtmlAndDecode(rawSnippetHtml);
                        }
                    }
                }
            }

            var resolvedUrl = UnwrapDuckDuckGoUrl(rawHref);
            if (resolvedUrl is not null && !IsDuckDuckGoAdOrInternalUrl(resolvedUrl))
            {
                var title = StripHtmlAndDecode(rawTitleHtml);
                results.Add((title, resolvedUrl, snippet ?? string.Empty));
            }

            cursor = closeAnchor + 4;
        }

        return results;
    }

    internal static string? UnwrapDuckDuckGoUrl(string? rawHref)
    {
        if (string.IsNullOrWhiteSpace(rawHref))
        {
            return null;
        }

        var decoded = WebUtility.HtmlDecode(rawHref.Trim());
        if (decoded.StartsWith("//", StringComparison.Ordinal))
        {
            decoded = "https:" + decoded;
        }
        else if (decoded.StartsWith("/l/?", StringComparison.OrdinalIgnoreCase))
        {
            decoded = "https://duckduckgo.com" + decoded;
        }

        if (!Uri.TryCreate(decoded, UriKind.Absolute, out var uri))
        {
            return null;
        }

        if (uri.Host.EndsWith("duckduckgo.com", StringComparison.OrdinalIgnoreCase)
            && uri.AbsolutePath.StartsWith("/l/", StringComparison.OrdinalIgnoreCase))
        {
            var uddg = ExtractQueryParameter(uri.Query, "uddg");
            if (!string.IsNullOrWhiteSpace(uddg))
            {
                string unescaped;
                try
                {
                    unescaped = Uri.UnescapeDataString(uddg.Replace('+', ' '));
                }
                catch (UriFormatException)
                {
                    return null;
                }

                return Uri.TryCreate(unescaped.Trim(), UriKind.Absolute, out var target)
                    && target.Scheme is "http" or "https"
                    ? target.AbsoluteUri
                    : null;
            }
        }

        return uri.Scheme is "http" or "https" ? uri.AbsoluteUri : null;
    }

    private static bool IsDuckDuckGoAdOrInternalUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return true;
        }

        return uri.Host.EndsWith("duckduckgo.com", StringComparison.OrdinalIgnoreCase)
            && (uri.AbsolutePath.StartsWith("/y.js", StringComparison.OrdinalIgnoreCase)
                || uri.Query.Contains("ad_provider=", StringComparison.OrdinalIgnoreCase)
                || uri.Query.Contains("ad_domain=", StringComparison.OrdinalIgnoreCase));
    }

    private static string? ExtractQueryParameter(string query, string key)
    {
        if (string.IsNullOrEmpty(query))
        {
            return null;
        }

        var span = query.AsSpan();
        if (span[0] == '?')
        {
            span = span[1..];
        }

        while (!span.IsEmpty)
        {
            var amp = span.IndexOf('&');
            var segment = amp < 0 ? span : span[..amp];
            var eq = segment.IndexOf('=');
            if (eq > 0 && segment[..eq].Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                return segment[(eq + 1)..].ToString();
            }

            if (amp < 0)
            {
                break;
            }

            span = span[(amp + 1)..];
        }

        return null;
    }

    internal static string StripHtmlAndDecode(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(html.Length);
        var inTag = false;
        char quote = '\0';
        foreach (var ch in html)
        {
            if (inTag)
            {
                if (quote != '\0')
                {
                    if (ch == quote)
                    {
                        quote = '\0';
                    }
                }
                else if (ch is '"' or '\'')
                {
                    quote = ch;
                }
                else if (ch == '>')
                {
                    inTag = false;
                }
            }
            else if (ch == '<')
            {
                inTag = true;
            }
            else
            {
                sb.Append(ch);
            }
        }

        var decoded = WebUtility.HtmlDecode(sb.ToString());
        var collapsed = new StringBuilder(decoded.Length);
        var prevSpace = false;
        foreach (var ch in decoded)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!prevSpace && collapsed.Length > 0)
                {
                    collapsed.Append(' ');
                    prevSpace = true;
                }
            }
            else
            {
                collapsed.Append(ch);
                prevSpace = false;
            }
        }

        if (collapsed.Length > 0 && collapsed[^1] == ' ')
        {
            collapsed.Length--;
        }

        return collapsed.ToString();
    }

    private static int IndexOfClassToken(string html, string className, int startIndex)
    {
        var idx = startIndex;
        while (idx < html.Length)
        {
            var found = html.IndexOf(className, idx, StringComparison.OrdinalIgnoreCase);
            if (found < 0)
            {
                return -1;
            }

            var beforeOk = found == 0 || IsClassDelimiter(html[found - 1]);
            var afterPos = found + className.Length;
            var afterOk = afterPos >= html.Length || IsClassDelimiter(html[afterPos]);
            if (beforeOk && afterOk)
            {
                return found;
            }

            idx = found + className.Length;
        }

        return -1;
    }

    private static bool IsClassDelimiter(char ch)
        => char.IsWhiteSpace(ch) || ch is '"' or '\'';

    private static bool StartsWithAnchorTag(ReadOnlySpan<char> tagSpan)
    {
        var trimmed = tagSpan.TrimStart();
        return trimmed.Length >= 2
            && (trimmed[0] is 'a' or 'A')
            && char.IsWhiteSpace(trimmed[1]);
    }

    private static int FindClosingElementEnd(string html, int openNameStart, int contentStart, int limit)
    {
        var span = html.AsSpan(openNameStart);
        var nameLen = 0;
        while (nameLen < span.Length && !char.IsWhiteSpace(span[nameLen]) && span[nameLen] != '>' && span[nameLen] != '/')
        {
            nameLen++;
        }

        if (nameLen == 0)
        {
            return -1;
        }

        var closeTag = "</" + span[..nameLen].ToString();
        var closeIdx = html.IndexOf(closeTag, contentStart, StringComparison.OrdinalIgnoreCase);
        return closeIdx >= 0 && closeIdx <= limit ? closeIdx : -1;
    }

    private static int FindTagEnd(string text, int from)
    {
        char quote = '\0';
        for (var i = from; i < text.Length; i++)
        {
            var c = text[i];
            if (quote != '\0')
            {
                if (c == quote)
                {
                    quote = '\0';
                }
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else if (c == '>')
            {
                return i;
            }
        }

        return -1;
    }

    private static string? ExtractAttribute(ReadOnlySpan<char> tagSpan, string name)
    {
        var i = 0;
        while (i < tagSpan.Length && !char.IsWhiteSpace(tagSpan[i]))
        {
            i++;
        }

        while (i < tagSpan.Length)
        {
            while (i < tagSpan.Length && char.IsWhiteSpace(tagSpan[i]))
            {
                i++;
            }

            var nameStart = i;
            while (i < tagSpan.Length && !char.IsWhiteSpace(tagSpan[i]) && tagSpan[i] != '=' && tagSpan[i] != '/')
            {
                i++;
            }

            var attrName = tagSpan[nameStart..i];
            while (i < tagSpan.Length && char.IsWhiteSpace(tagSpan[i]))
            {
                i++;
            }

            ReadOnlySpan<char> value = default;
            if (i < tagSpan.Length && tagSpan[i] == '=')
            {
                i++;
                while (i < tagSpan.Length && char.IsWhiteSpace(tagSpan[i]))
                {
                    i++;
                }

                if (i < tagSpan.Length && (tagSpan[i] == '"' || tagSpan[i] == '\''))
                {
                    var quote = tagSpan[i++];
                    var valStart = i;
                    while (i < tagSpan.Length && tagSpan[i] != quote)
                    {
                        i++;
                    }

                    value = tagSpan[valStart..i];
                    if (i < tagSpan.Length)
                    {
                        i++;
                    }
                }
                else
                {
                    var valStart = i;
                    while (i < tagSpan.Length && !char.IsWhiteSpace(tagSpan[i]))
                    {
                        i++;
                    }

                    value = tagSpan[valStart..i];
                }
            }

            if (attrName.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return value.ToString();
            }
        }

        return null;
    }
}

internal sealed class FreeWebSearchRegistration(IHttpClientFactory? clients = null)
    : SearchAdapterRegistration(SearchProvider.Free)
{
    public override ISearchAdapter Create(SearchAdapterContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new FreeWebSearch(WebSearchNeuron.CreateClient(clients), context.SearxngUrl);
    }
}
