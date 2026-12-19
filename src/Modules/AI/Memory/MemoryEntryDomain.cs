using DigitalBrain.Access;
using DigitalBrain.Rules;
using DigitalBrain.State;
using IntoChat.OS.UI;

namespace IntoChat.OS.Modules.AI.Memory;

public readonly record struct MemoryId
{
    public string Value { get; }

    public MemoryId(string raw)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(raw);
        Value = IMemoryEntry.NormalizeKey(raw);
    }

    public static bool TryParse(string? raw, out MemoryId id)
    {
        if (string.IsNullOrWhiteSpace(raw)) { id = default; return false; }
        id = new MemoryId(raw);
        return true;
    }

    public override string ToString() => Value;
}

[ExportableState]
internal sealed record MemoryEntryNeuronState
{
    public const int MaxSummaryCharacters = 4_000;
    public const int MaxTranscriptUtterances = 10_000;
    public const int MaxTranscriptCharacters = 80_000;
    public const string OwnerOnlyRuleCode = "owner-only";
    public const string TitleRequiredRuleCode = "memory.title-required";

    public long Revision { get; init; }
    public MemoryEntryRecord? Record { get; init; }
    public bool IsActive => Record is { Deleted: false };
    public MemoryEntryRecord? ReadActive() => Record is { Deleted: false } active ? active : null;

    public Decision<MemoryEntryNeuronState> DecideRecord(MemoryId id, MemoryEntryWrite input, Actor caller, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(input);
        var refusal = Decision.Check(nameof(IMemoryEntry.Record),
            Decision.Rule(TitleRequiredRuleCode, input.Title, static t => string.IsNullOrWhiteSpace(t), "Memory title is required."),
            Decision.Rule(OwnerOnlyRuleCode, (Existing: Record, Caller: caller),
                static ctx => ctx.Existing is { Deleted: false, Trust: MemoryTrustLevel.OwnerRule } && ctx.Caller is Actor.Agent,
                "Only a person may overwrite a standing owner-trusted rule."));
        if (refusal is not null) { return refusal; }

        var nextRecord = SynthesizeRecord(id, Record, input, now);
        return Decision.Accept(new MemoryEntryNeuronState { Revision = Revision + 1, Record = nextRecord }, ToRecordedEvent(nextRecord));
    }

    public Decision<MemoryEntryNeuronState> DecideForget(Actor caller, DateTimeOffset now)
    {
        if (Record is null || Record.Deleted) { return this; }
        var refusal = Decision.Check(nameof(IMemoryEntry.Forget),
            Decision.Rule(OwnerOnlyRuleCode, (Existing: Record, Caller: caller),
                static ctx => ctx.Existing.Trust == MemoryTrustLevel.OwnerRule && ctx.Caller is Actor.Agent,
                "Only a person may delete a standing owner-trusted rule."));
        if (refusal is not null) { return refusal; }

        var tombstoned = Record with { Summary = string.Empty, Transcript = [], Decisions = [], ActionItems = [], Topics = [], Deleted = true, UpdatedAt = now };
        return Decision.Accept(new MemoryEntryNeuronState { Revision = Revision + 1, Record = tombstoned }, new MemoryEntryForgotten(Record.MemoryId));
    }

    public static MemoryEntryRecord SynthesizeRecord(MemoryId id, MemoryEntryRecord? existing, MemoryEntryWrite input, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(input);
        var cleanTitle = input.Title.Trim();
        return new MemoryEntryRecord(id.Value, input.Kind, input.Trust, string.IsNullOrWhiteSpace(input.Scope) ? "owner" : input.Scope.Trim(),
            cleanTitle, NormalizeSummary(input.Summary, cleanTitle), input.OccurredAt == default ? now : input.OccurredAt)
        {
            Importance = Math.Clamp(input.Importance, 1, 10),
            SourceRef = NormalizeOptional(input.SourceRef) ?? existing?.SourceRef,
            MeetingEventRef = NormalizeOptional(input.MeetingEventRef) ?? existing?.MeetingEventRef,
            RecordingFileId = NormalizeOptional(input.RecordingFileId) ?? existing?.RecordingFileId,
            ConversationId = NormalizeOptional(input.ConversationId) ?? existing?.ConversationId,
            Language = NormalizeOptional(input.Language) ?? existing?.Language,
            Participants = NormalizeDistinct(input.Participants ?? existing?.Participants),
            Decisions = NormalizeDistinct(input.Decisions ?? existing?.Decisions),
            ActionItems = NormalizeDistinct(input.ActionItems ?? existing?.ActionItems),
            Topics = NormalizeDistinct(input.Topics ?? existing?.Topics),
            Transcript = NormalizeTranscript(existing?.Transcript, input.Transcript),
            UpdatedAt = now,
            Deleted = false,
        };
    }

    internal static string NormalizeSummary(string? summary, string fallbackTitle)
    {
        var clean = string.IsNullOrWhiteSpace(summary) ? fallbackTitle : summary.Trim();
        return clean.Length <= MaxSummaryCharacters ? clean : clean[..MaxSummaryCharacters];
    }

    internal static string? NormalizeOptional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    internal static string[] NormalizeDistinct(string[]? items) => items is null || items.Length == 0
        ? []
        : [.. items.Where(static s => !string.IsNullOrWhiteSpace(s)).Select(static s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)];

    internal static MemoryUtterance[] NormalizeTranscript(MemoryUtterance[]? existing, MemoryUtterance[]? incoming)
    {
        if (incoming is null || incoming.Length == 0) { return existing ?? []; }
        if (existing is null || existing.Length == 0) { return ClampTranscriptBounds(incoming); }

        var merged = new List<MemoryUtterance>(existing.Length + incoming.Length);
        var byTurn = new Dictionary<string, int>(StringComparer.Ordinal);
        AppendUtterances(existing, merged, byTurn, overwrite: false);
        AppendUtterances(incoming, merged, byTurn, overwrite: true);
        return ClampTranscriptBounds(merged);
    }

    private static void AppendUtterances(MemoryUtterance[] items, List<MemoryUtterance> merged, Dictionary<string, int> byTurn, bool overwrite)
    {
        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.Text)) { continue; }
            var key = string.IsNullOrWhiteSpace(item.TurnId) ? $"t-{merged.Count}" : item.TurnId;
            if (byTurn.TryGetValue(key, out var idx))
            {
                if (overwrite) { merged[idx] = item; }
            }
            else
            {
                byTurn[key] = merged.Count;
                merged.Add(item);
            }
        }
    }

    private static MemoryUtterance[] ClampTranscriptBounds(IReadOnlyList<MemoryUtterance> items)
    {
        var start = Math.Max(0, items.Count - MaxTranscriptUtterances);
        var (chars, keepFrom) = (0, items.Count);
        for (var i = items.Count - 1; i >= start; i--)
        {
            var len = items[i].Text?.Length ?? 0;
            if (keepFrom < items.Count && chars + len > MaxTranscriptCharacters) { break; }
            chars += len;
            keepFrom = i;
        }
        return [.. items.Skip(keepFrom)];
    }

    private static MemoryEntryRecorded ToRecordedEvent(MemoryEntryRecord r)
        => new(r.MemoryId, r.Kind, r.Trust, r.Scope, r.Title, r.Summary, r.Importance, r.OccurredAt, r.SourceRef, r.MeetingEventRef, r.RecordingFileId, r.ConversationId, r.Participants, r.Decisions, r.ActionItems, r.Topics);
}
