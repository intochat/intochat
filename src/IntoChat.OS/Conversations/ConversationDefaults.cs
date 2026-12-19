namespace IntoChat.OS.Host.Conversations;

public sealed record ConversationDefaults(
    string DefaultAgentId,
    string? LegacyAgentKeyPrefix = null,
    string[]? AllowedInviteSurfaces = null)
{
    public static ConversationDefaults Generic { get; } = new("assistant");
}
