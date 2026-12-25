using System.ComponentModel;
using System.Text;
using Microsoft.Extensions.AI;

namespace IntoChat.Assistant;

public sealed record BeltToolEntry(
    string Name,
    string Description,
    string[] Tags,
    AITool Tool);

public sealed class CapabilityBelt
{
    public const int MaxBeltSlots = 12;
    private const int MaxPinnedSlots = 6;
    private const int MaxSearchPromotions = 4;

    private readonly List<AITool> _pinned = [];
    private readonly List<BeltToolEntry> _catalog = [];
    private readonly List<BeltToolEntry> _dynamic = [];
    private readonly List<AITool> _activeTools = [];
    private readonly List<string> _toolsCalled;

    public CapabilityBelt(
        IEnumerable<AITool> pinnedTools,
        IEnumerable<BeltToolEntry> catalog,
        IReadOnlyCollection<string>? activeSkillIds,
        IReadOnlyCollection<string>? requiredCapabilities,
        string prompt,
        List<string>? toolsCalled = null)
    {
        _toolsCalled = toolsCalled ?? [];
        _pinned.Add(AIFunctionFactory.Create(
            SearchTools,
            "tools_search",
            "Search available software contract and MCP tools by keyword and promote top matches onto the active capability belt."));

        foreach (var tool in pinnedTools)
        {
            if (_pinned.Count >= MaxPinnedSlots) { break; }
            _pinned.Add(tool);
        }

        _catalog.AddRange(catalog);
        SeedInitialDynamicSlots(activeSkillIds, requiredCapabilities, prompt);
        SyncActiveTools();
    }

    public IList<AITool> ActiveTools => _activeTools;

    public string[] ToolsCalled => [.. _toolsCalled];

    [Description("Search available software contract and MCP tools by keyword and promote top matches onto the active capability belt.")]
    public string SearchTools(
        [Description("Keywords describing the capability or tool you need.")] string query)
    {
        _toolsCalled.Add("tools_search");
        if (_catalog.Count == 0)
        {
            return "No additional tools are available in the catalog.";
        }

        var tokens = Tokenize(query);
        var matches = RankCatalog(tokens, MaxSearchPromotions);
        if (matches.Count == 0)
        {
            return $"No tools matched '{query}'.";
        }

        foreach (var entry in matches)
        {
            PromoteDynamic(entry);
        }

        SyncActiveTools();
        return FormatMatches(matches);
    }

    private void SeedInitialDynamicSlots(
        IReadOnlyCollection<string>? activeSkillIds,
        IReadOnlyCollection<string>? requiredCapabilities,
        string prompt)
    {
        var capacity = MaxBeltSlots - _pinned.Count;
        if (capacity <= 0 || _catalog.Count == 0) { return; }

        var tokens = BuildSeedTokens(activeSkillIds, requiredCapabilities, prompt);
        foreach (var entry in RankCatalog(tokens, capacity, requireMatch: false))
        {
            PromoteDynamic(entry);
        }
    }

    private void PromoteDynamic(BeltToolEntry entry)
    {
        var existingIndex = _dynamic.FindIndex(
            e => string.Equals(e.Name, entry.Name, StringComparison.OrdinalIgnoreCase));
        if (existingIndex >= 0)
        {
            var existing = _dynamic[existingIndex];
            _dynamic.RemoveAt(existingIndex);
            _dynamic.Add(existing);
            return;
        }

        var capacity = MaxBeltSlots - _pinned.Count;
        if (capacity <= 0) { return; }

        while (_dynamic.Count >= capacity)
        {
            _dynamic.RemoveAt(0);
        }

        _dynamic.Add(entry);
    }

    private void SyncActiveTools()
    {
        _activeTools.Clear();
        _activeTools.AddRange(_pinned);
        foreach (var entry in _dynamic)
        {
            _activeTools.Add(entry.Tool);
        }
    }

    private List<BeltToolEntry> RankCatalog(HashSet<string> tokens, int limit, bool requireMatch = true)
    {
        var scored = new List<(BeltToolEntry Entry, int Score, int Index)>(_catalog.Count);
        for (var i = 0; i < _catalog.Count; i++)
        {
            var entry = _catalog[i];
            var score = ScoreEntry(entry, tokens);
            if (!requireMatch || tokens.Count == 0 || score > 0)
            {
                scored.Add((entry, score, i));
            }
        }

        scored.Sort(static (a, b) =>
        {
            var cmp = b.Score.CompareTo(a.Score);
            return cmp != 0 ? cmp : a.Index.CompareTo(b.Index);
        });

        var result = new List<BeltToolEntry>(Math.Min(limit, scored.Count));
        for (var i = 0; i < scored.Count && result.Count < limit; i++)
        {
            result.Add(scored[i].Entry);
        }

        return result;
    }

    private static int ScoreEntry(BeltToolEntry entry, HashSet<string> tokens)
    {
        if (tokens.Count == 0) { return 1; }

        var score = 0;
        foreach (var token in tokens)
        {
            if (entry.Name.Contains(token, StringComparison.OrdinalIgnoreCase)) { score += 5; }
            if (entry.Description.Contains(token, StringComparison.OrdinalIgnoreCase)) { score += 2; }
            foreach (var tag in entry.Tags)
            {
                if (tag.Contains(token, StringComparison.OrdinalIgnoreCase)) { score += 3; }
            }
        }

        return score;
    }

    private static HashSet<string> BuildSeedTokens(
        IReadOnlyCollection<string>? activeSkillIds,
        IReadOnlyCollection<string>? requiredCapabilities,
        string prompt)
    {
        var tokens = Tokenize(prompt);
        AddTokens(tokens, activeSkillIds);
        AddTokens(tokens, requiredCapabilities);
        return tokens;
    }

    private static void AddTokens(HashSet<string> target, IReadOnlyCollection<string>? values)
    {
        if (values is null) { return; }
        foreach (var value in values)
        {
            foreach (var token in Tokenize(value))
            {
                target.Add(token);
            }
        }
    }

    private static HashSet<string> Tokenize(string? text)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text)) { return result; }

        foreach (var part in text.Split([' ', '\t', '\r', '\n', '.', '/', ':', '-', '_', ',', ';', '?', '!'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Length >= 2)
            {
                result.Add(part);
            }
        }

        return result;
    }

    private static string FormatMatches(List<BeltToolEntry> matches)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Promoted tools onto active belt:");
        foreach (var match in matches)
        {
            sb.Append("- ").Append(match.Name).Append(": ").AppendLine(match.Description);
        }

        return sb.ToString();
    }
}
