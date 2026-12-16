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

/// <summary>
/// Universal <see cref="IDocumentationEntity"/> router (<c>[EntityContract("entity.docs.official")]</c>)
/// dispatching dynamically across Microsoft Learn MCP, Context7/doc MCP servers, <see cref="IWebSearch"/>,
/// and a deterministic offline documentation cache.
/// </summary>
[Neuron("ai.entity.docs"), StatelessNeuron]
internal sealed class DocumentationEntityRouterNeuron(
    ILogger<DocumentationEntityRouterNeuron>? logger = null) : Neuron, IDocumentationEntity
{
    private static readonly DocumentationSearchHit[] BuiltInDocsIndex =
    [
        new(
            "Orleans Grains & Reentrancy (.NET)",
            "https://learn.microsoft.com/dotnet/orleans/grains/reentrancy",
            "Orleans grains are single-threaded by default. Mark read-only or non-mutating methods with [ReadOnly] or [AlwaysInterleave] / [Interleaves] to prevent reentrancy deadlocks and never use ConfigureAwait(false) inside grain activations.",
            "offline-docs-cache"),
        new(
            "Native AOT Deployment (.NET)",
            "https://learn.microsoft.com/dotnet/core/deploying/native-aot/",
            "PublishAot=true eliminates JIT compilation and requires trim-safe source generation (JsonSerializerContext, ConfigurationBindingGenerator, zero dynamic Assembly.Load / Reflection.Emit).",
            "offline-docs-cache"),
        new(
            ".NET Aspire AppHost & Service Defaults",
            "https://learn.microsoft.com/dotnet/aspire/fundamentals/app-host-overview",
            "Aspire orchestrates distributed resources, health checks, OpenTelemetry service defaults, and YARP reverse proxy replicas with WithExplicitStart() and WaitFor().",
            "offline-docs-cache"),
        new(
            "System.Numerics.Tensors TensorPrimitives",
            "https://learn.microsoft.com/dotnet/api/system.numerics.tensors.tensorprimitives",
            "TensorPrimitives provides hardware-accelerated SIMD CosineSimilarity, Dot, Norm, and MultiplyAdd over contiguous Span<float> buffers.",
            "offline-docs-cache"),
        new(
            "Flutter Platform Channels & RenderBox",
            "https://docs.flutter.dev/perf/rendering-performance",
            "Avoid full-tree rebuilds on 120Hz CustomPainter scenes; pass immutable topology deltas and keep layout/paint off the synchronous UI thread.",
            "offline-docs-cache"),
    ];

    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<DocumentationEntityRouterNeuron>.Instance;

    public async Task<DocumentationSearchHit[]> SearchOfficialDocsAsync(
        string query,
        int maxResults = 5,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        var limit = Math.Clamp(maxResults, 1, 20);
        var cleanQuery = query.Trim();

        // 1. Try connected documentation MCP server (microsoft-learn / mslearn / context7 / docs)
        var mcpHits = await TrySearchMcpDocsAsync(cleanQuery, limit, ct).ConfigureAwait(true);
        if (mcpHits.Length > 0)
        {
            return mcpHits;
        }

        // 2. Try connected IWebSearch scoped to official docs
        if (Context.ClassOf("web.search") is not null)
        {
            try
            {
                var web = Brain.Get<IWebSearch>(IWebSearch.DefaultKey);
                var provider = await web.Provider().ConfigureAwait(true);
                if (provider is not SearchProvider.Off and not SearchProvider.Native)
                {
                    var webResults = await web.Search($"{cleanQuery} site:learn.microsoft.com", limit).ConfigureAwait(true);
                    if (webResults.Length > 0)
                    {
                        return [.. webResults.Take(limit).Select(static r => new DocumentationSearchHit(
                            r.Title,
                            r.Url.ToString(),
                            r.Snippet,
                            "web.search"))];
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "IWebSearch official docs fallback skipped for query '{Query}'.", cleanQuery);
            }
        }

        // 3. Offline local docs cache (deterministic zero-network fallback)
        return SearchOfflineCache(cleanQuery, limit);
    }

    public async Task<DocumentationPageSnapshot> FetchDocPageAsync(
        string url,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        var cleanUrl = url.Trim();

        if (Context.ClassOf(IMcpToolConnection.TypeName) is not null)
        {
            foreach (var serverName in new[] { "microsoft-learn", "mslearn", "docs", "context7" })
            {
                try
                {
                    var mcp = Brain.Get<IMcpToolConnection>(IMcpToolConnection.KeyOf(serverName));
                    var state = await mcp.ReadState(ct).ConfigureAwait(true);
                    if (!state.Connected)
                    {
                        continue;
                    }

                    var fetchTool = state.Tools.FirstOrDefault(static t =>
                        t.Name.Contains("fetch", StringComparison.OrdinalIgnoreCase)
                        || t.Name.Contains("page", StringComparison.OrdinalIgnoreCase)
                        || t.Name.Contains("doc", StringComparison.OrdinalIgnoreCase));
                    if (fetchTool is null)
                    {
                        continue;
                    }

                    var argsJson = JsonSerializer.Serialize(
                        new Dictionary<string, string>(StringComparer.Ordinal) { ["url"] = cleanUrl },
                        AiModuleWebJsonContext.Default.DictionaryStringString);
                    using var argsDoc = JsonDocument.Parse(argsJson);
                    var rawRes = await mcp.Run(fetchTool.Name, argsDoc.RootElement, ct).ConfigureAwait(true);
                    if (TryExtractMcpText(rawRes, out var text))
                    {
                        return new DocumentationPageSnapshot(cleanUrl, serverName, text, $"mcp:{serverName}");
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogDebug(ex, "MCP doc page fetch failed on server '{Server}'.", serverName);
                }
            }
        }

        var cached = BuiltInDocsIndex.FirstOrDefault(h => string.Equals(h.Url, cleanUrl, StringComparison.OrdinalIgnoreCase));
        if (cached is not null)
        {
            return new DocumentationPageSnapshot(cached.Url, cached.Title, cached.Snippet, "offline-docs-cache");
        }

        return new DocumentationPageSnapshot(cleanUrl, cleanUrl, string.Empty, "offline-docs-cache");
    }

    private static bool TryExtractMcpText(JsonElement root, out string text)
    {
        text = string.Empty;
        if (root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("isError", out var errProp)
            && errProp.ValueKind == JsonValueKind.True)
        {
            return false;
        }

        if (root.ValueKind == JsonValueKind.String)
        {
            text = root.GetString() ?? string.Empty;
            return !string.IsNullOrWhiteSpace(text);
        }

        if (root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("content", out var content)
            && content.ValueKind == JsonValueKind.Array)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var item in content.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object
                    && item.TryGetProperty("text", out var textProp)
                    && textProp.ValueKind == JsonValueKind.String)
                {
                    if (sb.Length > 0)
                    {
                        sb.Append('\n');
                    }

                    sb.Append(textProp.GetString());
                }
            }

            if (sb.Length > 0)
            {
                text = sb.ToString();
                return true;
            }
        }

        text = root.GetRawText();
        return !string.IsNullOrWhiteSpace(text) && !string.Equals(text, "null", StringComparison.Ordinal);
    }

    private async Task<DocumentationSearchHit[]> TrySearchMcpDocsAsync(string query, int limit, CancellationToken ct)
    {
        if (Context.ClassOf(IMcpToolConnection.TypeName) is null)
        {
            return [];
        }

        var candidateServers = new List<string> { "microsoft-learn", "mslearn", "context7", "docs" };
        if (Context.ClassOf("integrations.accounts") is not null)
        {
            try
            {
                var conns = await Brain.Get<IConnectionRequests>(IConnectionRequests.Key(Id.Brain.Value)).ListConnections().ConfigureAwait(true);
                foreach (var c in conns)
                {
                    if (string.Equals(c.Kind, "mcp", StringComparison.OrdinalIgnoreCase)
                        && string.Equals(c.Status, "connected", StringComparison.OrdinalIgnoreCase)
                        && (c.Id.Contains("learn", StringComparison.OrdinalIgnoreCase)
                            || c.Id.Contains("doc", StringComparison.OrdinalIgnoreCase)
                            || c.Id.Contains("context7", StringComparison.OrdinalIgnoreCase))
                        && !candidateServers.Contains(c.Id, StringComparer.OrdinalIgnoreCase))
                    {
                        candidateServers.Insert(0, c.Id);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Could not enumerate MCP documentation connections.");
            }
        }

        foreach (var serverName in candidateServers)
        {
            try
            {
                var mcp = Brain.Get<IMcpToolConnection>(IMcpToolConnection.KeyOf(serverName));
                var state = await mcp.ReadState(ct).ConfigureAwait(true);
                if (!state.Connected)
                {
                    continue;
                }

                var searchTool = state.Tools.FirstOrDefault(static t =>
                    t.Name.Contains("search", StringComparison.OrdinalIgnoreCase)
                    || t.Name.Contains("query", StringComparison.OrdinalIgnoreCase)
                    || t.Name.Contains("docs", StringComparison.OrdinalIgnoreCase));
                if (searchTool is null)
                {
                    continue;
                }

                var argsJson = JsonSerializer.Serialize(
                    new Dictionary<string, string>(StringComparer.Ordinal) { ["query"] = query },
                    AiModuleWebJsonContext.Default.DictionaryStringString);
                using var argsDoc = JsonDocument.Parse(argsJson);
                var rawResult = await mcp.Run(searchTool.Name, argsDoc.RootElement, ct).ConfigureAwait(true);
                if (TryExtractMcpText(rawResult, out var text))
                {
                    var parsed = ParseMcpSearchHits(text, serverName, limit);
                    if (parsed.Length > 0)
                    {
                        return parsed;
                    }

                    return [new DocumentationSearchHit(query, $"mcp://{serverName}/{Uri.EscapeDataString(query)}", text, $"mcp:{serverName}")];
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "MCP doc search skipped on server '{Server}'.", serverName);
            }
        }

        return [];
    }

    private static DocumentationSearchHit[] ParseMcpSearchHits(string rawText, string serverName, int limit)
    {
        try
        {
            using var doc = JsonDocument.Parse(rawText);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("results", out var resultsProp))
            {
                root = resultsProp;
            }

            if (root.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            var hits = new List<DocumentationSearchHit>(limit);
            foreach (var item in root.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var title = item.TryGetProperty("title", out var tp) ? tp.GetString() ?? "" : "";
                var url = item.TryGetProperty("url", out var up) ? up.GetString() ?? "" : "";
                var snippet = item.TryGetProperty("content", out var cp) ? cp.GetString() ?? "" :
                              item.TryGetProperty("snippet", out var sp) ? sp.GetString() ?? "" : "";
                if (!string.IsNullOrWhiteSpace(title) || !string.IsNullOrWhiteSpace(snippet))
                {
                    hits.Add(new DocumentationSearchHit(title, url, snippet, $"mcp:{serverName}"));
                    if (hits.Count >= limit)
                    {
                        break;
                    }
                }
            }

            return [.. hits];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static DocumentationSearchHit[] SearchOfflineCache(string query, int limit)
    {
        var tokens = query.Split([' ', '\t', ',', '.', '/', '-', '_'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var scored = BuiltInDocsIndex
            .Select(doc =>
            {
                var hay = $"{doc.Title} {doc.Snippet} {doc.Url}";
                var matches = tokens.Count(t => t.Length >= 2 && hay.Contains(t, StringComparison.OrdinalIgnoreCase));
                return (Doc: doc, Score: matches);
            })
            .OrderByDescending(static x => x.Score)
            .ToArray();

        var hits = scored.Where(static x => x.Score > 0).Take(limit).Select(static x => x.Doc).ToArray();
        return hits.Length > 0 ? hits : [.. BuiltInDocsIndex.Take(Math.Min(limit, BuiltInDocsIndex.Length))];
    }
}
