using System.Net.Http.Json;

namespace IntoChat.Modules.Web.Search;

internal sealed class TavilySearch(HttpClient http) : ISearchAdapter
{
    public SearchProvider Provider => SearchProvider.Tavily;

    public async Task<WebResult[]> Search(string query, int count, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        using var response = await http.PostAsJsonAsync(
            "search",
            new TavilyRequest(query, count),
            WebAotJsonContext.Default.TavilyRequest,
            ct);
        response.EnsureSuccessStatusCode();
        var payload = await response.Content.ReadFromJsonAsync(WebAotJsonContext.Default.TavilyResponse, ct);
        return payload?.Results is { Length: > 0 } items
            ? SearchResults.Normalize(items.Select(static r => (r.Title, r.Url, r.Content)), count)
            : [];
    }
}
