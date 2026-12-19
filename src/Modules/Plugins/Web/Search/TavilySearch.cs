using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Modules.Plugins;
using IntoChat.OS.Modules.Plugins.ConnectorKit;

namespace IntoChat.OS.Modules.Web.Search;

internal sealed class TavilySearch(HttpClient client, Func<CancellationToken, Task<string?>> getKey) : ISearchAdapter
{
    private static readonly Uri Endpoint = new("https://api.tavily.com/search");

    public SearchProvider Provider => SearchProvider.Tavily;

    public async Task<WebResult[]> Search(string query, int count, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        var key = await getKey(ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new InvalidOperationException("Tavily needs an API key: Settings → API keys → Tavily.");
        }
        using var request = ConnectorHttp.Request(
            HttpMethod.Post,
            Endpoint,
            ConnectorHttp.JsonBody(new TavilyRequest(query, count), PluginsWebJsonContext.Default.TavilyRequest),
            bearer: key.Trim());
        var payload = await ConnectorHttp.SendJsonAsync(client, request, PluginsWebJsonContext.Default.TavilyResponse, ct).ConfigureAwait(false);
        return payload?.Results is { Length: > 0 } items
            ? SearchResults.Normalize(items.Select(static r => (r.Title, r.Url, r.Content)), count)
            : [];
    }
}

internal sealed class TavilySearchRegistration(IHttpClientFactory? clients = null, IEgress? egress = null)
    : SearchAdapterRegistration(SearchProvider.Tavily)
{
    public override ISearchAdapter Create(SearchAdapterContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new TavilySearch(WebSearchNeuron.CreateClient(clients, egress), ct => context.ResolveKey(WebIntegrations.TavilyId, ct));
    }
}
