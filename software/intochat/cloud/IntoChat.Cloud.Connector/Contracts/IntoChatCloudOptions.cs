namespace IntoChat.Software.IntoChat.Cloud;

public sealed class IntoChatCloudOptions
{
    public bool Enabled { get; set; }
    public Uri Endpoint { get; set; } = new("https://cloud.intochat.io");
}
