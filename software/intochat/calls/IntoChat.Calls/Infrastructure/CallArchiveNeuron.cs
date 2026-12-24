using IntoChat.UI;
using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;

namespace IntoChat.Modules.AI.Calls.Infrastructure;

[GenerateSerializer, Alias("calls.archive-state")]
internal sealed record CallArchiveState
{
    [Id(0)] public CallRecordDto[] Records { get; init; } = [];
    [Id(1)] public CallShareDto[] Shares { get; init; } = [];
}

internal interface ICallArchiveGrain : ICallArchive, IGrainWithStringKey
{
    [ReadOnly]
    new Task<CallShareDto[]> PendingForAsync(BrainId participant, CancellationToken ct = default);

    [ReadOnly]
    new Task<CallRecordDto?> ReadForAsync(string callId, BrainId participant, CancellationToken ct = default);

    [ReadOnly]
    new Task<CallArchiveItem[]> ListAsync(int take = 50, CancellationToken ct = default);
}

[GrainType(ICallArchive.Type)]
internal sealed class CallArchiveNeuron(
    [PersistentState("call-archive", "brain-state")] IPersistentState<CallArchiveState> state)
    : AggregateGrainBase<CallArchiveState>(state), ICallArchiveGrain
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
        if (nextShares.Length > ICallArchive.MaxShares) { nextShares = nextShares[^ICallArchive.MaxShares..]; }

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

        return Task.FromResult(State.Records.FirstOrDefault(r => string.Equals(r.CallId, callId, StringComparison.Ordinal)));
    }

    public async Task MarkDeliveredAsync(string shareId, CancellationToken ct = default)
    {
        var share = State.Shares.FirstOrDefault(s => string.Equals(s.ShareId, shareId, StringComparison.Ordinal));
        if (share is null) { return; }
        if (Caller is { } caller
            && !string.Equals(caller.Brain.Value, Id.Brain.Value, StringComparison.Ordinal)
            && !string.Equals(caller.Brain.Value, share.ToBrain, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"Share '{shareId}' is not addressed to '{caller.Brain.Value}'.");
        }

        var next = State.Shares.Where(c => !string.Equals(c.ShareId, shareId, StringComparison.Ordinal)).ToArray();
        await Store(State with { Shares = next }).ConfigureAwait(true);
    }

    public Task<CallArchiveItem[]> ListAsync(int take = 50, CancellationToken ct = default)
    {
        RequireSelf();
        var count = Math.Clamp(take, 1, ICallArchive.MaxRecords);
        var items = State.Records
            .OrderByDescending(static r => r.EndedAt)
            .Take(count)
            .Select(static r => new CallArchiveItem(
                r.CallId, r.HostBrain, r.ConversationId, r.StartedAt, r.EndedAt, r.Media,
                [.. r.Participants.Select(static p => p.DisplayName)], r.Transcript.Length, r.Summary))
            .ToArray();
        return Task.FromResult(items);
    }

    public Task<CallRecordDto?> ReadAsync(string callId, CancellationToken ct = default)
    {
        RequireSelf();
        return Task.FromResult(State.Records.FirstOrDefault(r => string.Equals(r.CallId, callId, StringComparison.Ordinal)));
    }

    private static CallRecordDto[] Upsert(IReadOnlyList<CallRecordDto> existing, CallRecordDto record)
        => existing
            .Where(r => !string.Equals(r.CallId, record.CallId, StringComparison.Ordinal))
            .Append(record)
            .OrderByDescending(static r => r.EndedAt)
            .Take(ICallArchive.MaxRecords)
            .ToArray();

    private void RequireSelf()
    {
        if (Caller is { } caller && !string.Equals(caller.Brain.Value, Id.Brain.Value, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"Call archive '{Id.Brain.Value}' admits only its own brain or its module scope.");
        }
    }

    private void RequireSelfOr(BrainId participant)
    {
        if (Caller is not { } caller) { return; }
        if (string.Equals(caller.Brain.Value, Id.Brain.Value, StringComparison.Ordinal)
            || string.Equals(caller.Brain.Value, participant.Value, StringComparison.Ordinal))
        {
            return;
        }

        throw new UnauthorizedAccessException($"Call archive '{Id.Brain.Value}' is not readable by '{caller.Brain.Value}'.");
    }
}
