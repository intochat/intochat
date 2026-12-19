using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Entities;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Web;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Decisions;

[Neuron("ai.entity.docs"), StatelessNeuron]
internal sealed partial class DocumentationEntityRouterNeuron(
    ILogger<DocumentationEntityRouterNeuron>? logger = null) : Neuron, IDocumentationEntity
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<DocumentationEntityRouterNeuron>.Instance;

    public async Task<DocumentationSearchHit[]> SearchOfficialDocsAsync(
        string query,
        int maxResults = 5,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        var limit = Math.Clamp(maxResults, 1, 20);
        var cleanQuery = query.Trim();

        var mcpHits = await TrySearchMcpDocsAsync(cleanQuery, limit, ct).ConfigureAwait(true);
        if (mcpHits.Length > 0) { return mcpHits; }

        var webHits = await TrySearchWebDocsAsync(cleanQuery, limit).ConfigureAwait(true);
        return webHits.Length > 0 ? webHits : DocumentationIndexLookup.SearchOfflineCache(cleanQuery, limit);
    }

    public async Task<DocumentationPageSnapshot> FetchDocPageAsync(string url, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        var cleanUrl = url.Trim();
        if (await TryFetchMcpDocPageAsync(cleanUrl, ct).ConfigureAwait(true) is { } mcpPage) { return mcpPage; }
        return DocumentationIndexLookup.LookupOfflinePage(cleanUrl);
    }

    private async Task<DocumentationSearchHit[]> TrySearchWebDocsAsync(string query, int limit)
    {
        if (Context.ClassOf("web.search") is null) { return []; }
        try
        {
            var web = Brain.Get<IWebSearch>(IWebSearch.DefaultKey);
            var provider = await web.Provider().ConfigureAwait(true);
            if (provider is SearchProvider.Off or SearchProvider.Native) { return []; }
            var webResults = await web.Search($"{query} site:learn.microsoft.com", limit).ConfigureAwait(true);
            return webResults.Length > 0
                ? [.. webResults.Take(limit).Select(static r => new DocumentationSearchHit(r.Title, r.Url.ToString(), r.Snippet, "web.search"))]
                : [];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            WebSearchFallbackSkipped(_logger, ex, query);
            return [];
        }
    }

    private async Task<DocumentationPageSnapshot?> TryFetchMcpDocPageAsync(string cleanUrl, CancellationToken ct)
    {
        if (Context.ClassOf(IMcpToolConnection.TypeName) is null) { return null; }
        foreach (var serverName in new[] { "microsoft-learn", "mslearn", "docs", "context7" })
        {
            if (await TryFetchFromServerAsync(serverName, cleanUrl, ct).ConfigureAwait(true) is { } page) { return page; }
        }

        return null;
    }

    private async Task<DocumentationPageSnapshot?> TryFetchFromServerAsync(string serverName, string cleanUrl, CancellationToken ct)
    {
        try
        {
            var mcp = Brain.Get<IMcpToolConnection>(IMcpToolConnection.KeyOf(serverName));
            var state = await mcp.ReadState(ct).ConfigureAwait(true);
            var fetchTool = state.Connected ? state.Tools.FirstOrDefault(static t => t.Name.Contains("fetch", StringComparison.OrdinalIgnoreCase) || t.Name.Contains("page", StringComparison.OrdinalIgnoreCase) || t.Name.Contains("doc", StringComparison.OrdinalIgnoreCase)) : null;
            if (fetchTool is null) { return null; }

            var argsJson = JsonSerializer.Serialize(new Dictionary<string, string>(StringComparer.Ordinal) { ["url"] = cleanUrl }, AiModuleWebJsonContext.Default.DictionaryStringString);
            using var argsDoc = JsonDocument.Parse(argsJson);
            var rawRes = await mcp.Run(fetchTool.Name, argsDoc.RootElement, ct).ConfigureAwait(true);
            return DocumentationIndexLookup.TryExtractMcpText(rawRes, out var text) ? new DocumentationPageSnapshot(cleanUrl, serverName, text, $"mcp:{serverName}") : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { McpFetchSkipped(_logger, ex, serverName); return null; }
    }

    private async Task<DocumentationSearchHit[]> TrySearchMcpDocsAsync(string query, int limit, CancellationToken ct)
    {
        if (Context.ClassOf(IMcpToolConnection.TypeName) is null) { return []; }
        foreach (var serverName in await CollectDocServersAsync().ConfigureAwait(true))
        {
            var hits = await TryQueryMcpServerAsync(serverName, query, limit, ct).ConfigureAwait(true);
            if (hits.Length > 0) { return hits; }
        }

        return [];
    }

    private async Task<List<string>> CollectDocServersAsync()
    {
        var candidateServers = new List<string> { "microsoft-learn", "mslearn", "context7", "docs" };
        if (Context.ClassOf("integrations.accounts") is null) { return candidateServers; }
        try
        {
            var conns = await Brain.Get<IConnectionRequests>(IConnectionRequests.Key(Id.Brain.Value)).ListConnections().ConfigureAwait(true);
            foreach (var c in conns)
            {
                if (string.Equals(c.Kind, "mcp", StringComparison.OrdinalIgnoreCase) && string.Equals(c.Status, "connected", StringComparison.OrdinalIgnoreCase)
                    && (c.Id.Contains("learn", StringComparison.OrdinalIgnoreCase) || c.Id.Contains("doc", StringComparison.OrdinalIgnoreCase) || c.Id.Contains("context7", StringComparison.OrdinalIgnoreCase))
                    && !candidateServers.Contains(c.Id, StringComparer.OrdinalIgnoreCase))
                {
                    candidateServers.Insert(0, c.Id);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { McpEnumerationSkipped(_logger, ex); }
        return candidateServers;
    }

    private async Task<DocumentationSearchHit[]> TryQueryMcpServerAsync(string serverName, string query, int limit, CancellationToken ct)
    {
        try
        {
            var mcp = Brain.Get<IMcpToolConnection>(IMcpToolConnection.KeyOf(serverName));
            var state = await mcp.ReadState(ct).ConfigureAwait(true);
            var searchTool = state.Connected ? state.Tools.FirstOrDefault(static t => t.Name.Contains("search", StringComparison.OrdinalIgnoreCase) || t.Name.Contains("query", StringComparison.OrdinalIgnoreCase) || t.Name.Contains("docs", StringComparison.OrdinalIgnoreCase)) : null;
            if (searchTool is null) { return []; }

            var argsJson = JsonSerializer.Serialize(new Dictionary<string, string>(StringComparer.Ordinal) { ["query"] = query }, AiModuleWebJsonContext.Default.DictionaryStringString);
            using var argsDoc = JsonDocument.Parse(argsJson);
            var rawResult = await mcp.Run(searchTool.Name, argsDoc.RootElement, ct).ConfigureAwait(true);
            if (!DocumentationIndexLookup.TryExtractMcpText(rawResult, out var text)) { return []; }
            var parsed = DocumentationIndexLookup.ParseMcpSearchHits(text, serverName, limit);
            return parsed.Length > 0 ? parsed : [new DocumentationSearchHit(query, $"mcp://{serverName}/{Uri.EscapeDataString(query)}", text, $"mcp:{serverName}")];
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { McpSearchSkipped(_logger, ex, serverName); return []; }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "IWebSearch official docs fallback skipped for query '{Query}'.")]
    private static partial void WebSearchFallbackSkipped(ILogger logger, Exception ex, string query);

    [LoggerMessage(Level = LogLevel.Debug, Message = "MCP doc page fetch failed on server '{Server}'.")]
    private static partial void McpFetchSkipped(ILogger logger, Exception ex, string server);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Could not enumerate MCP documentation connections.")]
    private static partial void McpEnumerationSkipped(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Debug, Message = "MCP doc search skipped on server '{Server}'.")]
    private static partial void McpSearchSkipped(ILogger logger, Exception ex, string server);
}
