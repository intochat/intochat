using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Modules.Plugins;
using IntoChat.OS.Modules.Plugins.ConnectorKit;
using IntoChat.OS.Modules.Web.Reading;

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
            if (searxngResults.Length > 0) { return searxngResults; }
        }
        var ddgResults = await TrySearchDuckDuckGoHtmlAsync(query, count, ct).ConfigureAwait(false);
        return ddgResults.Length > 0 ? ddgResults : await TrySearchWikipediaAsync(query, count, ct).ConfigureAwait(false);
    }

    internal static List<(string? Title, string? Url, string? Snippet)> ParseDuckDuckGoHtml(string html)
        => DuckDuckGoHtmlParser.Parse(html);

    internal static string? UnwrapDuckDuckGoUrl(string? rawHref)
        => DuckDuckGoHtmlParser.UnwrapUrl(rawHref);

    private async Task<WebResult[]> TrySearchSearxngAsync(Uri baseUrl, string query, int count, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(SearxngProbeTimeout);
        try
        {
            return await new SearxngSearch(client, baseUrl).Search(query, count, cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsTransientSearchError(ex, ct))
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
            if (response.StatusCode != HttpStatusCode.OK) { return []; }
            var html = await ConnectorHttp.ReadBodyAsync(response, MaxHtmlBytes, ct).ConfigureAwait(false);
            return SearchResults.Normalize(DuckDuckGoHtmlParser.Parse(html), count);
        }
        catch (Exception ex) when (IsTransientSearchError(ex, ct))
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
            var payload = await ConnectorHttp.SendJsonAsync(client, request, PluginsWebJsonContext.Default.WikipediaSearchResponse, ct).ConfigureAwait(false);
            if (payload?.Query?.Search is not { Length: > 0 } items) { return []; }
            var mapped = items
                .Where(static item => !string.IsNullOrWhiteSpace(item.Title))
                .Select(static item =>
                {
                    var title = item.Title!.Trim();
                    return ((string?)title, (string?)$"https://en.wikipedia.org/wiki/{Uri.EscapeDataString(title.Replace(' ', '_'))}", (string?)HtmlTextExtractor.StripHtmlAndDecode(item.Snippet));
                });
            return SearchResults.Normalize(mapped, count);
        }
        catch (Exception ex) when (IsTransientSearchError(ex, ct))
        {
            return [];
        }
    }

    private static bool IsTransientSearchError(Exception ex, CancellationToken ct)
        => ex is HttpRequestException or SocketException or JsonException
            || (ex is TaskCanceledException or OperationCanceledException && !ct.IsCancellationRequested);
}

internal sealed class FreeWebSearchRegistration(IHttpClientFactory? clients = null, IEgress? egress = null)
    : SearchAdapterRegistration(SearchProvider.Free)
{
    public override ISearchAdapter Create(SearchAdapterContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new FreeWebSearch(WebSearchNeuron.CreateClient(clients, egress), context.SearxngUrl);
    }
}
