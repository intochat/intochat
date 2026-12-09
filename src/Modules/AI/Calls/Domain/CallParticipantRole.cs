namespace IntoChat.OS.Modules.AI.Calls.Domain;

/// <summary>What an agent participant is for. Clients read it from the join token, never from an id prefix.</summary>
internal enum CallParticipantRole
{
    Human,
    Assistant,
    Scribe,
}

internal static class CallParticipantRoleAttributes
{
    /// <summary>Participant attribute carried by the join token so every client knows the role.</summary>
    public const string Attribute = "intoChat.role";

    public static string Wire(this CallParticipantRole role) => role switch
    {
        CallParticipantRole.Assistant => "assistant",
        CallParticipantRole.Scribe => "scribe",
        _ => "human",
    };
}
