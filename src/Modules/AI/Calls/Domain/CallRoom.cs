namespace IntoChat.OS.Modules.AI.Calls.Domain;

internal readonly record struct CallId(string Value)
{
    public static CallId From(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return new(value.Trim());
    }

    /// <summary>
    /// A call's own identity. A call is a session, not a conversation, so two people starting a call
    /// from the same thread get two rooms instead of sharing one media room and one agent identity.
    /// </summary>
    public static CallId Mint() => new($"call-{Guid.CreateVersion7():n}");
}

internal readonly record struct ParticipantId(string Value)
{
    public static ParticipantId From(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return new(value.Trim());
    }
}

internal enum ParticipantKind
{
    Human,
    Agent,
}

internal enum CallMedia
{
    Audio,
    Video,
}

internal enum CallState
{
    Ringing,
    Active,
    Ended,
}

internal sealed record Participant(ParticipantId Id, string DisplayName, ParticipantKind Kind);

internal sealed record CallInvite(string Code, DateTimeOffset ExpiresAtUtc);

/// <summary>
/// Encodes and parses host-brain-addressed call invite codes (<c>{hostBrain}~{roomId}.{secret}</c>).
/// </summary>
internal static class CallInviteCode
{
    public const char BrainSeparator = '~';

    public static string Format(string hostBrain, CallId roomId, string secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hostBrain);
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);
        return $"{hostBrain.Trim()}{BrainSeparator}{roomId.Value}.{secret.Trim()}";
    }

    public static bool TryParse(string? inviteCode, out string hostBrain, out CallId roomId)
    {
        hostBrain = string.Empty;
        roomId = default;
        if (string.IsNullOrWhiteSpace(inviteCode))
        {
            return false;
        }

        var trimmed = inviteCode.Trim();
        var tilde = trimmed.IndexOf(BrainSeparator, StringComparison.Ordinal);
        if (tilde <= 0)
        {
            return false;
        }

        var brainPart = trimmed[..tilde];
        var remainder = trimmed[(tilde + 1)..];
        var dot = remainder.LastIndexOf('.');
        if (dot <= 0 || dot >= remainder.Length - 1)
        {
            return false;
        }

        var roomPart = remainder[..dot];
        if (string.IsNullOrWhiteSpace(brainPart) || string.IsNullOrWhiteSpace(roomPart))
        {
            return false;
        }

        hostBrain = brainPart;
        roomId = CallId.From(roomPart);
        return true;
    }
}

/// <summary>
/// Aggregate root for a voice/video call room (both 1:1 You + Assistant and multi-party You + Friends + Assistant).
/// Pure domain model: zero WebSocket, PCM, LiveKit, or AI provider dependencies.
/// </summary>
internal sealed class CallRoom
{
    private readonly Dictionary<ParticipantId, Participant> _participants = [];
    private readonly Dictionary<ParticipantId, Participant> _attendees = [];
    private readonly Dictionary<string, CallInvite> _invites = new(StringComparer.Ordinal);

    public CallRoom(
        CallId id,
        string conversationId,
        CallMedia media = CallMedia.Audio,
        bool includeIno = true,
        string? hostBrain = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        Id = id;
        ConversationId = conversationId;
        Media = media;
        IncludeIno = includeIno;
        HostBrain = string.IsNullOrWhiteSpace(hostBrain) ? null : hostBrain.Trim();
        State = CallState.Ringing;
    }

    public CallId Id { get; }
    public string ConversationId { get; }
    public string? HostBrain { get; private set; }
    public CallMedia Media { get; private set; }
    public bool IncludeIno { get; private set; }
    public bool AgentDispatched { get; private set; }
    public string? AgentDispatchError { get; private set; }
    public CallState State { get; private set; }
    public IReadOnlyCollection<Participant> Participants => _participants.Values;
    public IReadOnlyCollection<Participant> Attendees => _attendees.Values;
    public IReadOnlyCollection<CallInvite> Invites => _invites.Values;

    public int HumanCount => _participants.Values.Count(static p => p.Kind == ParticipantKind.Human);
    public bool IsGroupCall => HumanCount >= 2;

    public void EnableVideo() => Media = CallMedia.Video;
    public void SetIncludeIno(bool includeIno) => IncludeIno = includeIno;
    public void SetHostBrain(string hostBrain)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hostBrain);
        HostBrain = hostBrain.Trim();
    }

    /// <summary>
    /// Brings the assistant into a room that was started without it: the scribe that served this room
    /// is replaced. This never resets the roster; participants stay in the call.
    /// </summary>
    public void SummonAssistant()
    {
        if (IncludeIno && AgentDispatched) { return; }
        IncludeIno = true;
        AgentDispatched = false;
        AgentDispatchError = null;
    }

    public void MarkAgentDispatched(bool dispatched, string? error = null)
    {
        AgentDispatched = dispatched;
        AgentDispatchError = error;
    }

    public CallInvite IssueInvite(string code, DateTimeOffset expiresAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        var invite = new CallInvite(code.Trim(), expiresAtUtc);
        _invites[invite.Code] = invite;
        return invite;
    }

    public bool IsInviteValid(string code, DateTimeOffset nowUtc)
    {
        if (string.IsNullOrWhiteSpace(code)) { return false; }
        if (!_invites.TryGetValue(code.Trim(), out var invite)) { return false; }
        if (invite.ExpiresAtUtc <= nowUtc)
        {
            _invites.Remove(invite.Code);
            return false;
        }
        return true;
    }

    public void RecordAttendee(Participant attendee)
    {
        ArgumentNullException.ThrowIfNull(attendee);
        _attendees[attendee.Id] = attendee;
    }

    public void Join(Participant participant)
    {
        ArgumentNullException.ThrowIfNull(participant);
        _participants[participant.Id] = participant;
        _attendees[participant.Id] = participant;
        State = CallState.Active;
    }

    public void Leave(ParticipantId participantId)
    {
        _participants.Remove(participantId);
        if (_participants.Count == 0)
        {
            State = CallState.Ended;
        }
    }

    /// <summary>
    /// Domain invariant:
    /// - 1-on-1 (1 human): full-duplex turn-taking with the assistant is always active.
    /// - Group (&gt;= 2 humans): assistant stays silent unless addressed by wake-word or Push-to-Ask.
    /// </summary>
    public bool ShouldInoRespond(string? transcript, bool pushToAsk, string? assistantHandle = null, int? humanCount = null)
    {
        if (pushToAsk || (humanCount ?? HumanCount) <= 1) { return true; }
        if (string.IsNullOrWhiteSpace(transcript)) { return false; }

        var wake = string.IsNullOrWhiteSpace(assistantHandle)
            ? IntoChat.OS.Host.Conversations.ConversationDefaults.Generic.DefaultAgentId
            : assistantHandle.Trim().TrimStart('@').ToLowerInvariant();
        return MatchesWakeAddress(transcript, wake);
    }

    public static bool MatchesWakeAddress(string? transcript, string assistantHandle)
    {
        if (string.IsNullOrWhiteSpace(transcript) || string.IsNullOrWhiteSpace(assistantHandle))
        {
            return false;
        }

        var wake = assistantHandle.Trim().TrimStart('@').ToLowerInvariant();
        var lower = transcript.Trim().ToLowerInvariant();
        return lower.Contains($"hey {wake}", StringComparison.Ordinal)
            || lower.StartsWith($"{wake},", StringComparison.Ordinal)
            || lower.StartsWith($"{wake} ", StringComparison.Ordinal)
            || lower.Contains($"@{wake}", StringComparison.Ordinal);
    }
}
