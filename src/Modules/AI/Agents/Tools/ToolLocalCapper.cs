using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

internal static class ToolLocalCapper
{
    private const int MaxPreSurfacedExternalTools = 6;

    private static readonly string[] PinnedLocalCapOrder =
    [
        AgentToolSet.ScreenComposeName,
        AgentToolSet.ToolsSearchName,
        AgentToolSet.ActivateArtCraftStudioName,
    ];

    public static void CapForLocalModel(List<AITool> activeTools, SystemOneHint? fastPath, int maxTools = ToolCatalogFilter.LocalModelMaxActiveTools)
    {
        if (maxTools <= 0 || activeTools.Count <= maxTools) { return; }
        var kept = new List<AITool>(maxTools);
        var coreLimit = Math.Min(ToolCatalogFilter.LocalModelMaxCoreTools, maxTools);
        var coreKept = 0;

        KeepPinnedAndFastPath(activeTools, kept, fastPath, maxTools, coreLimit, ref coreKept);
        var externalKept = 0;
        foreach (var tool in activeTools)
        {
            if (externalKept >= MaxPreSurfacedExternalTools || kept.Count >= maxTools) { break; }
            if (tool is ToolSourceFunction && !kept.Contains(tool))
            {
                kept.Add(tool);
                externalKept++;
            }
        }

        foreach (var tool in activeTools)
        {
            if (coreKept >= coreLimit) { break; }
            if (tool is AIFunction fn && ToolCatalogScoring.IsCoreTool(fn)) { TryKeep(kept, tool, maxTools, coreLimit, countsAsCore: true, ref coreKept); }
        }

        foreach (var tool in activeTools) { TryKeep(kept, tool, maxTools, coreLimit, countsAsCore: false, ref coreKept); }
        activeTools.Clear();
        activeTools.AddRange(kept);
    }

    public static IReadOnlyList<AIFunction> ApplyLocalCap(
        IReadOnlyList<AIFunction> tools,
        SystemOneHint? fastPath,
        string[]? preferredToolNames,
        int cap,
        HashSet<string>? matchedExternalNames = null)
    {
        var preferredSet = preferredToolNames is { Length: > 0 } ? new HashSet<string>(preferredToolNames, StringComparer.Ordinal) : null;
        var capped = new List<AIFunction>(cap);
        void TryAdd(AIFunction fn) { if (capped.Count < cap && !capped.Contains(fn)) { capped.Add(fn); } }

        if (fastPath is { Tool.Length: > 0 } hint)
        {
            foreach (var fn in tools.Where(fn => string.Equals(fn.Name, hint.Tool, StringComparison.Ordinal))) { TryAdd(fn); }
        }

        if (preferredSet is not null)
        {
            foreach (var fn in tools.Where(fn => preferredSet.Contains(fn.Name))) { TryAdd(fn); }
        }

        FillCoreAndRemaining(tools, capped, cap, matchedExternalNames, TryAdd);
        return capped;
    }

    private static void FillCoreAndRemaining(IReadOnlyList<AIFunction> tools, List<AIFunction> capped, int cap, HashSet<string>? matchedExternalNames, Action<AIFunction> tryAdd)
    {
        var coreLimit = Math.Min(ToolCatalogFilter.LocalModelMaxCoreTools, cap);
        var coreKept = 0;
        foreach (var fn in tools)
        {
            if (string.Equals(fn.Name, AgentToolSet.ScreenComposeName, StringComparison.Ordinal) && !capped.Contains(fn)) { tryAdd(fn); coreKept++; }
        }

        if (matchedExternalNames is { Count: > 0 })
        {
            var externalKept = 0;
            foreach (var fn in tools)
            {
                if (externalKept >= MaxPreSurfacedExternalTools || capped.Count >= cap) { break; }
                if (fn is ToolSourceFunction && matchedExternalNames.Contains(fn.Name) && !capped.Contains(fn)) { tryAdd(fn); externalKept++; }
            }
        }

        foreach (var fn in tools)
        {
            if (coreKept >= coreLimit) { break; }
            if (ToolCatalogScoring.IsTierZeroCoreTool(fn) && !capped.Contains(fn)) { tryAdd(fn); coreKept++; }
        }

        foreach (var fn in tools) { tryAdd(fn); }
    }

    private static void KeepPinnedAndFastPath(List<AITool> activeTools, List<AITool> kept, SystemOneHint? fastPath, int maxTools, int coreLimit, ref int coreKept)
    {
        foreach (var pinnedName in PinnedLocalCapOrder)
        {
            foreach (var tool in activeTools)
            {
                if (tool is AIFunction fn && string.Equals(fn.Name, pinnedName, StringComparison.Ordinal))
                {
                    TryKeep(kept, tool, maxTools, coreLimit, countsAsCore: true, ref coreKept);
                }
            }
        }

        if (fastPath is { Tool.Length: > 0 } hint)
        {
            foreach (var tool in activeTools)
            {
                if (tool is AIFunction fn && string.Equals(fn.Name, hint.Tool, StringComparison.Ordinal))
                {
                    TryKeep(kept, tool, maxTools, coreLimit, countsAsCore: false, ref coreKept);
                }
            }
        }
    }

    private static void TryKeep(List<AITool> kept, AITool tool, int maxTools, int coreLimit, bool countsAsCore, ref int coreKept)
    {
        if (kept.Count >= maxTools || kept.Contains(tool) || (countsAsCore && coreKept >= coreLimit)) { return; }
        kept.Add(tool);
        if (countsAsCore) { coreKept++; }
    }
}
