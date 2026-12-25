using System.Text;

namespace IntoChat.Assistant;

public sealed record ConversationTurn(string Role, string Content);

public sealed record ContextBudgetInput(
    IReadOnlyList<string>? StandingRules = null,
    IReadOnlyList<string>? LearnedPreferences = null,
    string? WorkingScratchpad = null,
    IReadOnlyList<string>? ZettelMemories = null,
    IReadOnlyList<string>? NeighborMemories = null,
    string? ResonantKnowledge = null,
    string? CapabilityAdvisory = null,
    IReadOnlyList<ConversationTurn>? ConversationTurns = null,
    string? ExistingRollingSummary = null);

public sealed record ContextAllocationReport(
    int TotalTokensUsed, int BudgetLimit, int CompactedTurnCount, int TokensSavedByCompaction)
{
    public int TokenOverflow => Math.Max(0, TotalTokensUsed - BudgetLimit);
}

public sealed record ContextAllocationResult(string? Instructions, ContextAllocationReport Report);

public sealed class ContextBudgetAllocator
{
    public const int DefaultBudgetTokens = 4096;
    private readonly int _budgetLimit;

    public ContextBudgetAllocator(int budgetLimit = DefaultBudgetTokens)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(budgetLimit, 64);
        _budgetLimit = budgetLimit;
    }

    public int BudgetLimit => _budgetLimit;

    public ContextAllocationResult Allocate(ContextBudgetInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var rulesBudget = (int)(_budgetLimit * 0.15);
        var scratchpadBudget = (int)(_budgetLimit * 0.10);
        var memoryBudget = (int)(_budgetLimit * 0.25);
        var resonanceBudget = (int)(_budgetLimit * 0.15);
        var turnsBudget = _budgetLimit - rulesBudget - scratchpadBudget - memoryBudget - resonanceBudget;

        var sections = new List<string>(5);
        AddIfNotEmpty(sections, FormatBullets("Standing Rules & Preferences:", rulesBudget,
            ("[Rule] ", input.StandingRules), ("[Preference] ", input.LearnedPreferences)));
        AddIfNotEmpty(sections, FormatSection("Working Scratchpad:", input.WorkingScratchpad, scratchpadBudget));
        AddIfNotEmpty(sections, FormatBullets("Relevant Memory:", memoryBudget,
            (string.Empty, input.ZettelMemories), ("[Related] ", input.NeighborMemories)));

        var resonanceBody = CombineParts(input.ResonantKnowledge, input.CapabilityAdvisory);
        AddIfNotEmpty(sections, FormatSection("Resonant Knowledge:", resonanceBody, resonanceBudget));

        var (turnsSection, compactedCount, tokensSaved) = FormatConversationTier(
            input.ConversationTurns, input.ExistingRollingSummary, turnsBudget);
        AddIfNotEmpty(sections, turnsSection);

        var assembled = sections.Count == 0 ? null : string.Join("\n\n", sections);
        if (assembled is not null && EstimateTokens(assembled) > _budgetLimit)
        {
            assembled = TruncateToTokenBudget(assembled, _budgetLimit);
        }

        var report = new ContextAllocationReport(EstimateTokens(assembled), _budgetLimit, compactedCount, tokensSaved);
        return new ContextAllocationResult(assembled, report);
    }

    public static int EstimateTokens(string? text)
        => string.IsNullOrEmpty(text) ? 0 : (text.Length + 3) / 4;

    private static void AddIfNotEmpty(List<string> sections, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) { sections.Add(value); }
    }

    private static string? FormatBullets(
        string header, int maxTokens, params (string Prefix, IReadOnlyList<string>? Items)[] groups)
    {
        var lines = new List<string>();
        foreach (var (prefix, items) in groups)
        {
            if (items is not { Count: > 0 }) { continue; }
            foreach (var item in items)
            {
                if (!string.IsNullOrWhiteSpace(item)) { lines.Add($"- {prefix}{item.Trim()}"); }
            }
        }

        return lines.Count == 0
            ? null
            : TruncateToTokenBudget($"{header}\n{string.Join('\n', lines)}", maxTokens);
    }

    private static string? FormatSection(string header, string? body, int maxTokens)
        => string.IsNullOrWhiteSpace(body) ? null : TruncateToTokenBudget($"{header}\n{body.Trim()}", maxTokens);

    private static (string? Section, int CompactedCount, int TokensSaved) FormatConversationTier(
        IReadOnlyList<ConversationTurn>? turns, string? existingSummary, int maxTokens)
    {
        if (turns is not { Count: > 0 })
        {
            return (FormatSection("Rolling Summary:", existingSummary, maxTokens), 0, 0);
        }

        var originalTokens = 0;
        var formatted = new string[turns.Count];
        for (var i = 0; i < turns.Count; i++)
        {
            formatted[i] = $"{turns[i].Role}: {turns[i].Content.Trim()}";
            originalTokens += EstimateTokens(formatted[i]);
        }

        var recentBudget = (int)(maxTokens * 0.70);
        var kept = new List<string>();
        var keptTokens = 0;
        var splitIndex = turns.Count;

        for (var i = turns.Count - 1; i >= 0; i--)
        {
            var turnTokens = EstimateTokens(formatted[i]);
            if (kept.Count > 0 && keptTokens + turnTokens > recentBudget) { break; }
            kept.Add(formatted[i]);
            keptTokens += turnTokens;
            splitIndex = i;
        }

        kept.Reverse();
        var sb = new StringBuilder();
        if (splitIndex > 0 || !string.IsNullOrWhiteSpace(existingSummary))
        {
            var summaryBudget = Math.Max(32, maxTokens - keptTokens - 12);
            sb.Append("Rolling Summary:\n")
                .Append(BuildRollingSummary(existingSummary, turns, splitIndex, summaryBudget))
                .Append("\n\n");
        }

        sb.Append("Recent Turns:\n").Append(string.Join('\n', kept));
        var section = TruncateToTokenBudget(sb.ToString(), maxTokens);
        var saved = splitIndex > 0 ? Math.Max(0, originalTokens - EstimateTokens(section)) : 0;
        return (section, splitIndex, saved);
    }

    private static string BuildRollingSummary(
        string? existingSummary, IReadOnlyList<ConversationTurn> turns, int compactedCount, int maxTokens)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(existingSummary)) { sb.Append(existingSummary.Trim()).Append(' '); }
        sb.Append($"[{compactedCount} earlier turns compacted] ");
        for (var i = 0; i < compactedCount; i++)
        {
            var snippet = turns[i].Content.Trim();
            if (snippet.Length > 48) { snippet = string.Concat(snippet.AsSpan(0, 45), "..."); }
            sb.Append(turns[i].Role).Append(": ").Append(snippet).Append("; ");
            if (EstimateTokens(sb.ToString()) >= maxTokens) { break; }
        }

        return TruncateToTokenBudget(sb.ToString().Trim(), maxTokens);
    }

    private static string? CombineParts(string? first, string? second)
    {
        if (string.IsNullOrWhiteSpace(first)) { return second; }
        if (string.IsNullOrWhiteSpace(second)) { return first; }
        return $"{first.Trim()}\n\nCapability Advisory:\n{second.Trim()}";
    }

    private static string TruncateToTokenBudget(string text, int maxTokens)
    {
        if (maxTokens <= 0) { return string.Empty; }
        var maxChars = maxTokens * 4;
        if (text.Length <= maxChars) { return text; }
        return maxChars <= 3 ? text[..maxChars] : string.Concat(text.AsSpan(0, maxChars - 3), "...");
    }
}
