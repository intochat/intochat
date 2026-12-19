using System.Globalization;
using DigitalBrain;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using static IntoChat.OS.Modules.AI.Memory.SessionJournalHelpers;

namespace IntoChat.OS.Modules.AI.Memory;

[GenerateSerializer, Alias("ai.session-journal.state")]
[ExportableState]
internal sealed record SessionJournalState
{
    [Id(0)] public long Revision { get; init; }
    [Id(1)] public SessionJournalDay[] Days { get; init; } = [];
}

[Neuron(ISessionJournal.NeuronType, State = "session-journal")]
internal sealed class SessionJournalNeuron(ISecretRedactor? redactor = null)
    : Neuron<SessionJournalState>, ISessionJournal
{
    private const int MaxKeptDays = 90;

    public async Task<SessionJournalBlock> OpenSession(string? conversationId = null, string? goal = null, string? projectBrief = null, string? date = null)
    {
        var now = Context.Time.GetUtcNow();
        var targetDate = await ResolveDateAsync("OpenSession", date, now).ConfigureAwait(true);
        var trimmedConv = NormalizeOptional(conversationId);
        var maskedGoal = goal is null ? null : CollapseLine(await MaskAsync(goal).ConfigureAwait(true));
        var trimmedBrief = NormalizeOptional(projectBrief);

        var day = FindDay(State, targetDate) ?? new SessionJournalDay(targetDate, []);
        var existing = trimmedConv is not null
            ? day.Sessions.LastOrDefault(s => s.Status == SessionBlockStatus.Active && string.Equals(s.ConversationId, trimmedConv, StringComparison.Ordinal))
            : null;
        var (block, updatedSessions) = BuildOpenedSession(day, existing, targetDate, trimmedConv, maskedGoal, trimmedBrief, now);

        await SaveDayAsync(new SessionJournalDay(targetDate, updatedSessions), block).ConfigureAwait(true);
        return block;
    }

    public async Task<SessionJournalBlock> RecordMilestone(SessionMilestone milestone)
    {
        ArgumentNullException.ThrowIfNull(milestone);
        var now = Context.Time.GetUtcNow();
        var targetDate = await ResolveDateAsync("RecordMilestone", milestone.Date, now).ConfigureAwait(true);
        var trimmedConv = NormalizeOptional(milestone.ConversationId);
        var day = FindDay(State, targetDate) ?? new SessionJournalDay(targetDate, []);
        var current = ResolveTargetBlock(day, milestone.SessionNumber, trimmedConv) ?? new SessionJournalBlock
        {
            SessionNumber = day.Sessions.Length == 0 ? 1 : day.Sessions.Max(s => s.SessionNumber) + 1,
            Date = targetDate,
            Status = SessionBlockStatus.Active,
            ConversationId = trimmedConv,
            StartedAt = now,
            UpdatedAt = now,
        };

        var updatedBlock = await ApplyMilestoneAsync(current, milestone, trimmedConv, now).ConfigureAwait(true);
        await SaveDayAsync(new SessionJournalDay(targetDate, ReplaceOrAppendSession(day.Sessions, updatedBlock)), updatedBlock).ConfigureAwait(true);
        return updatedBlock;
    }

    public async Task<SessionJournalBlock> FinalizeSession(int? sessionNumber = null, string? date = null, string[]? openThreads = null)
    {
        var now = Context.Time.GetUtcNow();
        var targetDate = await ResolveDateAsync("FinalizeSession", date, now).ConfigureAwait(true);
        var day = FindDay(State, targetDate);
        await Check("FinalizeSession", IntoChat.OS.UI.Decision.Rule("session_day_exists", day, static d => d is null || d.Sessions.Length == 0, $"No session blocks exist on '{targetDate}' to finalize."));

        var target = sessionNumber is { } num ? day!.Sessions.FirstOrDefault(s => s.SessionNumber == num) : day!.Sessions.LastOrDefault(s => s.Status == SessionBlockStatus.Active) ?? day.Sessions[^1];
        await Check("FinalizeSession", IntoChat.OS.UI.Decision.Rule("session_block_exists", target, static t => t is null, $"Session #{sessionNumber} was not found on '{targetDate}'."));

        var finalThreads = openThreads is not null ? MergeItems([], await MaskItemsAsync(openThreads).ConfigureAwait(true)) : target!.OpenThreads;
        var finalized = target! with { Status = SessionBlockStatus.Finalized, OpenThreads = finalThreads, UpdatedAt = now, EndedAt = now };
        await SaveDayAsync(new SessionJournalDay(targetDate, ReplaceSession(day!.Sessions, finalized)), finalized).ConfigureAwait(true);
        return finalized;
    }

    public Task<SessionJournalDay?> ReadDay(string? date = null)
        => Task.FromResult(FindDay(State, string.IsNullOrWhiteSpace(date) ? FormatDate(Context.Time.GetUtcNow()) : date.Trim()));

    public Task<SessionReturningView> ReadReturningView(string? todayDate = null)
    {
        var today = string.IsNullOrWhiteSpace(todayDate) ? FormatDate(Context.Time.GetUtcNow()) : todayDate.Trim();
        if (FindDay(State, today) is { Sessions.Length: > 0 } todayDay)
        {
            return Task.FromResult(BuildReturningView(State.Revision, todayDay, isPriorDay: false));
        }

        var priorDay = State.Days.Where(d => d.Sessions.Length > 0 && string.CompareOrdinal(d.Date, today) < 0)
            .OrderByDescending(d => d.Date, StringComparer.Ordinal).FirstOrDefault();
        return Task.FromResult(priorDay is not null ? BuildReturningView(State.Revision, priorDay, isPriorDay: true) : new SessionReturningView { Revision = State.Revision });
    }

    public Task<string[]> ListDates()
        => Task.FromResult(State.Days.Select(d => d.Date).OrderBy(d => d, StringComparer.Ordinal).ToArray());

    internal static SessionMilestone ExtractMilestoneFromTurn(string? conversationId, string? userText, string? replyText)
        => SessionJournalHelpers.ExtractMilestoneFromTurn(conversationId, userText, replyText);

    private static (SessionJournalBlock Block, SessionJournalBlock[] Updated) BuildOpenedSession(
        SessionJournalDay day, SessionJournalBlock? existing, string targetDate, string? convId, string? goal, string? brief, DateTimeOffset now)
    {
        if (existing is not null)
        {
            var updated = existing with
            {
                Goal = !string.IsNullOrWhiteSpace(goal) && string.IsNullOrWhiteSpace(existing.Goal) ? goal : existing.Goal,
                ProjectBrief = brief ?? existing.ProjectBrief,
                UpdatedAt = now,
            };
            return (updated, ReplaceSession(day.Sessions, updated));
        }

        var block = new SessionJournalBlock
        {
            SessionNumber = day.Sessions.Length == 0 ? 1 : day.Sessions.Max(s => s.SessionNumber) + 1,
            Date = targetDate,
            Status = SessionBlockStatus.Active,
            ConversationId = convId,
            ProjectBrief = brief,
            Goal = goal ?? string.Empty,
            StartedAt = now,
            UpdatedAt = now,
        };
        return (block, [.. day.Sessions, block]);
    }

    private async Task<SessionJournalBlock> ApplyMilestoneAsync(SessionJournalBlock current, SessionMilestone milestone, string? trimmedConv, DateTimeOffset now)
    {
        var goal = string.IsNullOrWhiteSpace(current.Goal) && !string.IsNullOrWhiteSpace(milestone.Goal)
            ? CollapseLine(await MaskAsync(milestone.Goal).ConfigureAwait(true))
            : current.Goal;
        var openThreads = MergeItems(current.OpenThreads, await MaskItemsAsync(milestone.OpenThreads).ConfigureAwait(true));
        if (milestone.ResolvedThreads is { Length: > 0 } resolved)
        {
            openThreads = openThreads.Where(open => !resolved.Any(r => !string.IsNullOrWhiteSpace(r) && open.Contains(r.Trim(), StringComparison.OrdinalIgnoreCase))).ToArray();
        }

        return current with
        {
            ConversationId = trimmedConv ?? current.ConversationId,
            Goal = goal,
            ProjectBrief = NormalizeOptional(milestone.ProjectBrief) ?? current.ProjectBrief,
            Deliverables = MergeItems(current.Deliverables, await MaskItemsAsync(milestone.Deliverables).ConfigureAwait(true)),
            Decisions = MergeItems(current.Decisions, await MaskItemsAsync(milestone.Decisions).ConfigureAwait(true)),
            OpenThreads = openThreads,
            UpdatedAt = now,
        };
    }

    private async Task SaveDayAsync(SessionJournalDay updatedDay, SessionJournalBlock changedBlock)
    {
        var days = State.Days.Where(d => !string.Equals(d.Date, updatedDay.Date, StringComparison.Ordinal))
            .Append(updatedDay).OrderBy(d => d.Date, StringComparer.Ordinal).TakeLast(MaxKeptDays).ToArray();
        var next = new SessionJournalState { Revision = State.Revision + 1, Days = days };
        await Save(next, new SessionJournalUpdated(Id.FullKey(), next.Revision, updatedDay.Date, changedBlock.SessionNumber, changedBlock.Status)).ConfigureAwait(true);
    }

    private async Task<string> ResolveDateAsync(string operation, string? date, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(date)) { return FormatDate(now); }
        var trimmed = date.Trim();
        await Check(operation, IntoChat.OS.UI.Decision.Rule("valid_iso_date", trimmed,
            static d => !IsoDatePattern().IsMatch(d) || !DateOnly.TryParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
            $"Date '{trimmed}' must use YYYY-MM-DD format."));
        return trimmed;
    }

    private async Task<string> MaskAsync(string text)
        => redactor is null ? text : (await redactor.Redact(text, CancellationToken.None).ConfigureAwait(true)) ?? text;

    private async Task<string[]> MaskItemsAsync(string[]? items)
    {
        if (items is null || items.Length == 0) { return []; }
        var list = new List<string>(items.Length);
        foreach (var item in items)
        {
            if (!string.IsNullOrWhiteSpace(item)) { list.Add(CollapseLine(await MaskAsync(item).ConfigureAwait(true))); }
        }
        return [.. list];
    }
}
