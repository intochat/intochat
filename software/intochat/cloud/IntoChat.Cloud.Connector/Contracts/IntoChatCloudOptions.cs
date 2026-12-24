namespace IntoChat.Cloud.Connector;

public sealed class IntoChatCloudOptions
{
    public bool Enabled { get; set; }
    public Uri Endpoint { get; set; } = new("https://cloud.intochat.io");
}
