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

    public static bool IsCoreTool(AIFunction tool)
        => tool.AdditionalProperties is { } properties && properties.TryGetValue(AgentToolSet.CoreToolProperty, out var core) && core is true;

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
        => string.IsNullOrWhiteSpace(query)
            ? []
            : query.Split(TermSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(static t => t.Length >= 2).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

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
