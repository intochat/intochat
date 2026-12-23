using Microsoft.Extensions.AI;

namespace IntoChat.Modules.AI.Agents.Tools;

internal static class ToolBelt
{
    public const int DefaultMaxActiveTools = 12;
    public const int CloudEngineeringMaxActiveTools = 22;
    public const int MaxStickyPerConversation = 8;

    public static readonly string[] EngineeringBaselineTools =
    [
        "passenger_activate_ide",
        "passenger_workspace",
        "passenger_find_symbol",
        "passenger_usages",
        "passenger_definition",
        "passenger_outline",
        "passenger_diagnostics",
        "passenger_edit",
        "ino_workbench_read_file",
        "ino_workbench_list_worktrees",
        "ino_workbench_prepare_worktree",
        "ino_workbench_replace_in_file",
        "ino_workbench_write_file",
        "ino_workbench_run_command",
        "ino_workbench_commit_and_push_worktree",
        "ino_workbench_merge_and_cleanup_worktree",
    ];
    public static string[] ReadSticky(string? conversationKey) => [];

    public static void RecordUsed(string? conversationKey, string? toolName) { }

    public static void EnforceCap(
        List<AITool> activeTools,
        string? conversationKey,
        SystemOneHint? fastPath,
        string[]? preferredToolNames,
        int maxTools = DefaultMaxActiveTools,
        IReadOnlyDictionary<string, double>? vennScores = null)
    {
        ArgumentNullException.ThrowIfNull(activeTools);
        if (maxTools <= 0 || activeTools.Count <= maxTools)
        {
            return;
        }

        var kept = new List<AITool>(maxTools);
        var byName = IndexFunctionsByName(activeTools);

        KeepMetaTools(activeTools, kept, maxTools);
        if (fastPath is { Tool.Length: > 0 } && byName.TryGetValue(fastPath.Tool, out var hintTool))
        {
            TryKeep(hintTool, kept, maxTools);
        }

        KeepByScores(vennScores, byName, kept, maxTools);
        KeepByNames(preferredToolNames, byName, kept, maxTools);
        KeepByNames(ReadSticky(conversationKey), byName, kept, maxTools);
        KeepCoreTools(activeTools, kept, maxTools);
        KeepRemainingTools(activeTools, kept, maxTools);

        activeTools.Clear();
        activeTools.AddRange(kept);
    }

    private static Dictionary<string, AITool> IndexFunctionsByName(List<AITool> activeTools)
    {
        var map = new Dictionary<string, AITool>(activeTools.Count, StringComparer.Ordinal);
        foreach (var tool in activeTools)
        {
            if (tool is AIFunction fn && !map.ContainsKey(fn.Name))
            {
                map[fn.Name] = tool;
            }
        }

        return map;
    }

    private static void KeepMetaTools(List<AITool> activeTools, List<AITool> kept, int maxTools)
    {
        foreach (var tool in activeTools)
        {
            if (tool is AIFunction fn && (string.Equals(fn.Name, AgentToolSet.ToolsSearchName, StringComparison.Ordinal)
                || string.Equals(fn.Name, AgentToolSet.ScreenComposeName, StringComparison.Ordinal)))
            {
                TryKeep(tool, kept, maxTools);
            }
        }
    }

    private static void KeepByScores(
        IReadOnlyDictionary<string, double>? scores,
        Dictionary<string, AITool> byName,
        List<AITool> kept,
        int maxTools)
    {
        if (scores is not { Count: > 0 })
        {
            return;
        }

        foreach (var kv in scores.OrderByDescending(static x => x.Value).ThenBy(static x => x.Key, StringComparer.Ordinal))
        {
            if (kv.Value > 0d && byName.TryGetValue(kv.Key, out var tool))
            {
                TryKeep(tool, kept, maxTools);
            }
        }
    }

    private static void KeepByNames(
        string[]? names,
        Dictionary<string, AITool> byName,
        List<AITool> kept,
        int maxTools)
    {
        if (names is null)
        {
            return;
        }

        foreach (var name in names)
        {
            if (!string.IsNullOrWhiteSpace(name) && byName.TryGetValue(name, out var tool))
            {
                TryKeep(tool, kept, maxTools);
            }
        }
    }

    private static void KeepCoreTools(List<AITool> activeTools, List<AITool> kept, int maxTools)
    {
        foreach (var tool in activeTools)
        {
            if (tool is AIFunction fn && ToolCatalogScoring.IsCoreTool(fn))
            {
                TryKeep(tool, kept, maxTools);
            }
        }
    }

    private static void KeepRemainingTools(List<AITool> activeTools, List<AITool> kept, int maxTools)
    {
        foreach (var tool in activeTools)
        {
            TryKeep(tool, kept, maxTools);
        }
    }

    private static void TryKeep(AITool candidate, List<AITool> kept, int maxTools)
    {
        if (kept.Count < maxTools && !kept.Contains(candidate))
        {
            kept.Add(candidate);
        }
    }
}
