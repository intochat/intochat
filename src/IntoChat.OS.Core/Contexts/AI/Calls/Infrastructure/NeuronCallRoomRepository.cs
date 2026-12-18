using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Conversations;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

/// <summary>
/// The only authority check on the write path: it runs before the host-brain module scope, and the
/// neuron asks the same <see cref="CallAuthority"/> when a foreign caller reaches it directly.
/// </summary>
internal sealed class NeuronCallRoomRepository(
    INeuronProxies brains,
    CallAuthority authority,
    ICallerAmbient? callers = null,
    EdgeAuthority? edge = null) : ICallRoomRepository
{
    private readonly CallAuthority _authority = authority;

    private BrainId ResolveDefaultBrain() => callers?.Current?.Brain ?? new BrainId(IntoChatOSNames.DefaultOwnerBrainId);

    private ICallRoom Proxy(BrainId hostBrain, CallId callId) => brains.Get<ICallRoom>(ICallRoom.IdOf(hostBrain, callId.Value));

    private IDisposable? EnterHostModuleIfForeign(BrainId hostBrain)
        => edge is not null && callers?.Current is { } current && current.Brain != hostBrain
            ? edge.Enter(edge.Module(ICallRoom.Type, hostBrain))
            : null;

    private Task RequireAsync(CallRoomSnapshot? snapshot, BrainId host, CallAct act, string? inviteCode, CancellationToken ct)
        => _authority.RequireAsync(snapshot, host, callers?.Current, act, inviteCode, ct);

    // The module may read the full room (invites included) only to decide access; the caller gets it back
    // filtered by ForActor. A host or caller-less call reads it unchanged.
    private async Task<CallRoomSnapshot?> ReadAsHostAsync(BrainId hostBrain, CallId callId, CancellationToken ct)
    {
        using (EnterHostModuleIfForeign(hostBrain))
        {
            return await Proxy(hostBrain, callId).GetSnapshotAsync(ct).ConfigureAwait(false);
        }
    }

    private CallRoomSnapshot? ForCaller(CallRoomSnapshot? snapshot)
        => snapshot is null ? null : CallRoomState.ForActor(snapshot, callers?.Current?.Brain.Value);

    public Task<CallRoomSnapshot?> FindAsync(CallId callId, CancellationToken ct)
        => FindAsync(ResolveDefaultBrain(), callId, ct);

    public async Task<CallRoomSnapshot?> FindAsync(BrainId hostBrain, CallId callId, CancellationToken ct)
    {
        var snapshot = await ReadAsHostAsync(hostBrain, callId, ct).ConfigureAwait(false);
        await RequireAsync(snapshot, hostBrain, CallAct.Read, inviteCode: null, ct).ConfigureAwait(false);
        return ForCaller(snapshot);
    }

    public async Task<CallRoomSnapshot?> FindByInviteCodeAsync(string inviteCode, DateTimeOffset nowUtc, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(inviteCode)) { return null; }
        var trimmed = inviteCode.Trim();

        BrainId hostBrain;
        CallId roomId;
        if (CallInviteCode.TryParse(trimmed, out var parsedHost, out var parsedRoomId) && BrainId.IsValid(parsedHost))
        {
            hostBrain = new BrainId(parsedHost);
            roomId = parsedRoomId;
        }
        else
        {
            var dot = trimmed.LastIndexOf('.');
            if (dot <= 0) { return null; }
            hostBrain = ResolveDefaultBrain();
            roomId = CallId.From(trimmed[..dot]);
        }

        using (EnterHostModuleIfForeign(hostBrain))
        {
            var proxy = Proxy(hostBrain, roomId);
            if (!await proxy.IsInviteValidAsync(trimmed, nowUtc, ct).ConfigureAwait(false)) { return null; }
            return ForCaller(await proxy.GetSnapshotAsync(ct).ConfigureAwait(false));
        }
    }

    public async Task<CallRoomSnapshot> ConfigureAsync(
        BrainId hostBrain,
        CallId callId,
        string conversationId,
        bool includeIno,
        CallMedia media,
        CancellationToken ct)
    {
        var snapshot = await ReadAsHostAsync(hostBrain, callId, ct).ConfigureAwait(false);
        var actor = await _authority.RequireAsync(snapshot, hostBrain, callers?.Current, CallAct.Configure, inviteCode: null, ct).ConfigureAwait(false);
        if (actor != CallActor.Host)
        {
            includeIno = false;
            if (snapshot is { Participants.Length: > 0 })
            {
                return ForCaller(snapshot)!;
            }
        }

        using (EnterHostModuleIfForeign(hostBrain))
        {
            var configured = await Proxy(hostBrain, callId)
                .ConfigureAsync(conversationId, includeIno, media == CallMedia.Video ? CallMediaKind.Video : CallMediaKind.Audio, ct)
                .ConfigureAwait(false);
            return ForCaller(configured)!;
        }
    }

    public async Task<(CallRoomSnapshot Room, bool WasEmpty)> JoinParticipantAsync(
        BrainId hostBrain,
        CallId callId,
        string conversationId,
        Participant participant,
        bool? includeIno,
        string? inviteCode,
        CancellationToken ct)
    {
        var snapshot = await ReadAsHostAsync(hostBrain, callId, ct).ConfigureAwait(false);
        var actor = await _authority.RequireAsync(snapshot, hostBrain, callers?.Current, CallAct.Join, inviteCode, ct).ConfigureAwait(false);
        if (actor != CallActor.Host) { includeIno = null; }

        using (EnterHostModuleIfForeign(hostBrain))
        {
            var result = await Proxy(hostBrain, callId)
                .JoinAsync(
                    conversationId,
                    participant.Id.Value,
                    participant.DisplayName,
                    participant.Kind == ParticipantKind.Human,
                    includeIno,
                    inviteCode,
                    ct)
                .ConfigureAwait(false);
            return (ForCaller(result.Snapshot)!, result.WasEmpty);
        }
    }

    public async Task LeaveParticipantAsync(BrainId hostBrain, CallId callId, ParticipantId participantId, CancellationToken ct)
    {
        var snapshot = await ReadAsHostAsync(hostBrain, callId, ct).ConfigureAwait(false);
        await _authority.RequireAsync(snapshot, hostBrain, callers?.Current, CallAct.Leave, inviteCode: null, ct).ConfigureAwait(false);

        using (EnterHostModuleIfForeign(hostBrain))
        {
            await Proxy(hostBrain, callId).LeaveAsync(participantId.Value, ct).ConfigureAwait(false);
        }
    }

    public async Task<CallRoomSnapshot> IncludeInoAsync(BrainId hostBrain, CallId callId, CancellationToken ct)
    {
        var snapshot = await ReadAsHostAsync(hostBrain, callId, ct).ConfigureAwait(false);
        await _authority.RequireAsync(snapshot, hostBrain, callers?.Current, CallAct.Summon, inviteCode: null, ct).ConfigureAwait(false);

        using (EnterHostModuleIfForeign(hostBrain))
        {
            var included = await Proxy(hostBrain, callId).IncludeInoAsync(ct).ConfigureAwait(false);
            return ForCaller(included)!;
        }
    }

    public async Task MarkAgentDispatchedAsync(BrainId hostBrain, CallId callId, bool dispatched, string? error, CancellationToken ct)
    {
        var snapshot = await ReadAsHostAsync(hostBrain, callId, ct).ConfigureAwait(false);
        await _authority.RequireAsync(snapshot, hostBrain, callers?.Current, CallAct.MarkAgentDispatched, inviteCode: null, ct).ConfigureAwait(false);

        using (EnterHostModuleIfForeign(hostBrain))
        {
            await Proxy(hostBrain, callId).MarkAgentDispatchedAsync(dispatched, error, ct).ConfigureAwait(false);
        }
    }

    public async Task<CallInvite> IssueInviteAsync(
        BrainId hostBrain,
        CallId callId,
        string conversationId,
        string code,
        DateTimeOffset expiresAtUtc,
        CancellationToken ct)
    {
        var snapshot = await ReadAsHostAsync(hostBrain, callId, ct).ConfigureAwait(false);
        await _authority.RequireAsync(snapshot, hostBrain, callers?.Current, CallAct.Invite, inviteCode: null, ct).ConfigureAwait(false);

        using (EnterHostModuleIfForeign(hostBrain))
        {
            var invite = await Proxy(hostBrain, callId)
                .IssueInviteAsync(conversationId, code, expiresAtUtc, ct)
                .ConfigureAwait(false);
            return new CallInvite(invite.Code, invite.ExpiresAtUtc);
        }
    }

    public async Task<CallTranscriptLine[]> ReadTranscriptAsync(BrainId hostBrain, CallId callId, CancellationToken ct)
    {
        var snapshot = await ReadAsHostAsync(hostBrain, callId, ct).ConfigureAwait(false);
        await _authority.RequireAsync(snapshot, hostBrain, callers?.Current, CallAct.Read, inviteCode: null, ct).ConfigureAwait(false);

        using (EnterHostModuleIfForeign(hostBrain))
        {
            return await Proxy(hostBrain, callId).ReadTranscriptAsync(0, 500, ct).ConfigureAwait(false);
        }
    }
}
