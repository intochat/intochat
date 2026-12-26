using IntoChat.Software.Calls.Contracts;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Software.Calls.Domain;

internal enum CallAct
{
    Read,
    Join,
    Leave,
    Invite,
    Configure,
    MarkAgentDispatched,
    Summon,
}

internal enum CallActor
{
    Host,
    Participant,
    Invitee,
    Friend,
}

internal sealed class CallAuthority(IFriendCheck? roster = null, TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<CallActor> RequireAsync(
        CallRoomSnapshot? room,
        BrainId host,
        Caller? caller,
        CallAct act,
        string? inviteCode,
        CancellationToken ct)
    {
        if (caller is null || caller.Brain == host) { return CallActor.Host; }

        var account = caller.For?.Account;
        var self = MatchesRoster(room?.Participants, caller.Brain.Value, account);
        var pastAttendee = !self && MatchesRoster(room?.Attendees, caller.Brain.Value, account);

        if (act is CallAct.MarkAgentDispatched) { throw Deny(room, host, act); }
        if (act is CallAct.Summon) { return self ? CallActor.Participant : throw Deny(room, host, act); }
        if (act is CallAct.Leave) { return self || pastAttendee ? CallActor.Participant : throw Deny(room, host, act); }
        if (self && act is CallAct.Read or CallAct.Configure or CallAct.Invite or CallAct.Join) { return CallActor.Participant; }
        if (pastAttendee && act is CallAct.Read) { return CallActor.Participant; }
        if (act is CallAct.Join && IsInviteValid(room, inviteCode)) { return CallActor.Invitee; }
        if (await IsFriendAsync(host, account, caller.Brain, ct).ConfigureAwait(false)) { return CallActor.Friend; }

        throw Deny(room, host, act);
    }

    private static bool MatchesRoster(CallRoomParticipant[]? members, string callerBrain, string? account)
        => members is { Length: > 0 } && members.Any(p =>
            string.Equals(p.Id, callerBrain, StringComparison.Ordinal)
            || (!string.IsNullOrEmpty(account) && string.Equals(p.Id, account, StringComparison.Ordinal)));

    private bool IsInviteValid(CallRoomSnapshot? room, string? code)
        => room is not null
            && !string.IsNullOrWhiteSpace(code)
            && room.Invites.Any(i => string.Equals(i.Code, code.Trim(), StringComparison.Ordinal)
                && i.ExpiresAtUtc > _clock.GetUtcNow());

    private async Task<bool> IsFriendAsync(BrainId host, string? account, BrainId callerBrain, CancellationToken ct)
    {
        if (roster is null) { return false; }
        if (!string.IsNullOrWhiteSpace(account) && await roster.IsFriend(host, account, ct).ConfigureAwait(false))
        {
            return true;
        }

        return !string.Equals(callerBrain.Value, account, StringComparison.Ordinal)
            && await roster.IsFriend(host, callerBrain.Value, ct).ConfigureAwait(false);
    }

    private static UnauthorizedAccessException Deny(CallRoomSnapshot? room, BrainId host, CallAct act)
        => new($"{act} denied on call '{room?.RoomId ?? host.Value}' for this caller.");
}
