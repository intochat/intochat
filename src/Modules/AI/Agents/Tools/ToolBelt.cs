using System.Collections.Concurrent;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

/// <summary>
/// Per-conversation bounded tool belt (`Core + Graph B PPR Top-K + Sticky LRU + tools_search`).
/// Prevents 70+ raw tool schemas from overwhelming local models or inflating cloud token budgets.
/// </summary>
internal static class ToolBelt
{
    public const int DefaultMaxActiveTools = 12;
    public const int MaxStickyPerConversation = 4;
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

        var sticky = ReadSticky(conversationKey).ToHashSet(StringComparer.Ordinal);
        var preferred = preferredToolNames is { Length: > 0 }
            ? preferredToolNames.ToHashSet(StringComparer.Ordinal)
            : null;
        var kept = new List<AITool>(maxTools);

        void TryKeep(AITool candidate)
        {
            if (kept.Count < maxTools && !kept.Contains(candidate))
            {
                kept.Add(candidate);
            }
        }

        // 1. Always keep meta tool-discovery & screen compose first.
        foreach (var tool in activeTools)
        {
            if (tool is AIFunction fn && (string.Equals(fn.Name, AgentToolSet.ToolsSearchName, StringComparison.Ordinal)
                || string.Equals(fn.Name, AgentToolSet.ScreenComposeName, StringComparison.Ordinal)))
            {
                TryKeep(tool);
            }
        }

        // 2. System 1 fast-path hint + Graph B resonant preferred tools.
        if (fastPath is { Tool.Length: > 0 } hint)
        {
            foreach (var tool in activeTools)
            {
                if (tool is AIFunction fn && string.Equals(fn.Name, hint.Tool, StringComparison.Ordinal))
                {
                    TryKeep(tool);
                }
            }
        }

        if (preferred is not null)
        {
            foreach (var tool in activeTools)
            {
                if (tool is AIFunction fn && preferred.Contains(fn.Name))
                {
                    TryKeep(tool);
                }
            }
        }

        // 3. Sticky LRU tools used earlier in the same conversation.
        if (sticky.Count > 0)
        {
            foreach (var tool in activeTools)
            {
                if (tool is AIFunction fn && sticky.Contains(fn.Name))
                {
                    TryKeep(tool);
                }
            }
        }

        // 4. Tier-zero core tools, then remaining ranked tools up to maxTools.
        foreach (var tool in activeTools)
        {
            if (tool is AIFunction fn && ToolCatalogScoring.IsCoreTool(fn))
            {
                TryKeep(tool);
            }
        }

        foreach (var tool in activeTools)
        {
            TryKeep(tool);
        }

        activeTools.Clear();
        activeTools.AddRange(kept);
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
