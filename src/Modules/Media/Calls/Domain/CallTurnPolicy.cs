namespace IntoChat.OS.Modules.AI.Calls.Domain;

internal static class CallTurnPolicy
{
    public static TurnAction Decide(CallSession session, bool addressed, bool asked)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!session.Answers) { return TurnAction.Capture; }
        if (session.Audience is CallAudience.SoloOwner) { return TurnAction.AnswerFromAudio; }
        return addressed || asked ? TurnAction.AnswerFromText : TurnAction.Capture;
    }

    public static bool MayUseOwnerTools(CallSession session, string? speakerId)
    {
        ArgumentNullException.ThrowIfNull(session);
        return !string.IsNullOrWhiteSpace(speakerId)
            && string.Equals(speakerId, session.OwnerBrain.Value, StringComparison.Ordinal);
    }

    public static bool Addressed(string agentHandle, string? text)
        => CallRoom.MatchesWakeAddress(text, agentHandle);
}
