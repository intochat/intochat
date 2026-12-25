using IntoChat.Capabilities.Http;
using IntoChat.Modules.Plugins.ConnectorKit;

namespace IntoChat.Modules.Web.Search;

internal sealed class SearxngSearch(HttpClient client, Uri baseUrl) : ISearchAdapter
{
    public SearchProvider Provider => SearchProvider.Searxng;

    public async Task<WebResult[]> Search(string query, int count, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        var endpoint = new Uri(baseUrl.AbsoluteUri.TrimEnd('/') + $"/search?q={Uri.EscapeDataString(query)}&format=json&safesearch=1");
        using var request = WebSearchHttp.Request(HttpMethod.Get, endpoint);
        var payload = await WebSearchHttp.SendJsonAsync(client, request, WebAotJsonContext.Default.SearxngResponse, ct).ConfigureAwait(false);
        return payload?.Results is { Length: > 0 } items
            ? SearchResults.Normalize(items.Select(static r => (r.Title, r.Url, r.Content)), count)
            : [];
    }
}
