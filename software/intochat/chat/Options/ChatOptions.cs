namespace IntoChat.Software.Chat.Options;

public sealed class ChatOptions
{
    public string DefaultAgentHandle { get; set; } = "ino";
    public int MaxRecentMessages { get; set; } = 100;
    public bool EnableE2eeRooms { get; set; } = true;
}
