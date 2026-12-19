using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

internal static partial class ToolSurfaceRouter
{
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
        if (hitContracts.Count == 0)
        {
            return;
        }

        var activeNames = activeTools.OfType<AIFunction>().Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
        var widened = false;
        foreach (var candidate in routableTools)
        {
            var contract = candidate switch
            {
                ContractTool contractTool => contractTool.Schema.Contract,
                ToolSourceFunction sourceTool => sourceTool.ContractName,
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
        if (launchedOps.Count > 0)
        {
            AddWidenedTools(launchedOps, routableTools, allTools, activeTools, additionalTools, turnOptions, contextOptions);
        }
    }

    internal static void AddWidenedTools(
        IReadOnlyList<AIFunction> additions,
        List<AIFunction> routableTools,
        List<AIFunction> allTools,
        List<AITool> activeTools,
        List<AITool> additionalTools,
        ChatOptions turnOptions,
        ChatOptions? contextOptions)
    {
        var allNames = allTools.Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
        var activeNames = activeTools.OfType<AIFunction>().Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
        var widened = false;
        foreach (var fn in additions)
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
            SyncTools(activeTools, turnOptions, contextOptions);
        }
    }

    internal static void SyncTools(List<AITool> activeTools, ChatOptions turnOptions, ChatOptions? contextOptions)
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

    private static HashSet<string> ExtractSearchHitContracts(object? result, string serialized, ILogger? logger)
    {
        var contracts = new HashSet<string>(StringComparer.Ordinal);
        if (result is IEnumerable<NeuronTypeHit> hits)
        {
            foreach (var hit in hits.Where(static h => !string.IsNullOrWhiteSpace(h.Type.Contract)))
            {
                contracts.Add(hit.Type.Contract);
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
                WarnParsingNeuronsSearchResult(logger ?? NullLogger.Instance, error);
            }
        }

        return contracts;
    }

    private static void CollectContractsFromJson(JsonElement root, HashSet<string> contracts)
    {
        if (root.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var item in root.EnumerateArray().Where(static i => i.ValueKind == JsonValueKind.Object))
        {
            if ((item.TryGetProperty("type", out var typeEl) || item.TryGetProperty("Type", out typeEl))
                && typeEl.ValueKind == JsonValueKind.Object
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "parsing neurons_search result for tool widening")]
    private static partial void WarnParsingNeuronsSearchResult(ILogger logger, Exception exception);
}
