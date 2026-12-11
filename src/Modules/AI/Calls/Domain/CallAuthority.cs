using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using IntoChat.OS.Modules.AI.Calls;

namespace IntoChat.OS.Modules.AI.Calls.Domain;

/// <summary>What a caller wants to do with a call room.</summary>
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

/// <summary>
/// The one answer to "may this caller do this to this call?". Both enforcement points — the repository
/// before it enters the host brain, and the neuron when a foreign caller reaches it directly — ask this
/// class, so there is one truth table and one test.
/// </summary>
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
        // A caller-less in-process call is the kernel acting on its own behalf, exactly as the neuron's
        // own host check has always treated it.
        if (caller is null) { return CallActor.Host; }
        if (caller.Brain == host) { return CallActor.Host; }

        var account = caller.For?.Account;
        var self = room is not null && room.Participants.Any(p =>
            string.Equals(p.Id, caller.Brain.Value, StringComparison.Ordinal)
            || (!string.IsNullOrEmpty(account) && string.Equals(p.Id, account, StringComparison.Ordinal)));
        var pastAttendee = !self && room?.Attendees is { Length: > 0 } attendees && attendees.Any(p =>
            string.Equals(p.Id, caller.Brain.Value, StringComparison.Ordinal)
            || (!string.IsNullOrEmpty(account) && string.Equals(p.Id, account, StringComparison.Ordinal)));

        switch (act)
        {
            // Dispatching the host's paid agent and removing someone are owner-only decisions. A
            // participant may ask for the assistant to join a room that is not answering: the host
            // brain still pays for and runs it, and the asker only turns it on for the room.
            case CallAct.MarkAgentDispatched:
                throw Deny(room, host, act);
            case CallAct.Summon:
                if (self) { return CallActor.Participant; }
                throw Deny(room, host, act);
            case CallAct.Leave:
                if (self || pastAttendee) { return CallActor.Participant; }
                throw Deny(room, host, act);
        }

        if (self && act is CallAct.Read or CallAct.Configure or CallAct.Invite or CallAct.Join)
        {
            return CallActor.Participant;
        }

        if (pastAttendee && act is CallAct.Read)
        {
            return CallActor.Participant;
        }

        if (act is CallAct.Join && IsInviteValid(room, inviteCode))
        {
            return CallActor.Invitee;
        }

        if (await IsFriendAsync(host, account, caller.Brain, ct).ConfigureAwait(false))
        {
            return CallActor.Friend;
        }

        throw Deny(room, host, act);
    }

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
