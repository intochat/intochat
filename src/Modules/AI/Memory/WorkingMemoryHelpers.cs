using System.Text;
using System.Text.RegularExpressions;
using DigitalBrain.Rules;
using IntoChat.OS.UI;

namespace IntoChat.OS.Modules.AI.Memory;

internal static partial class WorkingMemoryHelpers
{
    [GeneratedRegex(@"(?:\bsk-(?:ant-|or-|proj-|live_)[A-Za-z0-9_\-]{12,}|\bAIza[0-9A-Za-z\-_]{20,}|\bgh[pousr]_[A-Za-z0-9]{20,}|\bxox[baprs]-[A-Za-z0-9\-]{12,})", RegexOptions.CultureInvariant)]
    private static partial Regex RawSecretLiteral();

    internal static Rule NoRawSecretRule(string text)
        => IntoChat.OS.UI.Decision.Rule(
            "no_secret_values", text, static t => RawSecretLiteral().IsMatch(t),
            "Never store raw secret or API key values in working memory; reference secret or environment variable names only.");

    internal static Rule ScratchpadCapRule(WorkingMemoryScratchpad scratchpad)
        => IntoChat.OS.UI.Decision.Rule(
            "scratchpad_cap_exceeded", scratchpad, static pad => pad.CharacterCount > WorkingMemoryScratchpad.MaxCharacters,
            $"Working memory scratchpad is {scratchpad.CharacterCount} characters; consolidate or remove entries to stay within the {WorkingMemoryScratchpad.MaxCharacters}-character cap.");

    internal static int MaxSliceChars(WorkingMemorySliceKind kind) => kind switch
    {
        WorkingMemorySliceKind.Soul => WorkingMemoryNeuron.MaxSoulCharacters,
        WorkingMemorySliceKind.User => WorkingMemoryNeuron.MaxUserCharacters,
        WorkingMemorySliceKind.Project => WorkingMemoryNeuron.MaxProjectCharacters,
        _ => WorkingMemoryNeuron.MaxUserCharacters,
    };

    internal static string[] ItemsOf(WorkingMemoryScratchpad pad, WorkingMemorySection section) => section switch
    {
        WorkingMemorySection.ActiveThreads => pad.ActiveThreads,
        WorkingMemorySection.EnvironmentNotes => pad.EnvironmentNotes,
        WorkingMemorySection.PendingDecisions => pad.PendingDecisions,
        _ => pad.ActiveThreads,
    };

    internal static WorkingMemoryScratchpad WithSection(WorkingMemoryScratchpad pad, WorkingMemorySection section, string[] items) => section switch
    {
        WorkingMemorySection.ActiveThreads => pad with { ActiveThreads = items },
        WorkingMemorySection.EnvironmentNotes => pad with { EnvironmentNotes = items },
        WorkingMemorySection.PendingDecisions => pad with { PendingDecisions = items },
        _ => pad,
    };

    internal static string[] UpsertItems(string[] current, string entry, string? replaceMatching)
    {
        var list = new List<string>(current.Length + 1);
        var replaced = false;
        foreach (var existing in current)
        {
            var matchesFilter = !string.IsNullOrWhiteSpace(replaceMatching) && existing.Contains(replaceMatching.Trim(), StringComparison.OrdinalIgnoreCase);
            if (matchesFilter || string.Equals(existing, entry, StringComparison.OrdinalIgnoreCase))
            {
                if (!replaced) { list.Add(entry); replaced = true; }
                continue;
            }
            list.Add(existing);
        }

        if (!replaced) { list.Add(entry); }
        return [.. list];
    }

    internal static WorkingMemoryScratchpad Consolidate(WorkingMemoryScratchpad pad)
        => new(DeduplicateSection(pad.ActiveThreads), DeduplicateSection(pad.EnvironmentNotes), DeduplicateSection(pad.PendingDecisions));

    internal static string[] DeduplicateSection(string[] items)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>(items.Length);
        foreach (var raw in items)
        {
            var clean = CollapseSingleLine(raw);
            if (clean.Length > 0 && seen.Add(clean)) { result.Add(clean); }
        }
        return [.. result];
    }

    internal static string CollapseSingleLine(string text)
        => string.Join(' ', text.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    internal static ContextBriefSummary ToSummary(ContextBrief brief)
        => new(brief.Key, brief.Title, brief.Category, brief.Content.Length, brief.UpdatedAt);

    internal static WorkingMemoryStartupPack BuildStartupPack(WorkingMemoryState state)
    {
        var soul = state.Slices.FirstOrDefault(s => s.Kind == WorkingMemorySliceKind.Soul)?.Content ?? string.Empty;
        var user = state.Slices.FirstOrDefault(s => s.Kind == WorkingMemorySliceKind.User)?.Content ?? string.Empty;
        var project = state.Slices.FirstOrDefault(s => s.Kind == WorkingMemorySliceKind.Project)?.Content;
        var activePad = state.FrozenScratchpad ?? state.LiveScratchpad;
        var briefs = state.Briefs.OrderBy(b => b.Key, StringComparer.OrdinalIgnoreCase).Select(ToSummary).ToArray();
        var prompt = FormatStartupPrompt(soul, user, project, activePad, briefs);

        return new WorkingMemoryStartupPack
        {
            Revision = state.Revision,
            Soul = soul,
            User = user,
            Project = string.IsNullOrWhiteSpace(project) ? null : project,
            Scratchpad = activePad,
            AvailableBriefs = briefs,
            FormattedPrompt = prompt,
            FrozenSessionId = state.FrozenSessionId,
        };
    }

    private static string FormatStartupPrompt(string soul, string user, string? project, WorkingMemoryScratchpad activePad, ContextBriefSummary[] briefs)
    {
        var sb = new StringBuilder();
        AppendSliceBlock(sb, "[SOUL]", soul);
        AppendSliceBlock(sb, "[USER]", user);
        AppendSliceBlock(sb, "[PROJECT]", project);
        if (!activePad.IsEmpty) { sb.AppendLine(activePad.FormatMarkdown()).AppendLine(); }
        if (briefs.Length > 0)
        {
            sb.AppendLine("[Lazy Context Briefs — call IWorkingMemory.GetBrief(key) on demand]");
            foreach (var b in briefs) { sb.Append("- ").Append(b.Key).Append(" (").Append(b.Category).Append(", ").Append(b.CharacterCount).Append(" chars): ").AppendLine(b.Title); }
        }
        return sb.ToString().TrimEnd();
    }

    private static void AppendSliceBlock(StringBuilder sb, string header, string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) { return; }
        sb.AppendLine(header).AppendLine(content).AppendLine();
    }
}
