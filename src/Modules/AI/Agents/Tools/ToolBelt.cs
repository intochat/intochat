using System.Collections.Concurrent;
using IntoChat.OS.Modules.AI.Decisions;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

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
    private const int MaxTrackedConversations = 256;

    private static readonly ConcurrentDictionary<string, StickyEntry> StickyByConversation = new(StringComparer.Ordinal);

    private sealed class StickyEntry
    {
        public readonly Lock Sync = new();
        public readonly LinkedList<string> Names = new();
        public long LastTouchedTicks = Environment.TickCount64;
    }

    public static string[] ReadSticky(string? conversationKey)
    {
        if (string.IsNullOrWhiteSpace(conversationKey) || !StickyByConversation.TryGetValue(conversationKey, out var entry))
        {
            return [];
        }

        lock (entry.Sync)
        {
            entry.LastTouchedTicks = Environment.TickCount64;
            return [.. entry.Names];
        }
    }

    public static void RecordUsed(string? conversationKey, string? toolName)
    {
        if (string.IsNullOrWhiteSpace(conversationKey)
            || string.IsNullOrWhiteSpace(toolName)
            || string.Equals(toolName, AgentToolSet.ToolsSearchName, StringComparison.Ordinal))
        {
            return;
        }

        TrimConversationsIfNeeded();
        var entry = StickyByConversation.GetOrAdd(conversationKey, static _ => new StickyEntry());
        lock (entry.Sync)
        {
            entry.LastTouchedTicks = Environment.TickCount64;
            var existing = entry.Names.Find(toolName);
            if (existing is not null)
            {
                entry.Names.Remove(existing);
            }

            entry.Names.AddFirst(toolName);
            while (entry.Names.Count > MaxStickyPerConversation)
            {
                entry.Names.RemoveLast();
            }
        }
    }

    public static void EnforceCap(
        List<AITool> activeTools,
        string? conversationKey,
        SystemOneHint? fastPath,
        string[]? preferredToolNames,
        int maxTools = DefaultMaxActiveTools)
    {
        if (maxTools <= 0 || activeTools.Count <= maxTools)
        {
            return;
        }

        var evidence = BuildEvidenceInput(conversationKey, fastPath, preferredToolNames);
        EnforceCap(activeTools, evidence, maxTools);
    }

    public static void EnforceCap(
        List<AITool> activeTools,
        VennSelectionInput evidence,
        int maxTools = DefaultMaxActiveTools)
    {
        ArgumentNullException.ThrowIfNull(activeTools);
        ArgumentNullException.ThrowIfNull(evidence);
        if (maxTools <= 0 || activeTools.Count <= maxTools)
        {
            return;
        }

        var kept = new List<AITool>(maxTools);
        var byName = IndexFunctionsByName(activeTools);

        KeepMetaTools(activeTools, kept, maxTools);
        KeepVennRankedTools(evidence, byName, kept, maxTools);
        KeepCoreTools(activeTools, kept, maxTools);
        KeepRemainingTools(activeTools, kept, maxTools);

        activeTools.Clear();
        activeTools.AddRange(kept);
    }

    private static VennSelectionInput BuildEvidenceInput(
        string? conversationKey,
        SystemOneHint? fastPath,
        string[]? preferredToolNames)
    {
        Dictionary<string, float>? resonance = null;
        if (preferredToolNames is { Length: > 0 })
        {
            resonance = new Dictionary<string, float>(preferredToolNames.Length, StringComparer.Ordinal);
            for (var i = 0; i < preferredToolNames.Length; i++)
            {
                var name = preferredToolNames[i];
                if (!string.IsNullOrWhiteSpace(name) && !resonance.ContainsKey(name))
                {
                    resonance[name] = Math.Max(0.1f, 1.0f - (i * 0.02f));
                }
            }
        }

        Dictionary<string, double>? decision = fastPath is { Tool.Length: > 0 } hint
            ? new Dictionary<string, double>(1, StringComparer.Ordinal) { [hint.Tool] = Math.Clamp(hint.Confidence, 0.01, 1.0) }
            : null;

        var sticky = ReadSticky(conversationKey);
        HashSet<string>? context = sticky.Length > 0 ? sticky.ToHashSet(StringComparer.Ordinal) : null;
        return new VennSelectionInput(resonance, decision, context);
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

    private static void KeepVennRankedTools(
        VennSelectionInput evidence,
        Dictionary<string, AITool> byName,
        List<AITool> kept,
        int maxTools)
    {
        var ranked = VennCandidateSelector.SelectTopK(evidence, maxTools);
        foreach (var candidate in ranked)
        {
            if (byName.TryGetValue(candidate.Id, out var tool))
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

    private static void TrimConversationsIfNeeded()
    {
        if (StickyByConversation.Count < MaxTrackedConversations)
        {
            return;
        }

        var oldest = StickyByConversation
            .OrderBy(static kv => kv.Value.LastTouchedTicks)
            .Take(MaxTrackedConversations / 4)
            .Select(static kv => kv.Key)
            .ToArray();
        foreach (var key in oldest)
        {
            StickyByConversation.TryRemove(key, out _);
        }
    }
}
