namespace IntoChat.Software.Chat.Options;

public sealed class ChatOptions
{
    public string DefaultAgentHandle { get; set; } = IntoChat.Sdk.AI.Agents.ChatDefaults.DefaultAgentId;
    public int MaxRecentMessages { get; set; } = 100;
    public bool EnableE2eeRooms { get; set; } = true;
    public string? SearchIndexDirectory { get; set; }
}
