using IntoChat.Software.Browser.Contracts;
using IntoChat.Sdk.Connectors.Http;
using Orleans;

namespace IntoChat.Software.Browser.Internal;

internal interface IWebSearchProvider
{
    string Name { get; }

    Task<WebSearchHit[]> SearchAsync(string query, int maxResults, CancellationToken ct = default);
}

[GrainType(IWebSearch.TypeName)]
internal sealed class WebSearch(IEnumerable<IWebSearchProvider> providers) : Neuron, IWebSearch
{
    public async Task<WebSearchResult> SearchAsync(string query, int maxResults = 5, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        var limit = Math.Clamp(maxResults, 1, 50);

        Exception? lastError = null;
        foreach (var provider in providers)
        {
            try
            {
                var hits = await provider.SearchAsync(query, limit, ct);
                if (hits.Length > 0)
                {
                    return new WebSearchResult(query, provider.Name, hits);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastError = ex;
            }
        }

        throw new WebSearchUnavailableException(
            $"All configured external web search providers failed for query '{query}'.",
            lastError ?? new InvalidOperationException("No search providers configured."));
    }
}

[GrainType(IWebReader.TypeName)]
internal sealed class WebReader(IEgress egress) : Neuron, IWebReader
{
    public async Task<WebPageDocument> ReadAsync(string url, CancellationToken ct = default)
    {
        var uri = PublicInternetGuard.EnsureAllowed(url);
        var client = egress.Client("browser.public");
        using var response = await client.GetAsync(uri, ct);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync(ct);
        return new WebPageDocument(uri.AbsoluteUri, uri.Host, body);
    }
}
