using System.ComponentModel;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Modules.Web;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

/// <summary>
/// DDD Value Object / Aggregate managing an agent turn's active and deferred tool catalog.
/// Replaces the old ASCII 3-gram <c>ToolRouter</c> + <c>TurnToolWidener</c> split:
/// <list type="number">
/// <item>User-connected external MCP / <c>IToolSource</c> packs (up to 24 tools, e.g. Muncly CRM, Linear) stay coherent and are NEVER sliced apart by ASCII trigram hashing on non-English queries.</item>
/// <item>Internal OS contract &amp; operation tools are narrowed lexically when &gt;16, while preserving preferred contracts and System-1 fast-path hints.</item>
/// <item>Exposes an official MEAI <c>tools_search</c> function (using English keywords over tool names + descriptions) and widens via <c>neurons_search</c> or app-launch signals cleanly.</item>
/// </list>
/// </summary>
internal sealed partial class AgentToolSet
{
    public const string ToolsSearchName = "tools_search";
    public const string ActivateArtCraftStudioName = "artcraft_activate_studio";
    private const int InlineExternalPackLimit = 24;
    private const int InlineOsToolLimit = 18;
    private const int RoutedOsTopK = 8;
    private const int MaxActivatedStudioTools = 32;

    /// <summary>
    /// Tier 0 language-agnostic core OS tools always included when a non-English/0-score prompt would otherwise
    /// fall back to an arbitrary alphabetical slice.
    /// </summary>
    internal static readonly HashSet<string> Tier0CorePinnedToolNames = new(StringComparer.Ordinal)
    {
        "ai_brain_memory_search_memory",
        "ai_brain_memory_read_memory_detail",
        "ai_brain_memory_remember_fact_or_rule",
        "ai_brain_memory_person_brief",
        "ai_memory_search",
        "ai_memory_expand",
        "ai_memory_remember_fact",
        "ai_memory_remember_preference",
        "ai_personal_memory_search",
        "ai_personal_memory_person_brief",
        "files_list",
        "files_read",
        "tasks_list",
        "tasks_create",
        "web_search",
        "web_read",
        "focus_point",
        "workspace_skill_read",
    };

    public static IReadOnlyList<AIFunction> SelectInitial(
        IReadOnlyList<AIFunction> routableTools,
        string inputText,
        string[]? preferredContracts,
        SystemOneHint? fastPath,
        bool hasMetaDiscovery,
        string[]? preferredToolNames = null)
    {
        if (routableTools.Count == 0)
        {
            return [];
        }

        // Partition user-connected external integrations (Muncly CRM, MCP servers) and open workspace app OperationTools
        // from internal OS contract tools so Cyrillic/multilingual prompts never slice active integrations or open apps!
        var externalSourceTools = routableTools
            .Where(static t => t is ToolSourceTools.ToolSourceFunction)
            .ToArray();
        var openAppOperationTools = routableTools
            .Where(static t => t is OperationTool)
            .ToArray();
        var internalOsTools = routableTools
            .Where(static t => t is not ToolSourceTools.ToolSourceFunction and not OperationTool)
            .ToArray();

        var selected = new List<AIFunction>(Math.Min(routableTools.Count, InlineExternalPackLimit + InlineOsToolLimit + 8));

        if (externalSourceTools.Length <= InlineExternalPackLimit)
        {
            selected.AddRange(externalSourceTools);
        }
        else
        {
            var positiveExternal = RankLexically(externalSourceTools, inputText, InlineExternalPackLimit, requirePositiveScore: true);
            selected.AddRange(positiveExternal.Count > 0 ? positiveExternal : externalSourceTools.Take(InlineExternalPackLimit));
        }

        foreach (var opTool in openAppOperationTools.Take(12))
        {
            if (!selected.Contains(opTool))
            {
                selected.Add(opTool);
            }
        }

        if (internalOsTools.Length <= InlineOsToolLimit || !hasMetaDiscovery)
        {
            foreach (var tool in internalOsTools)
            {
                if (!selected.Contains(tool)) { selected.Add(tool); }
            }
        }
        else
        {
            var positiveMatches = RankLexically(internalOsTools, inputText, RoutedOsTopK, requirePositiveScore: true);
            if (positiveMatches.Count > 0)
            {
                // English / matching lexical query: keep tight top-K + essential read/discovery tools without dragging unrequested write tools.
                foreach (var tool in positiveMatches)
                {
                    if (!selected.Contains(tool)) { selected.Add(tool); }
                }
            }
            else
            {
                // Non-English / Cyrillic / CJK / zero-lexical-match query: pin Tier 0 language-agnostic core tools
                // instead of falling back to an alphabetical 0-score slice!
                foreach (var core in internalOsTools)
                {
                    if (Tier0CorePinnedToolNames.Contains(core.Name) && !selected.Contains(core))
                    {
                        selected.Add(core);
                    }
                }

                if (selected.Count == externalSourceTools.Length + Math.Min(12, openAppOperationTools.Length))
                {
                    foreach (var tool in internalOsTools.Take(RoutedOsTopK))
                    {
                        if (!selected.Contains(tool)) { selected.Add(tool); }
                    }
                }
            }
        }

        return Boosted(selected, routableTools, preferredContracts, fastPath, preferredToolNames);
    }

    public static AIFunction CreateToolsSearchFunction(
        List<AIFunction> routableTools,
        List<AITool> activeTools,
        ChatOptions turnOptions)
        => AIFunctionFactory.Create(
            ([Description("English keywords matching tool names or descriptions (e.g. 'contact count crm', 'file write', 'linear issue'). Always translate non-English intents to English keywords.")] string query) =>
            {
                var matches = RankLexically(routableTools, query, k: 12, requirePositiveScore: true);
                var activeNames = activeTools.OfType<AIFunction>().Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
                var widened = false;
                foreach (var match in matches)
                {
                    if (activeNames.Add(match.Name))
                    {
                        activeTools.Add(match);
                        widened = true;
                    }
                }

                if (widened)
                {
                    SyncTools(activeTools, turnOptions, FunctionInvokingChatClient.CurrentContext?.Options);
                }

                return matches.Select(static m => new { name = m.Name, description = m.Description }).ToArray();
            },
            ToolsSearchName,
            "Search all available MCP and OS tools by English keywords and enable matching tools immediately for this turn.");

    public static AIFunction CreateActivateArtCraftStudioFunction(
        NeuronSurface restrictedSurface,
        EdgeAuthority? edge,
        string conversation,
        List<AIFunction> routableTools,
        List<AIFunction> allTools,
        List<AITool> activeTools,
        List<AITool> additionalTools,
        ChatOptions turnOptions,
        ILogger? logger = null)
        => AIFunctionFactory.Create(
            async (
                [Description("ArtCraft studio identifier (e.g. 'figcraft', 'vectorcraft', 'photocraft', 'filmcraft', 'effectcraft', 'designcraft', 'cadcraft', 'materialcraft', 'texturecraft', 'soundcraft', 'deckcraft', 'pdfcraft', 'wordcraft', 'gridcraft', 'lightcraft').")] string studio,
                [Description("Optional English keyword filter to narrow large studios like lightcraft or pdfcraft (e.g. 'export svg', 'create node', 'crop'). Leave empty for normal studios like figcraft or vectorcraft.")] string? filter = null,
                CancellationToken ct = default) =>
            {
                var studioId = IntoChat.OS.Modules.ArtCraft.StudioId.Parse(studio);
                var brainId = DigitalBrain.Brains.BrainKey.BrainOf(conversation);
                var studioKey = string.IsNullOrWhiteSpace(brainId) ? "artcraft" : $"{brainId}/artcraft";
                var openArgs = JsonSerializer.Serialize(new ArtCraftOpenStudioArgs(studioId.Value), AiModulePascalJsonContext.Default.ArtCraftOpenStudioArgs);

                await AgentTools.Marked(edge, conversation, async () =>
                {
                    var result = await restrictedSurface.Call(
                        typeof(IntoChat.OS.Modules.ArtCraft.IArtCraftStudio).FullName!,
                        studioKey,
                        nameof(IntoChat.OS.Modules.ArtCraft.IArtCraftStudio.Open),
                        openArgs,
                        ct).ConfigureAwait(false);
                    return result is { } el ? CreateBoxedElement(el) : string.Empty;
                }).ConfigureAwait(false);

                var mcpConnectionKey = $"{brainId}/connection/mcp/{studioId.Value}";
                var loaded = await ToolSourceTools.ForKeys(restrictedSurface, [mcpConnectionKey], edge, conversation, ct, logger).ConfigureAwait(false);
                if (loaded.Count == 0)
                {
                    loaded = await LoadDirectStudioToolsAsync(restrictedSurface, edge, conversation, studioKey, studioId.Value, filter, ct, logger).ConfigureAwait(false);
                }

                var selected = loaded.Count <= MaxActivatedStudioTools
                    ? loaded
                    : string.IsNullOrWhiteSpace(filter)
                        ? loaded.Take(MaxActivatedStudioTools).ToArray()
                        : RankLexically(loaded, filter, MaxActivatedStudioTools);

                var allNames = allTools.Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
                var activeNames = activeTools.OfType<AIFunction>().Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
                var widened = false;
                foreach (var fn in selected)
                {
                    if (allNames.Add(fn.Name))
                    {
                        routableTools.Add(fn);
                        allTools.Add(fn);
                        additionalTools.Add(fn);
                    }

                    if (activeNames.Add(fn.Name))
                    {
                        activeTools.Add(fn);
                        widened = true;
                    }
                }

                if (widened)
                {
                    SyncTools(activeTools, turnOptions, FunctionInvokingChatClient.CurrentContext?.Options);
                }

                return new
                {
                    studio = studioId.Value,
                    title = studioId.Descriptor.Title,
                    webUrl = studioId.Descriptor.StaticWebPath,
                    totalStudioTools = loaded.Count,
                    activatedCount = selected.Count,
                    activatedTools = selected.Select(static f => new { name = f.Name, description = f.Description }).ToArray(),
                };
            },
            ActivateArtCraftStudioName,
            "Connect an ArtCraft creative studio (such as figcraft for UI/Flutter design, vectorcraft for SVG icons, photocraft, effectcraft, etc.) and immediately enable its full native MCP tools with typed JSON schemas in this turn.");

    public static IReadOnlyList<AIFunction> RankLexically(
        IReadOnlyList<AIFunction> pool,
        string? query,
        int k = 8,
        bool requirePositiveScore = false)
    {
        if (k <= 0 || pool.Count == 0)
        {
            return [];
        }

        if (!requirePositiveScore && pool.Count <= 2 * k)
        {
            return pool;
        }

        var terms = ExtractTerms(query);
        var scored = pool
            .Select(tool => (Tool: tool, Score: ScoreTool(tool, terms)))
            .Where(entry => !requirePositiveScore || entry.Score > 0)
            .OrderByDescending(static entry => entry.Score)
            .ThenBy(static entry => entry.Tool.Name, StringComparer.Ordinal)
            .Take(k)
            .Select(static entry => entry.Tool)
            .ToArray();

        return scored;
    }

    public static IReadOnlyList<AIFunction> Boosted(
        IReadOnlyList<AIFunction> routed,
        IReadOnlyList<AIFunction> pool,
        string[]? preferredContracts,
        SystemOneHint? fastPath,
        string[]? preferredToolNames = null)
    {
        if ((preferredContracts is not { Length: > 0 })
            && (preferredToolNames is not { Length: > 0 })
            && fastPath is null)
        {
            return routed;
        }

        var preferred = new HashSet<string>(preferredContracts ?? [], StringComparer.Ordinal);
        var result = new List<AIFunction>(routed.Count + 10);
        if (fastPath is not null && pool.FirstOrDefault(tool => string.Equals(tool.Name, fastPath.Tool, StringComparison.Ordinal)) is { } hinted)
        {
            result.Add(hinted);
        }

        if (preferredToolNames is { Length: > 0 })
        {
            foreach (var toolName in preferredToolNames.Take(6))
            {
                if (pool.FirstOrDefault(t => string.Equals(t.Name, toolName, StringComparison.Ordinal)) is { } resonantTool
                    && !result.Contains(resonantTool))
                {
                    result.Add(resonantTool);
                }
            }
        }

        foreach (var tool in routed)
        {
            if (!result.Contains(tool)) { result.Add(tool); }
        }

        var added = 0;
        foreach (var tool in pool)
        {
            if (added >= 8) { break; }
            if (tool is ContractTool contract && preferred.Contains(contract.Schema.Contract) && !result.Contains(tool))
            {
                result.Add(tool);
                added++;
            }
        }

        return result;
    }

    public static bool IsWebSearchTool(AIFunction tool)
        => tool is ContractTool contractTool
           && string.Equals(contractTool.Schema.Contract, typeof(IWebSearch).FullName, StringComparison.Ordinal)
           && string.Equals(contractTool.Schema.Method, nameof(IWebSearch.Search), StringComparison.Ordinal);

    public static void WidenFromNeuronsSearch(
        object? result,
        string serialized,
        IReadOnlyList<AIFunction> routableTools,
        List<AITool> activeTools,
        ChatOptions turnOptions,
        ChatOptions? contextOptions = null,
        ILogger? logger = null)
    {
        var hitContracts = ExtractSearchHitContracts(result, serialized, logger);
        if (hitContracts.Count == 0) { return; }

        var activeNames = activeTools.OfType<AIFunction>().Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
        var widened = false;
        foreach (var candidate in routableTools)
        {
            var contract = candidate switch
            {
                ContractTool contractTool => contractTool.Schema.Contract,
                ToolSourceTools.ToolSourceFunction sourceTool => sourceTool.ContractName,
                _ => null,
            };
            if (contract is not null && hitContracts.Contains(contract) && activeNames.Add(candidate.Name))
            {
                activeTools.Add(candidate);
                widened = true;
            }
        }

        if (widened)
        {
            SyncTools(activeTools, turnOptions, contextOptions);
        }
    }

    public static void WidenOperationsForLaunchedApp(
        string launchedAppId,
        EdgeAuthority? edge,
        INeuronProxies proxies,
        string conversation,
        List<AIFunction> routableTools,
        List<AIFunction> allTools,
        List<AITool> activeTools,
        List<AITool> additionalTools,
        ChatOptions turnOptions,
        ChatOptions? contextOptions = null,
        ILogger? logger = null)
    {
        var launchedOps = AgentTools.Operations(edge, proxies, conversation, [launchedAppId], logger);
        if (launchedOps.Count == 0) { return; }

        var allNames = allTools.Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
        var activeNames = activeTools.OfType<AIFunction>().Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
        var widened = false;
        foreach (var op in launchedOps)
        {
            if (allNames.Add(op.Name))
            {
                routableTools.Add(op);
                allTools.Add(op);
                additionalTools.Add(op);
            }

            if (activeNames.Add(op.Name))
            {
                activeTools.Add(op);
                widened = true;
            }
        }

        if (widened)
        {
            SyncTools(activeTools, turnOptions, contextOptions);
        }
    }

    private static object CreateBoxedElement(JsonElement element) => element;

    private static void SyncTools(List<AITool> activeTools, ChatOptions turnOptions, ChatOptions? contextOptions)
    {
        IList<AITool> snapshot = [.. activeTools];
        turnOptions.Tools = snapshot;
        turnOptions.ToolMode = ChatToolMode.Auto;
        if (contextOptions is not null && !ReferenceEquals(contextOptions, turnOptions))
        {
            contextOptions.Tools = snapshot;
            contextOptions.ToolMode = ChatToolMode.Auto;
        }
    }

    private static string[] ExtractTerms(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) { return []; }
        return query
            .Split([' ', '\t', '\r', '\n', '_', '-', '.', ',', '?', '!', ':', ';', '/', '\\', '(', ')', '[', ']', '"', '\''],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static t => t.Length >= 2)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static int ScoreTool(AIFunction tool, string[] terms)
    {
        if (terms.Length == 0) { return 0; }
        var score = 0;
        var name = tool.Name ?? string.Empty;
        var desc = tool.Description ?? string.Empty;
        foreach (var term in terms)
        {
            if (name.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                score += 4;
            }
            if (desc.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                score += 2;
            }
            if (term.Length >= 4)
            {
                var stem = term[..^1];
                if (name.Contains(stem, StringComparison.OrdinalIgnoreCase)) { score += 2; }
                else if (desc.Contains(stem, StringComparison.OrdinalIgnoreCase)) { score += 1; }
            }
        }
        return score;
    }

    private static HashSet<string> ExtractSearchHitContracts(object? result, string serialized, ILogger? logger = null)
    {
        var log = logger ?? NullLogger.Instance;
        var contracts = new HashSet<string>(StringComparer.Ordinal);
        if (result is IEnumerable<NeuronTypeHit> hits)
        {
            foreach (var hit in hits)
            {
                if (!string.IsNullOrWhiteSpace(hit.Type.Contract)) { contracts.Add(hit.Type.Contract); }
            }
            return contracts;
        }

        if (result is JsonElement element)
        {
            CollectContractsFromJson(element, contracts);
            return contracts;
        }

        if (!string.IsNullOrWhiteSpace(serialized))
        {
            try
            {
                using var doc = JsonDocument.Parse(serialized);
                CollectContractsFromJson(doc.RootElement, contracts);
            }
            catch (JsonException error)
            {
                Warn_parsing_neurons_search_result_for_to(log, error);
            }
        }
        return contracts;
    }

    private static void CollectContractsFromJson(JsonElement root, HashSet<string> contracts)
    {
        if (root.ValueKind != JsonValueKind.Array) { return; }
        foreach (var item in root.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) { continue; }
            if ((item.TryGetProperty("type", out var typeEl) || item.TryGetProperty("Type", out typeEl))
                && typeEl.ValueKind == JsonValueKind.Object
                && (item.TryGetProperty("type", out _) || item.TryGetProperty("Type", out _))
                && (typeEl.TryGetProperty("contract", out var nested) || typeEl.TryGetProperty("Contract", out nested))
                && nested.ValueKind == JsonValueKind.String
                && nested.GetString() is { Length: > 0 } nestedName)
            {
                contracts.Add(nestedName);
            }
            else if ((item.TryGetProperty("contract", out var direct) || item.TryGetProperty("Contract", out direct))
                && direct.ValueKind == JsonValueKind.String
                && direct.GetString() is { Length: > 0 } directName)
            {
                contracts.Add(directName);
            }
        }
    }

    private static async Task<IReadOnlyList<AIFunction>> LoadDirectStudioToolsAsync(
        NeuronSurface restrictedSurface,
        EdgeAuthority? edge,
        string conversation,
        string studioKey,
        string studioApp,
        string? filter,
        CancellationToken ct,
        ILogger? logger)
    {
        var log = logger ?? NullLogger.Instance;
        var listArgs = JsonSerializer.Serialize(
            new ArtCraftListStudioToolsArgs(studioApp, string.IsNullOrWhiteSpace(filter) ? null : filter),
            AiModulePascalJsonContext.Default.ArtCraftListStudioToolsArgs);

        JsonElement? rawList = null;
        try
        {
            await AgentTools.Marked(edge, conversation, async () =>
            {
                rawList = await restrictedSurface.Call(
                    typeof(IntoChat.OS.Modules.ArtCraft.IArtCraftStudio).FullName!,
                    studioKey,
                    nameof(IntoChat.OS.Modules.ArtCraft.IArtCraftStudio.ListTools),
                    listArgs,
                    ct).ConfigureAwait(false);
                return rawList is { } el ? CreateBoxedElement(el) : string.Empty;
            }).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Warn_listing_direct_native_studio_tools_f(log, ex, studioApp);
            return [];
        }

        if (rawList is not { ValueKind: JsonValueKind.Array } arr)
        {
            return [];
        }

        var built = new List<AIFunction>();
        foreach (var entry in arr.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object) { continue; }
            var rawName = GetStr(entry, "name", "Name");
            if (string.IsNullOrWhiteSpace(rawName)) { continue; }
            var desc = GetStr(entry, "description", "Description") ?? string.Empty;
            var schemaJson = GetStr(entry, "inputSchema", "InputSchema");
            var fnName = ToolSourceTools.NameOf(studioApp, rawName);
            built.Add(new DirectArtCraftStudioFunction(
                restrictedSurface,
                edge,
                conversation,
                studioKey,
                studioApp,
                rawName,
                fnName,
                desc,
                ParseObjectSchema(schemaJson)));
        }

        return built;
    }

    private static string? GetStr(JsonElement obj, string camel, string pascal)
        => (obj.TryGetProperty(camel, out var v) || obj.TryGetProperty(pascal, out v)) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    private static JsonElement ParseObjectSchema(string? raw)
    {
        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                using var doc = JsonDocument.Parse(raw);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    return doc.RootElement.Clone();
                }
            }
            catch (JsonException)
            {
            }
        }

        using var empty = JsonDocument.Parse("""{"type":"object","properties":{}}""");
        return empty.RootElement.Clone();
    }

    private sealed partial class DirectArtCraftStudioFunction(
        NeuronSurface restrictedSurface,
        EdgeAuthority? edge,
        string conversation,
        string studioKey,
        string studioApp,
        string rawToolName,
        string functionName,
        string description,
        JsonElement jsonSchema) : AIFunction
    {
        public override string Name => functionName;

        public override string Description => description;

        public override JsonElement JsonSchema => jsonSchema;

        protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
        {
            var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (arguments is not null)
            {
                foreach (var kv in arguments)
                {
                    dict[kv.Key] = kv.Value;
                }
            }

            var argsJson = ContractTool.SerializeArguments(dict);
            var runPayload = JsonSerializer.Serialize(
                new ArtCraftRunStudioToolArgs(studioApp, rawToolName, argsJson),
                AiModulePascalJsonContext.Default.ArtCraftRunStudioToolArgs);

            return await AgentTools.Marked(edge, conversation, async () =>
            {
                var raw = await restrictedSurface.Call(
                    typeof(IntoChat.OS.Modules.ArtCraft.IArtCraftStudio).FullName!,
                    studioKey,
                    nameof(IntoChat.OS.Modules.ArtCraft.IArtCraftStudio.RunTool),
                    runPayload,
                    cancellationToken).ConfigureAwait(false);
                return raw is { } el ? CreateBoxedElement(el) : string.Empty;
            }).ConfigureAwait(false);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "parsing neurons_search result for tool widening")]
    private static partial void Warn_parsing_neurons_search_result_for_to(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "listing direct native studio tools for {studioApp}")]
    private static partial void Warn_listing_direct_native_studio_tools_f(ILogger logger, Exception exception, string studioApp);
}
