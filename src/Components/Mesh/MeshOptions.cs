using DigitalBrain.Modules.Configuration;
using DigitalBrain.Modules.Options;

namespace IntoChat.Mesh;

public sealed class MeshOptions : IModuleOptions
{
    [Setting("Whether the Mesh mTLS listener and peer replication are enabled.")]
    public bool Enabled { get; set; }

    [Setting("Dedicated mTLS TCP port exposed to the WireGuard/Headscale sidecar.")]
    public int MeshPort { get; set; } = 7443;

    [Setting("Optional loopback SOCKS5 proxy URI exposed by a userspace Tailscale sidecar (e.g. socks5://127.0.0.1:1055).")]
    public string? Socks5ProxyUri { get; set; }

    [Setting("Local directory where encrypted friend shards are stored when acting as a backup host.")]
    public string? ShardStorageDirectory { get; set; }

    [Setting("Maximum ciphertext bytes hosted per trusted friend brain.")]
    public long MaxHostedBytesPerPeer { get; set; } = 10L * 1024 * 1024 * 1024;

    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(MeshPort, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MeshPort, 65535);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(MaxHostedBytesPerPeer, 0);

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
