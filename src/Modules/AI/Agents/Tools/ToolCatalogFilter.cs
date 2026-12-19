using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

internal static class ToolCatalogFilter
{
    public const int LocalModelMaxCoreTools = 8;
    public const int LocalModelMaxActiveTools = 12;
    private const int InlineExternalPackLimit = 24;
    private const int InlineOsToolLimit = 18;
    private const int RoutedOsTopK = 8;

    public static IReadOnlyList<AIFunction> SelectInitial(
        IReadOnlyList<AIFunction> routableTools,
        string inputText,
        SystemOneHint? fastPath,
        bool hasMetaDiscovery,
        string[]? preferredToolNames = null,
        int? maxActiveTools = null)
    {
        if (routableTools.Count == 0) { return []; }
        var visibleTools = routableTools.Where(static t => !ToolCatalogScoring.IsHiddenContractTool(t)).ToArray();
        if (visibleTools.Length == 0) { return []; }

        var selected = BuildInitialSelection(visibleTools, inputText, hasMetaDiscovery, out var matchedExternalNames);
        var boosted = Boosted(selected, visibleTools, fastPath, preferredToolNames);
        return maxActiveTools is int cap && cap > 0 && boosted.Count > cap
            ? ToolLocalCapper.ApplyLocalCap(boosted, fastPath, preferredToolNames, cap, matchedExternalNames)
            : boosted;
    }

    public static void CapForLocalModel(List<AITool> activeTools, SystemOneHint? fastPath, int maxTools = LocalModelMaxActiveTools)
        => ToolLocalCapper.CapForLocalModel(activeTools, fastPath, maxTools);

    public static IReadOnlyList<AIFunction> RankLexically(IReadOnlyList<AIFunction> pool, string? query, int k = 8, bool requirePositiveScore = false)
        => ToolCatalogScoring.RankLexically(pool, query, k, requirePositiveScore);

    public static IReadOnlyList<AIFunction> Boosted(IReadOnlyList<AIFunction> routed, IReadOnlyList<AIFunction> pool, SystemOneHint? fastPath, string[]? preferredToolNames = null)
    {
        if (preferredToolNames is not { Length: > 0 } && fastPath is null) { return routed; }
        var result = new List<AIFunction>(routed.Count + 10);
        if (fastPath is not null && pool.FirstOrDefault(tool => string.Equals(tool.Name, fastPath.Tool, StringComparison.Ordinal)) is { } hinted) { result.Add(hinted); }

        if (preferredToolNames is { Length: > 0 })
        {
            foreach (var toolName in preferredToolNames.Take(6))
            {
                if (pool.FirstOrDefault(t => string.Equals(t.Name, toolName, StringComparison.Ordinal)) is { } resonantTool && !result.Contains(resonantTool)) { result.Add(resonantTool); }
            }
        }

        foreach (var tool in routed) { if (!result.Contains(tool)) { result.Add(tool); } }
        return result;
    }

    public static bool IsWebSearchTool(AIFunction tool) => ToolCatalogScoring.IsWebSearchTool(tool);

    private static List<AIFunction> BuildInitialSelection(AIFunction[] visibleTools, string inputText, bool hasMetaDiscovery, out HashSet<string>? matchedExternalNames)
    {
        var externalSourceTools = visibleTools.Where(static t => t is ToolSourceFunction).ToArray();
        var openAppOperationTools = visibleTools.Where(static t => t is OperationTool).ToArray();
        var internalOsTools = visibleTools.Where(static t => t is not ToolSourceFunction and not OperationTool).ToArray();
        var selected = new List<AIFunction>(Math.Min(visibleTools.Length, InlineExternalPackLimit + InlineOsToolLimit + 8));

        matchedExternalNames = AddExternalTools(selected, externalSourceTools, inputText);
        foreach (var opTool in openAppOperationTools.Take(12)) { if (!selected.Contains(opTool)) { selected.Add(opTool); } }
        AddInternalOsTools(selected, internalOsTools, inputText, hasMetaDiscovery, externalSourceTools.Length + Math.Min(12, openAppOperationTools.Length));
        return selected;
    }

    private static HashSet<string>? AddExternalTools(List<AIFunction> selected, AIFunction[] externalSourceTools, string inputText)
    {
        var positive = RankLexically(externalSourceTools, inputText, InlineExternalPackLimit, requirePositiveScore: true);
        if (externalSourceTools.Length <= InlineExternalPackLimit)
        {
            selected.AddRange(positive.Count > 0 ? positive : externalSourceTools);
            foreach (var tool in externalSourceTools) { if (!selected.Contains(tool)) { selected.Add(tool); } }
        }
        else
        {
            selected.AddRange(positive.Count > 0 ? positive : externalSourceTools.Take(InlineExternalPackLimit));
        }

        return positive.Count > 0 ? positive.Take(6).Select(static t => t.Name).ToHashSet(StringComparer.Ordinal) : null;
    }

    private static void AddInternalOsTools(List<AIFunction> selected, AIFunction[] internalOsTools, string inputText, bool hasMetaDiscovery, int baseCount)
    {
        if (internalOsTools.Length <= InlineOsToolLimit || !hasMetaDiscovery)
        {
            foreach (var tool in internalOsTools) { if (!selected.Contains(tool)) { selected.Add(tool); } }
            return;
        }

        var positiveMatches = RankLexically(internalOsTools, inputText, RoutedOsTopK, requirePositiveScore: true);
        foreach (var core in internalOsTools) { if (ToolCatalogScoring.IsCoreTool(core) && !selected.Contains(core)) { selected.Add(core); } }
        var fallbackPool = positiveMatches.Count > 0 ? positiveMatches : selected.Count == baseCount ? internalOsTools.Take(RoutedOsTopK) : [];
        foreach (var tool in fallbackPool) { if (!selected.Contains(tool)) { selected.Add(tool); } }
    }
}
