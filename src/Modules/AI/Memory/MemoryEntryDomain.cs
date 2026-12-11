using DigitalBrain.Access;
using DigitalBrain.Rules;
using DigitalBrain.State;
using IntoChat.OS.UI;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Validated, normalized value object identifying one durable memory entry (<c>brain/ai.memory-entry/{memoryId}</c>).
/// </summary>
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
        if (string.IsNullOrWhiteSpace(raw))
        {
            id = default;
            return false;
        }

        id = new MemoryId(raw);
        return true;
    }

    public override string ToString() => Value;
}

/// <summary>
/// Pure functional DDD Aggregate state and command rules for one memory entry.
/// Zero Orleans, zero <see cref="IServiceProvider"/>, zero <c>Task</c>/I/O: every invariant is testable in &lt;1 ms.
/// </summary>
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

    /// <summary>
    /// Evaluates domain rules and computes the next immutable state + <see cref="MemoryEntryRecorded"/> event.
    /// </summary>
    public Decision<MemoryEntryNeuronState> DecideRecord(
        MemoryId id,
        MemoryEntryWrite input,
        Actor caller,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(input);

        var refusal = Decision.Check(
            nameof(IMemoryEntry.Record),
            Decision.Rule(
                TitleRequiredRuleCode,
                input.Title,
                static title => string.IsNullOrWhiteSpace(title),
                "Memory title is required."),
            Decision.Rule(
                OwnerOnlyRuleCode,
                (Existing: Record, Caller: caller),
                static ctx => ctx.Existing is { Deleted: false, Trust: MemoryTrustLevel.OwnerRule } && ctx.Caller is Actor.Agent,
                "Only a person may overwrite a standing owner-trusted rule."));

        if (refusal is not null)
        {
            return refusal;
        }

        var nextRecord = SynthesizeRecord(id, Record, input, now);
        var nextState = new MemoryEntryNeuronState
        {
            Revision = Revision + 1,
            Record = nextRecord,
        };

        return Decision.Accept(
            nextState,
            new MemoryEntryRecorded(
                MemoryId: nextRecord.MemoryId,
                Kind: nextRecord.Kind,
                Trust: nextRecord.Trust,
                Scope: nextRecord.Scope,
                Title: nextRecord.Title,
                Summary: nextRecord.Summary,
                Importance: nextRecord.Importance,
                OccurredAt: nextRecord.OccurredAt,
                SourceRef: nextRecord.SourceRef,
                MeetingEventRef: nextRecord.MeetingEventRef,
                RecordingFileId: nextRecord.RecordingFileId,
                ConversationId: nextRecord.ConversationId,
                Participants: nextRecord.Participants,
                Decisions: nextRecord.Decisions,
                ActionItems: nextRecord.ActionItems,
                Topics: nextRecord.Topics));
    }

    /// <summary>
    /// Evaluates owner-rule deletion guards and computes the tombstoned state + <see cref="MemoryEntryForgotten"/> event.
    /// When the entry does not exist or is already deleted, returns <c>Accepted(this)</c> with zero events (no-op).
    /// </summary>
    public Decision<MemoryEntryNeuronState> DecideForget(Actor caller, DateTimeOffset now)
    {
        if (Record is null || Record.Deleted)
        {
            return this;
        }

        var refusal = Decision.Check(
            nameof(IMemoryEntry.Forget),
            Decision.Rule(
                OwnerOnlyRuleCode,
                (Existing: Record, Caller: caller),
                static ctx => ctx.Existing.Trust == MemoryTrustLevel.OwnerRule && ctx.Caller is Actor.Agent,
                "Only a person may delete a standing owner-trusted rule."));

        if (refusal is not null)
        {
            return refusal;
        }

        var tombstoned = Record with
        {
            Summary = string.Empty,
            Transcript = [],
            Decisions = [],
            ActionItems = [],
            Topics = [],
            Deleted = true,
            UpdatedAt = now,
        };

        return Decision.Accept(
            new MemoryEntryNeuronState
            {
                Revision = Revision + 1,
                Record = tombstoned,
            },
            new MemoryEntryForgotten(Record.MemoryId));
    }

    /// <summary>
    /// Pure record builder shared by <see cref="DecideRecord"/> and standalone harnesses without per-entry grains.
    /// </summary>
    public static MemoryEntryRecord SynthesizeRecord(
        MemoryId id,
        MemoryEntryRecord? existing,
        MemoryEntryWrite input,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(input);
        var cleanTitle = input.Title.Trim();
        var cleanSummary = NormalizeSummary(input.Summary, cleanTitle);
        var cleanScope = string.IsNullOrWhiteSpace(input.Scope) ? "owner" : input.Scope.Trim();
        var clampedImportance = Math.Clamp(input.Importance, 1, 10);

        return new MemoryEntryRecord(
            MemoryId: id.Value,
            Kind: input.Kind,
            Trust: input.Trust,
            Scope: cleanScope,
            Title: cleanTitle,
            Summary: cleanSummary,
            OccurredAt: input.OccurredAt == default ? now : input.OccurredAt)
        {
            Importance = clampedImportance,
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

    internal static string? NormalizeOptional(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    internal static string[] NormalizeDistinct(string[]? items)
        => items is null || items.Length == 0
            ? []
            : [.. items
                .Where(static s => !string.IsNullOrWhiteSpace(s))
                .Select(static s => s.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)];

    internal static MemoryUtterance[] NormalizeTranscript(
        MemoryUtterance[]? existing,
        MemoryUtterance[]? incoming)
    {
        if (incoming is null || incoming.Length == 0)
        {
            return existing ?? [];
        }

        if (existing is null || existing.Length == 0)
        {
            return ClampTranscriptBounds(incoming);
        }

        var merged = new List<MemoryUtterance>(existing.Length + incoming.Length);
        var byTurn = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in existing)
        {
            if (string.IsNullOrWhiteSpace(item.Text))
            {
                continue;
            }

            var key = string.IsNullOrWhiteSpace(item.TurnId) ? $"t-{merged.Count}" : item.TurnId;
            if (byTurn.TryAdd(key, merged.Count))
            {
                merged.Add(item);
            }
        }

        foreach (var item in incoming)
        {
            if (string.IsNullOrWhiteSpace(item.Text))
            {
                continue;
            }

            var key = string.IsNullOrWhiteSpace(item.TurnId) ? $"t-{merged.Count}" : item.TurnId;
            if (byTurn.TryGetValue(key, out var idx))
            {
                merged[idx] = item;
            }
            else
            {
                byTurn[key] = merged.Count;
                merged.Add(item);
            }
        }

        return ClampTranscriptBounds(merged);
    }

    private static MemoryUtterance[] ClampTranscriptBounds(IReadOnlyList<MemoryUtterance> items)
    {
        var start = Math.Max(0, items.Count - MaxTranscriptUtterances);
        var chars = 0;
        var keepFrom = items.Count;
        for (var i = items.Count - 1; i >= start; i--)
        {
            var len = items[i].Text?.Length ?? 0;
            if (keepFrom < items.Count && chars + len > MaxTranscriptCharacters) { break; }
            chars += len;
            keepFrom = i;
        }
        return [.. items.Skip(keepFrom)];
    }
}
