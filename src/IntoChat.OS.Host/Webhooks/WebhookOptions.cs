namespace IntoChat.OS.Host.Webhooks;

// IntoChatOS:Webhooks. Where services reach this kernel's hooks route, and what carries them there.
public sealed class WebhookOptions
{
    public const string Section = "IntoChatOS:Webhooks";

    // The public base URL hooks are registered under: a hosted kernel's own origin, a named tunnel's hostname, or a dev URL an
    // AppHost injects. Empty with a quick tunnel, whose URL is learned when it starts.
    public string? PublicBaseUrl { get; set; }

    // The loopback port of the isolated hooks listener, which serves /hooks/* and nothing else; 0 picks a free port. The
    // listener runs whenever a tunnel does, or when this is set above 0.
    public int ListenPort { get; set; }

    // Unset (default): the owner decides with the switch in Settings > Connections (TunnelSwitch, off until turned on). "on",
    // "named" or "quick" turn it on and "off" turns it off for good; any of them shows the switch as managed. A tunnel runs only on
    // a kernel whose IntoChatOS:Topology is set to local or local+cloud: named when TunnelToken is set (or "named"), else quick.
    // It only ever points at the hooks listener, never at the edge.
    public string? Tunnel { get; set; }

    // A named tunnel's token, from configuration (a secret). The tunnel's hostname goes in PublicBaseUrl.
    public string? TunnelToken { get; set; }

    // Where the pinned cloudflared binary and the owner's tunnel switch are kept; the local application data folder when empty.
    public string? CloudflaredDirectory { get; set; }

    // A hosted kernel serves /hooks/* on its edge as well (its public origin is PublicBaseUrl); a desktop never does.
    public bool ServeOnEdge { get; set; }
}

public enum TunnelMode { Off, Quick, Named }
