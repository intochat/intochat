using DigitalBrain.Modules.Configuration;
using DigitalBrain.Modules.Options;

namespace IntoChat.Mesh;

public sealed class MeshOptions : IModuleOptions
{
    [Setting("Whether the Mesh mTLS listener and peer replication are enabled.")]
    public bool Enabled { get; set; }

    [Setting("Dedicated TLS 1.3 Mutual TLS TCP port exposed on the Sovereign WireGuard interface.")]
    public int MeshPort { get; set; } = 7443;

    [Setting("Optional IP address to bind the dedicated :7443 Mesh mTLS listener (defaults to 127.0.0.1 or the wg-mesh0 ULA address).")]
    public string? BindAddress { get; set; }

    [Setting("Optional loopback SOCKS5 proxy URI exposed by a local userspace WireGuard proxy (e.g. socks5://127.0.0.1:1055).")]
    public string? Socks5ProxyUri { get; set; }

    [Setting("Local directory where encrypted friend shards are stored when acting as a backup host.")]
    public string? ShardStorageDirectory { get; set; }

    [Setting("Maximum ciphertext bytes hosted per trusted friend brain.")]
    public long MaxHostedBytesPerPeer { get; set; } = 10L * 1024 * 1024 * 1024;

    [Setting("Maximum single encrypted shard upload size in bytes.")]
    public long MaxShardBytes { get; set; } = 64L * 1024 * 1024;

    [Setting("Enforce strict TLS 1.3-only cipher suites on the :7443 Mesh mTLS endpoint.")]
    public bool Tls13Only { get; set; } = true;

    [Setting("Broadcast and listen for nearby IntoChat brains over local Wi-Fi/LAN UDP.")]
    public bool EnableLanDiscovery { get; set; } = true;

    [Setting("UDP port used for local LAN peer auto-discovery beacons.")]
    public int LanDiscoveryPort { get; set; } = Domain.LanMeshBeacon.DefaultPort;

    [Setting("RFC 5389 STUN server URI used to discover direct NAT reflexive endpoint hints when pairing peers.")]
    public string StunServerUri { get; set; } = Domain.StunHolePuncher.DefaultStunServer;

    public static MeshOptions ResolveDesktopAware(
        MeshOptions? configured,
        string? topology = null,
        string? instanceName = null,
        bool isCandidate = false)
    {
        var opts = configured ?? new MeshOptions();
        if (isCandidate)
        {
            return opts;
        }

        var replicaOffset = ResolveClusterReplicaOffset(instanceName);
        if (!opts.Enabled && IntoChat.OS.Host.Configuration.IntoChatOSNames.UsesLocalModuleDefaults(topology))
        {
            return new MeshOptions
            {
                Enabled = true,
                MeshPort = opts.MeshPort + replicaOffset,
                BindAddress = string.IsNullOrWhiteSpace(opts.BindAddress) ? "127.0.0.1" : opts.BindAddress,
                Socks5ProxyUri = opts.Socks5ProxyUri,
                ShardStorageDirectory = opts.ShardStorageDirectory,
                MaxHostedBytesPerPeer = opts.MaxHostedBytesPerPeer,
                MaxShardBytes = opts.MaxShardBytes,
                Tls13Only = opts.Tls13Only,
                EnableLanDiscovery = opts.EnableLanDiscovery,
                LanDiscoveryPort = opts.LanDiscoveryPort,
                StunServerUri = opts.StunServerUri,
            };
        }

        return opts;
    }

    /// <summary>
    /// Computes a deterministic port offset for multi-replica local kernel clusters (<c>os-a</c> -&gt; 0, <c>os-b</c> -&gt; 1, ...),
    /// ensuring sibling silos on the same host never collide on <c>127.0.0.1:7443</c>.
    /// </summary>
    public static int ResolveClusterReplicaOffset(string? instanceName)
    {
        if (string.IsNullOrWhiteSpace(instanceName))
        {
            return 0;
        }

        var trimmed = instanceName.Trim();
        var dash = trimmed.LastIndexOf('-');
        if (dash >= 0 && dash == trimmed.Length - 2)
        {
            var suffix = char.ToLowerInvariant(trimmed[^1]);
            if (suffix is >= 'a' and <= 'z')
            {
                return suffix - 'a';
            }
        }

        return 0;
    }

    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(MeshPort, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MeshPort, 65535);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(MaxHostedBytesPerPeer, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(MaxShardBytes, 0);

        if (!string.IsNullOrWhiteSpace(BindAddress) && !System.Net.IPAddress.TryParse(BindAddress.Trim(), out _))
        {
            throw new ArgumentException($"MeshOptions.BindAddress must be a valid IP literal, got '{BindAddress}'.");
        }

        if (!string.IsNullOrWhiteSpace(Socks5ProxyUri))
        {
            if (!Uri.TryCreate(Socks5ProxyUri, UriKind.Absolute, out var uri)
                || !string.Equals(uri.Scheme, "socks5", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"Socks5ProxyUri must be an absolute socks5:// URI, got '{Socks5ProxyUri}'.");
            }
        }
    }
}
