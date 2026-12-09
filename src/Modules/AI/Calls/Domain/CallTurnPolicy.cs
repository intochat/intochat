namespace IntoChat.OS.Modules.AI.Calls.Domain;

/// <summary>
/// The only place that decides whether the assistant speaks, and whether a turn may use the
/// owner's tools. Captions are written before this is consulted, so they never depend on it.
/// </summary>
internal static class CallTurnPolicy
{
    public static TurnAction Decide(CallSession session, bool addressed, bool asked)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (!session.Answers) { return TurnAction.Capture; }

        // A solo owner call: the realtime model receives this person's audio and answers by itself.
        if (session.Audience is CallAudience.SoloOwner) { return TurnAction.AnswerFromAudio; }

        // A group never forwards audio to the model, so an addressed or asked turn is text.
        return addressed || asked ? TurnAction.AnswerFromText : TurnAction.Capture;
    }

    /// <summary>
    /// Tools follow the speaker, not the room: only the call host's owner reaches
    /// <c>run_brain_turn</c> and private memory, in a group as well as in a 1:1 call.
    /// </summary>
    public static bool MayUseOwnerTools(CallSession session, string? speakerId)
    {
        ArgumentNullException.ThrowIfNull(session);

        return !string.IsNullOrWhiteSpace(speakerId)
            && string.Equals(speakerId, session.OwnerBrain.Value, StringComparison.Ordinal);
    }

    /// <summary>Whether the assistant was addressed by name in <paramref name="text"/>.</summary>
    public static bool Addressed(string agentHandle, string? text) => CallRoom.MatchesWakeAddress(text, agentHandle);
}
