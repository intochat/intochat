namespace IntoChat.OS.Host.Webhooks;

public sealed class WebhookOptions
{
    public const string Section = "IntoChatOS:Webhooks";

    public string? PublicBaseUrl { get; set; }

    public int ListenPort { get; set; }

    public string? Tunnel { get; set; }

    public string? TunnelToken { get; set; }

    public string? CloudflaredDirectory { get; set; }

    public bool ServeOnEdge { get; set; }
}

public enum TunnelMode { Off, Quick, Named }
