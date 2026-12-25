using System.Net.Http.Json;

namespace IntoChat.Modules.Web.Search;

internal sealed class BraveSearch(HttpClient http) : ISearchAdapter
{
    public SearchProvider Provider => SearchProvider.Brave;

    public async Task<WebResult[]> Search(string query, int count, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        var payload = await http.GetFromJsonAsync(
            $"web/search?q={Uri.EscapeDataString(query)}&count={count}",
            WebAotJsonContext.Default.BraveResponse,
            ct);
        return payload?.Web?.Results is { Length: > 0 } items
            ? SearchResults.Normalize(items.Select(static r => (r.Title, r.Url, r.Description)), count)
            : [];
    }
}
