using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.State;

namespace IntoChat.OS.Modules.AI.Memory;

[ExportableState]
internal sealed record MemoryEntryNeuronState
{
    public long Revision { get; init; }
    public MemoryEntryRecord? Record { get; init; }
}

/// <summary>
/// Per-memory DDD Aggregate Root (<c>brain/ai.memory-entry/{memoryId}</c>).
/// Stores the authoritative full content (transcript, decisions, action items, participants, scope, and trust)
/// of one memory item in its own isolated Grain State Blob so idle memories occupy 0 MB of RAM.
/// </summary>
[Neuron(IMemoryEntry.Type, State = "memory-entry")]
internal sealed class MemoryEntryNeuron : Neuron<MemoryEntryNeuronState>, IMemoryEntry
{
    private const int MaxSummaryCharacters = 4_000;
    private const int MaxTranscriptUtterances = 2_000;

    public Task<MemoryEntryRecord?> Read(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        var rec = State.Record;
        return Task.FromResult(rec is null || rec.Deleted ? null : rec);
    }

    public async Task<MemoryEntryRecord> Record(MemoryEntryWrite input, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var caller = RequireSameBrain();
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(input.Title);

        var existing = State.Record;
        if (existing is { Deleted: false, Trust: MemoryTrustLevel.OwnerRule } && caller.Actor is Actor.Agent)
        {
            throw new RuleViolationException(new Rejected(
                nameof(Record),
                ["owner-only"],
                ["Only a person may overwrite a standing owner-trusted rule."]));
        }

        var now = Context.Time.GetUtcNow();
        var memoryId = IMemoryEntry.NormalizeKey(Id.Key);
        var cleanTitle = input.Title.Trim();
        var cleanSummary = NormalizeSummary(input.Summary, cleanTitle);
        var cleanScope = string.IsNullOrWhiteSpace(input.Scope) ? "owner" : input.Scope.Trim();
        var clampedImportance = Math.Clamp(input.Importance, 1, 10);

        var transcript = NormalizeTranscript(existing?.Transcript, input.Transcript);
        var participants = NormalizeDistinct(input.Participants ?? existing?.Participants);
        var decisions = NormalizeDistinct(input.Decisions ?? existing?.Decisions);
        var actionItems = NormalizeDistinct(input.ActionItems ?? existing?.ActionItems);
        var topics = NormalizeDistinct(input.Topics ?? existing?.Topics);

        var nextRecord = new MemoryEntryRecord(
            MemoryId: memoryId,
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
            Participants = participants,
            Decisions = decisions,
            ActionItems = actionItems,
            Topics = topics,
            Transcript = transcript,
            UpdatedAt = now,
            Deleted = false,
        };

        var nextState = new MemoryEntryNeuronState
        {
            Revision = State.Revision + 1,
            Record = nextRecord,
        };

        await Save(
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
                Topics: nextRecord.Topics)).ConfigureAwait(true);

        return nextRecord;
    }

    public async Task<bool> Forget(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var caller = RequireSameBrain();
        var existing = State.Record;
        if (existing is null || existing.Deleted)
        {
            return false;
        }

        if (existing.Trust == MemoryTrustLevel.OwnerRule && caller.Actor is Actor.Agent)
        {
            throw new RuleViolationException(new Rejected(
                nameof(Forget),
                ["owner-only"],
                ["Only a person may delete a standing owner-trusted rule."]));
        }

        var tombstoned = existing with
        {
            Summary = string.Empty,
            Transcript = [],
            Decisions = [],
            ActionItems = [],
            Topics = [],
            Deleted = true,
            UpdatedAt = Context.Time.GetUtcNow(),
        };

        await Save(
            new MemoryEntryNeuronState
            {
                Revision = State.Revision + 1,
                Record = tombstoned,
            },
            new MemoryEntryForgotten(existing.MemoryId)).ConfigureAwait(true);

        return true;
    }

    private static string NormalizeSummary(string? summary, string fallbackTitle)
    {
        var clean = string.IsNullOrWhiteSpace(summary) ? fallbackTitle : summary.Trim();
        return clean.Length <= MaxSummaryCharacters ? clean : clean[..MaxSummaryCharacters];
    }

    private static string? NormalizeOptional(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string[] NormalizeDistinct(string[]? items)
        => items is null || items.Length == 0
            ? []
            : [.. items
                .Where(static s => !string.IsNullOrWhiteSpace(s))
                .Select(static s => s.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)];

    private static MemoryUtterance[] NormalizeTranscript(
        MemoryUtterance[]? existing,
        MemoryUtterance[]? incoming)
    {
        if (incoming is null || incoming.Length == 0)
        {
            return existing ?? [];
        }

        if (existing is null || existing.Length == 0)
        {
            return incoming.Length <= MaxTranscriptUtterances
                ? [.. incoming]
                : incoming[^MaxTranscriptUtterances..];
        }

        // Idempotent merge by TurnId when appending turn chunks into an active conversation episode grain.
        var merged = new List<MemoryUtterance>(existing.Length + incoming.Length);
        var byTurn = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in existing)
        {
            if (string.IsNullOrWhiteSpace(item.Text)) { continue; }
            var key = string.IsNullOrWhiteSpace(item.TurnId) ? $"t-{merged.Count}" : item.TurnId;
            if (byTurn.TryAdd(key, merged.Count))
            {
                merged.Add(item);
            }
        }
        foreach (var item in incoming)
        {
            if (string.IsNullOrWhiteSpace(item.Text)) { continue; }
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

        return merged.Count <= MaxTranscriptUtterances
            ? [.. merged]
            : [.. merged.Skip(merged.Count - MaxTranscriptUtterances)];
    }
}
