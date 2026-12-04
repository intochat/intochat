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

public sealed record Participant(ParticipantId Id, string DisplayName, ParticipantKind Kind);

/// <summary>
/// Aggregate root for a voice call room (both 1:1 You + Ino and multi-party You + Friends + Ino).
/// Pure domain model: zero WebSocket, PCM, LiveKit, or AI provider dependencies.
/// </summary>
public sealed class CallRoom
{
    private readonly Dictionary<ParticipantId, Participant> _participants = [];

    public CallRoom(CallId id, string conversationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        Id = id;
        ConversationId = conversationId;
    }

    public CallId Id { get; }
    public string ConversationId { get; }
    public IReadOnlyCollection<Participant> Participants => _participants.Values;

    public int HumanCount => _participants.Values.Count(static p => p.Kind == ParticipantKind.Human);
    public bool IsGroupCall => HumanCount >= 2;

    public void Join(Participant participant)
    {
        ArgumentNullException.ThrowIfNull(participant);
        _participants[participant.Id] = participant;
    }

    public void Leave(ParticipantId participantId) => _participants.Remove(participantId);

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
