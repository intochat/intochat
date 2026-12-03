using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Log;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.Web;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Agents;

internal static class TurnToolWidener
{
    // Preferred contracts and a System-1 precedent raise tools into the routed set; they never remove one. The precedent's tool goes first.
    public static IReadOnlyList<AIFunction> Boosted(
        IReadOnlyList<AIFunction> routed,
        IReadOnlyList<AIFunction> pool,
        string[]? preferredContracts,
        SystemOneHint? fastPath)
    {
        if ((preferredContracts is not { Length: > 0 }) && fastPath is null) { return routed; }
        var preferred = new HashSet<string>(preferredContracts ?? [], StringComparer.Ordinal);
        var result = new List<AIFunction>(routed.Count + 8);
        if (fastPath is not null && pool.FirstOrDefault(tool => string.Equals(tool.Name, fastPath.Tool, StringComparison.Ordinal)) is { } hinted)
        {
            result.Add(hinted);
        }
        foreach (var tool in routed) { if (!result.Contains(tool)) { result.Add(tool); } }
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

    public static void WidenToolsFromSearch(
        object? result,
        string serialized,
        IReadOnlyList<AIFunction> routableTools,
        List<AITool> activeTools,
        ChatOptions options)
    {
        var hitContracts = ExtractSearchHitContracts(result, serialized);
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
            options.Tools = [.. activeTools];
            options.ToolMode = ChatToolMode.Auto;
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
        ChatOptions options)
    {
        var launchedOps = AgentTools.Operations(edge, proxies, conversation, [launchedAppId]);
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
            }

            if (activeNames.Add(op.Name))
            {
                activeTools.Add(op);
                widened = true;
            }
        }

        if (widened)
        {
            options.Tools = [.. activeTools];
            options.ToolMode = ChatToolMode.Auto;
        }
    }

    private static HashSet<string> ExtractSearchHitContracts(object? result, string serialized)
    {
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
                global::Microsoft.Extensions.Logging.Abstractions.NullLogger<AgentTurnLoop>.Instance.LogSwallowed(error, "parsing neurons_search result for tool widening");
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
                && (typeEl.TryGetProperty("contract", out var nested) || typeEl.TryGetProperty("Contract", out nested))
                && nested.ValueKind == JsonValueKind.String
                && nested.GetString() is { Length: > 0 } nestedName)
            {
                contracts.Add(nestedName);
                continue;
            }
            if ((item.TryGetProperty("contract", out var direct) || item.TryGetProperty("Contract", out direct))
                && direct.ValueKind == JsonValueKind.String
                && direct.GetString() is { Length: > 0 } directName)
            {
                contracts.Add(directName);
            }
        }
    }
}
