using DigitalBrain;
using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

internal sealed record CallArchiveState
{
    public CallRecordDto[] Records { get; init; } = [];
    public CallShareDto[] Shares { get; init; } = [];
}

/// <summary>
/// One brain's call archive. The host stores hosted records and the shares addressed to participants;
/// a participant imports delivered records into its own archive. The neuron trusts the caller's brain
/// (or the module scope the gateway enters) and keeps the list bounded.
/// </summary>
[Neuron(ICallArchive.Type)]
internal sealed class CallArchiveNeuron : Neuron<CallArchiveState>, ICallArchive
{
    public async Task SaveHostedAsync(CallRecordDto record, CallShareDto[] shares, CancellationToken ct = default)
    {
        RequireSelf();
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(shares);

        var records = Upsert(State.Records, record);
        var nextShares = State.Shares
            .Where(existing => !shares.Any(s => string.Equals(s.ShareId, existing.ShareId, StringComparison.Ordinal)))
            .Concat(shares)
            .ToArray();
        if (nextShares.Length > ICallArchive.MaxShares)
        {
            nextShares = nextShares[^ICallArchive.MaxShares..];
        }

        await Store(State with { Records = records, Shares = nextShares }).ConfigureAwait(true);
    }

    public async Task ImportAsync(CallRecordDto record, CancellationToken ct = default)
    {
        RequireSelf();
        ArgumentNullException.ThrowIfNull(record);
        await Store(State with { Records = Upsert(State.Records, record) }).ConfigureAwait(true);
    }

    public Task<CallShareDto[]> PendingForAsync(BrainId participant, CancellationToken ct = default)
    {
        RequireSelfOr(participant);
        var pending = State.Shares
            .Where(share => string.Equals(share.ToBrain, participant.Value, StringComparison.Ordinal))
            .OrderBy(static share => share.CreatedAt)
            .ToArray();
        return Task.FromResult(pending);
    }

    public Task<CallRecordDto?> ReadForAsync(string callId, BrainId participant, CancellationToken ct = default)
    {
        RequireSelfOr(participant);
        var shared = State.Shares.Any(share =>
            string.Equals(share.CallId, callId, StringComparison.Ordinal)
            && string.Equals(share.ToBrain, participant.Value, StringComparison.Ordinal));
        if (!shared) { return Task.FromResult<CallRecordDto?>(null); }

        var record = State.Records.FirstOrDefault(r => string.Equals(r.CallId, callId, StringComparison.Ordinal));
        return Task.FromResult(record);
    }

    public async Task MarkDeliveredAsync(string shareId, CancellationToken ct = default)
    {
        var share = State.Shares.FirstOrDefault(s => string.Equals(s.ShareId, shareId, StringComparison.Ordinal));
        if (share is null) { return; }
        if (Context.Caller is { } caller
            && !string.Equals(caller.Brain.Value, Id.Brain.Value, StringComparison.Ordinal)
            && !string.Equals(caller.Brain.Value, share.ToBrain, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException(
                $"Share '{shareId}' is not addressed to '{caller.Brain.Value}'.");
        }

        var next = State.Shares
            .Where(candidate => !string.Equals(candidate.ShareId, shareId, StringComparison.Ordinal))
            .ToArray();
        await Store(State with { Shares = next }).ConfigureAwait(true);
    }

    public Task<CallArchiveItem[]> ListAsync(int take = 50, CancellationToken ct = default)
    {
        RequireSelf();
        var count = Math.Clamp(take, 1, ICallArchive.MaxRecords);
        var items = State.Records
            .OrderByDescending(static record => record.EndedAt)
            .Take(count)
            .Select(static record => new CallArchiveItem(
                record.CallId,
                record.HostBrain,
                record.ConversationId,
                record.StartedAt,
                record.EndedAt,
                record.Media,
                [.. record.Participants.Select(static p => p.DisplayName)],
                record.Transcript.Length,
                record.Summary))
            .ToArray();
        return Task.FromResult(items);
    }

    public Task<CallRecordDto?> ReadAsync(string callId, CancellationToken ct = default)
    {
        RequireSelf();
        var record = State.Records.FirstOrDefault(r => string.Equals(r.CallId, callId, StringComparison.Ordinal));
        return Task.FromResult(record);
    }

    private static CallRecordDto[] Upsert(IReadOnlyList<CallRecordDto> existing, CallRecordDto record)
    {
        var records = existing
            .Where(r => !string.Equals(r.CallId, record.CallId, StringComparison.Ordinal))
            .Append(record)
            .OrderByDescending(static r => r.EndedAt)
            .Take(ICallArchive.MaxRecords)
            .ToArray();
        return records;
    }

    private void RequireSelf()
    {
        if (Context.Caller is { } caller
            && !string.Equals(caller.Brain.Value, Id.Brain.Value, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException(
                $"Call archive '{Id.Brain.Value}' admits only its own brain or its module scope.");
        }
    }

    private void RequireSelfOr(BrainId participant)
    {
        if (Context.Caller is not { } caller) { return; }
        if (string.Equals(caller.Brain.Value, Id.Brain.Value, StringComparison.Ordinal)
            || string.Equals(caller.Brain.Value, participant.Value, StringComparison.Ordinal))
        {
            return;
        }

        throw new UnauthorizedAccessException(
            $"Call archive '{Id.Brain.Value}' is not readable by '{caller.Brain.Value}'.");
    }
}
