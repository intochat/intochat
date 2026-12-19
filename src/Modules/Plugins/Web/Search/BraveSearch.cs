using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Modules.Plugins;
using IntoChat.OS.Modules.Plugins.ConnectorKit;

namespace IntoChat.OS.Modules.Web.Search;

internal sealed class BraveSearch(HttpClient client, Func<CancellationToken, Task<string?>> getKey) : ISearchAdapter
{
    public SearchProvider Provider => SearchProvider.Brave;

    public async Task<WebResult[]> Search(string query, int count, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        var key = await getKey(ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new InvalidOperationException("Brave Search needs an API key: Settings → API keys → Brave.");
        }
        var endpoint = new Uri($"https://api.search.brave.com/res/v1/web/search?q={Uri.EscapeDataString(query)}&count={count}");
        using var request = ConnectorHttp.Request(HttpMethod.Get, endpoint, headers: headers => headers.Add("X-Subscription-Token", key.Trim()));
        var payload = await ConnectorHttp.SendJsonAsync(client, request, PluginsWebJsonContext.Default.BraveResponse, ct).ConfigureAwait(false);
        return payload?.Web?.Results is { Length: > 0 } items
            ? SearchResults.Normalize(items.Select(static r => (r.Title, r.Url, r.Description)), count)
            : [];
    }
}

internal sealed class BraveSearchRegistration(IHttpClientFactory? clients = null, IEgress? egress = null)
    : SearchAdapterRegistration(SearchProvider.Brave)
{
    public override ISearchAdapter Create(SearchAdapterContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new BraveSearch(WebSearchNeuron.CreateClient(clients, egress), ct => context.ResolveKey(WebIntegrations.BraveId, ct));
    }
}
