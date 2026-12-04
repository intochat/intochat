namespace IntoChat.OS.Modules.AI.Calls.Domain;

public readonly record struct CallId(string Value)
{
    public static CallId From(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return new(value.Trim());
    }
}

public readonly record struct ParticipantId(string Value)
{
    public static ParticipantId From(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return new(value.Trim());
    }
}

public enum ParticipantKind
{
    Human,
    Agent,
}

public enum CallMedia
{
    Audio,
    Video,
}

public enum CallState
{
    Ringing,
    Active,
    Ended,
}

public sealed record Participant(ParticipantId Id, string DisplayName, ParticipantKind Kind);

public sealed record CallInvite(string Code, DateTimeOffset ExpiresAtUtc);

/// <summary>
/// Aggregate root for a voice/video call room (both 1:1 You + Ino and multi-party You + Friends + Ino).
/// Pure domain model: zero WebSocket, PCM, LiveKit, or AI provider dependencies.
/// </summary>
public sealed class CallRoom
{
    private readonly Dictionary<ParticipantId, Participant> _participants = [];
    private readonly Dictionary<string, CallInvite> _invites = new(StringComparer.Ordinal);

    public CallRoom(CallId id, string conversationId, CallMedia media = CallMedia.Audio, bool includeIno = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        Id = id;
        ConversationId = conversationId;
        Media = media;
        IncludeIno = includeIno;
        State = CallState.Ringing;
    }

    public CallId Id { get; }
    public string ConversationId { get; }
    public CallMedia Media { get; private set; }
    public bool IncludeIno { get; private set; }
    public bool AgentDispatched { get; private set; }
    public string? AgentDispatchError { get; private set; }
    public CallState State { get; private set; }
    public IReadOnlyCollection<Participant> Participants => _participants.Values;
    public IReadOnlyCollection<CallInvite> Invites => _invites.Values;

    public int HumanCount => _participants.Values.Count(static p => p.Kind == ParticipantKind.Human);
    public bool IsGroupCall => HumanCount >= 2;

    public void EnableVideo() => Media = CallMedia.Video;
    public void SetIncludeIno(bool includeIno) => IncludeIno = includeIno;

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

    public void Join(Participant participant)
    {
        ArgumentNullException.ThrowIfNull(participant);
        _participants[participant.Id] = participant;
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
    /// - 1-on-1 (1 human): full-duplex turn-taking with Ino is always active.
    /// - Group (&gt;= 2 humans): Ino stays silent unless addressed by wake-word or Push-to-Ask.
    /// </summary>
    public bool ShouldInoRespond(string? transcript, bool pushToAsk)
    {
        if (pushToAsk || HumanCount <= 1) { return true; }
        if (string.IsNullOrWhiteSpace(transcript)) { return false; }

        var lower = transcript.Trim().ToLowerInvariant();
        return lower.Contains("hey ino", StringComparison.Ordinal)
            || lower.StartsWith("ino,", StringComparison.Ordinal)
            || lower.StartsWith("ino ", StringComparison.Ordinal)
            || lower.Contains("@ino", StringComparison.Ordinal);
    }
}
