using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Modules.Plugins;
using IntoChat.OS.Modules.Plugins.ConnectorKit;

namespace IntoChat.OS.Modules.Web.Search;

internal sealed class SearxngSearch(HttpClient client, Uri baseUrl) : ISearchAdapter
{
    public SearchProvider Provider => SearchProvider.Searxng;

    public async Task<WebResult[]> Search(string query, int count, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        var endpoint = new Uri(baseUrl.AbsoluteUri.TrimEnd('/') + $"/search?q={Uri.EscapeDataString(query)}&format=json&safesearch=1");
        using var request = ConnectorHttp.Request(HttpMethod.Get, endpoint);
        var payload = await ConnectorHttp.SendJsonAsync(client, request, PluginsWebJsonContext.Default.SearxngResponse, ct).ConfigureAwait(false);
        return payload?.Results is { Length: > 0 } items
            ? SearchResults.Normalize(items.Select(static r => (r.Title, r.Url, r.Content)), count)
            : [];
    }
}

internal sealed class SearxngSearchRegistration(IHttpClientFactory? clients = null, IEgress? egress = null)
    : SearchAdapterRegistration(SearchProvider.Searxng)
{
    public override ISearchAdapter Create(SearchAdapterContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.SearxngUrl is null || !HttpsEndpoint.IsValid(context.SearxngUrl, requireHttps: false, allowLoopbackHttp: true))
        {
            throw new InvalidOperationException("SearXNG needs a URL. Configure it in Settings → AI → Web & tools.");
        }
        return new SearxngSearch(WebSearchNeuron.CreateClient(clients, egress), context.SearxngUrl);
    }
}
