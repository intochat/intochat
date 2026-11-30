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

    // "auto" (default): on a kernel whose IntoChatOS:Topology is set to local or local+cloud, a named tunnel when TunnelToken is
    // set, otherwise a quick tunnel; off elsewhere (a hosted kernel, or a host that sets no topology).
    // "named", "quick" or "off" choose explicitly. A tunnel only ever points at the hooks listener, never at the edge.
    public string Tunnel { get; set; } = "auto";

    // A named tunnel's token, from configuration (a secret). The tunnel's hostname goes in PublicBaseUrl.
    public string? TunnelToken { get; set; }

    // Where the pinned cloudflared binary is kept; the local application data folder when empty.
    public string? CloudflaredDirectory { get; set; }

    // A hosted kernel serves /hooks/* on its edge as well (its public origin is PublicBaseUrl); a desktop never does.
    public bool ServeOnEdge { get; set; }
}

public enum TunnelMode { Off, Quick, Named }
