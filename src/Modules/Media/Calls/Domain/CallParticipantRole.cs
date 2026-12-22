namespace IntoChat.OS.Modules.AI.Calls.Domain;

internal enum CallParticipantRole
{
    Human,
    Assistant,
}

internal static class CallParticipantRoleAttributes
{
    public const string Attribute = "intoChat.role";

    public static string Wire(this CallParticipantRole role) => role switch
    {
        CallParticipantRole.Assistant => "assistant",
        _ => "human",
    };
}
