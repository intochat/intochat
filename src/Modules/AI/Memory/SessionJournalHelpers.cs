using System.Globalization;
using System.Text.RegularExpressions;

namespace IntoChat.OS.Modules.AI.Memory;

internal static partial class SessionJournalHelpers
{
    private const int MaxItemsPerSection = 64;

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$", RegexOptions.CultureInvariant)]
    internal static partial Regex IsoDatePattern();

    internal static SessionMilestone ExtractMilestoneFromTurn(string? conversationId, string? userText, string? replyText)
    {
        var goal = !string.IsNullOrWhiteSpace(userText) && !CollapseLine(userText).StartsWith('/')
            ? Truncate(CollapseLine(userText), 180)
            : null;
        var (deliverables, decisions, openThreads) = (new List<string>(), new List<string>(), new List<string>());

        foreach (var rawLine in (replyText ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            ClassifyReplyLine(rawLine.TrimStart('-', '*', ' '), deliverables, decisions, openThreads);
        }

        return new SessionMilestone
        {
            ConversationId = conversationId,
            Goal = goal,
            Deliverables = deliverables.Count > 0 ? [.. deliverables] : null,
            Decisions = decisions.Count > 0 ? [.. decisions] : null,
            OpenThreads = openThreads.Count > 0 ? [.. openThreads] : null,
        };
    }

    internal static SessionJournalDay? FindDay(SessionJournalState state, string date)
        => state.Days.FirstOrDefault(d => string.Equals(d.Date, date, StringComparison.Ordinal));

    internal static SessionJournalBlock? ResolveTargetBlock(SessionJournalDay day, int? sessionNumber, string? conversationId)
    {
        if (sessionNumber is { } num) { return day.Sessions.FirstOrDefault(s => s.SessionNumber == num); }
        if (conversationId is not null)
        {
            var matching = day.Sessions.LastOrDefault(s => string.Equals(s.ConversationId, conversationId, StringComparison.Ordinal) && s.Status == SessionBlockStatus.Active);
            if (matching is not null) { return matching; }
            if (day.Sessions.Any(s => string.Equals(s.ConversationId, conversationId, StringComparison.Ordinal))) { return null; }
        }
        return day.Sessions.LastOrDefault(s => s.Status == SessionBlockStatus.Active);
    }

    internal static SessionJournalBlock[] ReplaceSession(SessionJournalBlock[] sessions, SessionJournalBlock updated)
        => [.. sessions.Select(s => s.SessionNumber == updated.SessionNumber ? updated : s)];

    internal static SessionJournalBlock[] ReplaceOrAppendSession(SessionJournalBlock[] sessions, SessionJournalBlock updated)
        => sessions.Any(s => s.SessionNumber == updated.SessionNumber)
            ? ReplaceSession(sessions, updated)
            : [.. sessions.OrderBy(s => s.SessionNumber), updated];

    internal static string[] MergeItems(string[] existing, string[] added)
    {
        if (added.Length == 0) { return existing; }
        var seen = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
        var merged = new List<string>(existing);
        foreach (var item in added)
        {
            if (item.Length > 0 && seen.Add(item)) { merged.Add(item); }
        }
        return [.. merged.TakeLast(MaxItemsPerSection)];
    }

    internal static SessionReturningView BuildReturningView(long revision, SessionJournalDay day, bool isPriorDay)
    {
        var ordered = day.Sessions.OrderBy(s => s.SessionNumber).ToArray();
        var activeProject = ordered.LastOrDefault(s => !string.IsNullOrWhiteSpace(s.ProjectBrief))?.ProjectBrief;
        var openThreads = ordered.SelectMany(s => s.OpenThreads).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return new SessionReturningView
        {
            Revision = revision,
            SourceDate = day.Date,
            IsPriorDay = isPriorDay,
            ActiveProjectBrief = activeProject,
            OpenThreads = openThreads,
            Sessions = ordered,
            FormattedMarkdown = $"# Daily Memory ({day.Date})\n\n{day.FormatMarkdown()}",
        };
    }

    internal static string FormatDate(DateTimeOffset utc)
        => utc.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static string? NormalizeOptional(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    internal static string CollapseLine(string text)
        => string.Join(' ', text.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private static void ClassifyReplyLine(string line, List<string> deliverables, List<string> decisions, List<string> openThreads)
    {
        if (line.Length < 6) { return; }
        if (line.StartsWith("Deliverable:", StringComparison.OrdinalIgnoreCase) || line.StartsWith("Created ", StringComparison.OrdinalIgnoreCase) || line.StartsWith("Saved ", StringComparison.OrdinalIgnoreCase))
        {
            deliverables.Add(Truncate(line, 200));
        }
        else if (line.StartsWith("Decision:", StringComparison.OrdinalIgnoreCase) || line.StartsWith("Decided ", StringComparison.OrdinalIgnoreCase))
        {
            decisions.Add(Truncate(line, 200));
        }
        else if (line.StartsWith("Open thread:", StringComparison.OrdinalIgnoreCase) || line.StartsWith("Next step:", StringComparison.OrdinalIgnoreCase) || line.StartsWith("TODO:", StringComparison.OrdinalIgnoreCase))
        {
            openThreads.Add(Truncate(line, 200));
        }
    }

    private static string Truncate(string text, int max)
        => text.Length <= max ? text : text[..(max - 3)] + "...";
}
