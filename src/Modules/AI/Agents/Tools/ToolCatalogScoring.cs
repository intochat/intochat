using System.Collections.Frozen;
using IntoChat.OS.Modules.Flutter.Screens;
using IntoChat.OS.Modules.Web;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

internal static class ToolCatalogScoring
{
    private static readonly FrozenSet<string> HiddenContractNames = new[]
    {
        typeof(IScreenDirectory).FullName!,
        typeof(IDynamicScreen).FullName!,
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly char[] TermSeparators =
        [' ', '\t', '\r', '\n', '_', '-', '.', ',', '?', '!', ':', ';', '/', '\\', '(', ')', '[', ']', '"', '\''];

    public static IReadOnlyList<AIFunction> RankLexically(IReadOnlyList<AIFunction> pool, string? query, int k = 8, bool requirePositiveScore = false)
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
        return pool
            .Select(tool => (Tool: tool, Score: ScoreTool(tool, terms)))
            .Where(entry => !requirePositiveScore || entry.Score > 0)
            .OrderByDescending(static entry => entry.Score)
            .ThenBy(static entry => entry.Tool.Name, StringComparer.Ordinal)
            .Take(k)
            .Select(static entry => entry.Tool)
            .ToArray();
    }

    private static readonly FrozenSet<string> TierZeroToolNames = new[]
    {
        "ai_brain_memory_search_memory",
        "ai_brain_memory_read_memory_detail",
        "ai_brain_memory_remember_fact_or_rule",
        "ai_brain_memory_person_brief",
        "files_read",
        "files_find",
        "files_open",
        "files_write",
        "fs_read",
        "fs_write",
        "fs_edit",
        "fs_glob",
        "fs_grep",
        "os_shell_run",
        "os_shell_which",
        "tasks_list",
        "tasks_create",
        "web_search",
        "web_read",
        "ino_workbench_delegate_mission",
    }.ToFrozenSet(StringComparer.Ordinal);

    public static bool IsCoreTool(AIFunction tool)
        => (tool.AdditionalProperties is { } properties && properties.TryGetValue(AgentToolSet.CoreToolProperty, out var core) && core is true)
            || (!string.IsNullOrEmpty(tool.Name) && TierZeroToolNames.Contains(tool.Name));

    public static bool IsTierZeroCoreTool(AIFunction tool)
        => IsCoreTool(tool)
            || string.Equals(tool.Name, AgentToolSet.ToolsSearchName, StringComparison.Ordinal)
            || string.Equals(tool.Name, AgentToolSet.ActivateArtCraftStudioName, StringComparison.Ordinal);

    public static bool IsHiddenContractTool(AIFunction tool)
        => tool is ContractTool contractTool && HiddenContractNames.Contains(contractTool.Schema.Contract);

    public static bool IsWebSearchTool(AIFunction tool)
        => tool is ContractTool contractTool
            && string.Equals(contractTool.Schema.Contract, typeof(IWebSearch).FullName, StringComparison.Ordinal)
            && string.Equals(contractTool.Schema.Method, nameof(IWebSearch.Search), StringComparison.Ordinal);

    private static string[] ExtractTerms(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) { return []; }
        var raw = query.Split(TermSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in raw)
        {
            if (token.Length >= 2) { set.Add(token); }
        }
        ExpandDomainTerms(set);
        return [.. set];
    }

    private static void ExpandDomainTerms(HashSet<string> terms)
    {
        var snapshot = terms.ToArray();
        foreach (var term in snapshot)
        {
            if (IsManagedHint(term))
            {
                AddHints(terms, "managed", "inspect", "artifact", "members", "dotnet", "assembly");
            }
            if (IsBinaryHint(term))
            {
                AddHints(terms, "binary", "inspect", "artifact", "managed", "disassemble");
            }
            if (IsReverseEngineeringHint(term))
            {
                AddHints(terms, "rea", "inspect", "managed", "artifact", "members", "binary");
            }
            if (IsMemberHint(term))
            {
                AddHints(terms, "members", "types", "inspect");
            }
            if (IsAntigravityHint(term))
            {
                AddHints(terms, "antigravity", "ask", "prompt", "delegate", "agent");
            }
        }
    }

    private static bool IsAntigravityHint(string term)
        => term.Equals("antigravity", StringComparison.OrdinalIgnoreCase)
            || term.Equals("agy", StringComparison.OrdinalIgnoreCase)
            || term.Equals("neon", StringComparison.OrdinalIgnoreCase)
            || term.Equals("carbon", StringComparison.OrdinalIgnoreCase)
            || term.Equals("helium", StringComparison.OrdinalIgnoreCase)
            || term.Equals("hydrogen", StringComparison.OrdinalIgnoreCase);

    private static bool IsManagedHint(string term)
        => term.Equals("dll", StringComparison.OrdinalIgnoreCase)
            || term.Equals("winforms", StringComparison.OrdinalIgnoreCase)
            || term.Equals("wpf", StringComparison.OrdinalIgnoreCase)
            || term.Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            || term.Equals("csharp", StringComparison.OrdinalIgnoreCase)
            || (term.Length >= 4 && term.StartsWith("net", StringComparison.OrdinalIgnoreCase) && char.IsAsciiDigit(term[3]));

    private static bool IsBinaryHint(string term)
        => term.Equals("exe", StringComparison.OrdinalIgnoreCase)
            || term.Equals("binary", StringComparison.OrdinalIgnoreCase)
            || term.Equals("elf", StringComparison.OrdinalIgnoreCase)
            || term.Equals("macho", StringComparison.OrdinalIgnoreCase)
            || term.Equals("pe", StringComparison.OrdinalIgnoreCase);

    private static bool IsReverseEngineeringHint(string term)
        => term.Equals("reverse", StringComparison.OrdinalIgnoreCase)
            || term.Equals("decompile", StringComparison.OrdinalIgnoreCase)
            || term.Equals("disassemble", StringComparison.OrdinalIgnoreCase)
            || term.Equals("reversing", StringComparison.OrdinalIgnoreCase);

    private static bool IsMemberHint(string term)
        => term.Equals("component", StringComparison.OrdinalIgnoreCase)
            || term.Equals("components", StringComparison.OrdinalIgnoreCase)
            || term.Equals("control", StringComparison.OrdinalIgnoreCase)
            || term.Equals("controls", StringComparison.OrdinalIgnoreCase)
            || term.StartsWith("form", StringComparison.OrdinalIgnoreCase)
            || term.Equals("class", StringComparison.OrdinalIgnoreCase)
            || term.Equals("method", StringComparison.OrdinalIgnoreCase);

    private static void AddHints(HashSet<string> terms, params string[] hints)
    {
        foreach (var hint in hints) { terms.Add(hint); }
    }

    private static int ScoreTool(AIFunction tool, string[] terms)
    {
        if (terms.Length == 0)
        {
            return 0;
        }

        var score = 0;
        var name = tool.Name ?? string.Empty;
        var desc = tool.Description ?? string.Empty;
        foreach (var term in terms)
        {
            score += ScoreTerm(name, desc, term);
        }

        return score;
    }

    private static int ScoreTerm(string name, string desc, string term)
    {
        var score = 0;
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
            if (name.Contains(stem, StringComparison.OrdinalIgnoreCase))
            {
                score += 2;
            }
            else if (desc.Contains(stem, StringComparison.OrdinalIgnoreCase))
            {
                score += 1;
            }
        }

        return score;
    }
}
