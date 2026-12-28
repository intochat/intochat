using IntoChat.Sdk.Cloud.Mesh;
namespace IntoChat.Software.Mesh.Contracts;

public sealed class MeshOptions
{
    public bool Enabled { get; set; }

    public int MeshPort { get; set; } = 7443;

    public string? BindAddress { get; set; }

    public string? Socks5ProxyUri { get; set; }

    public string? ShardStorageDirectory { get; set; }

    public long MaxHostedBytesPerPeer { get; set; } = 10L * 1024 * 1024 * 1024;

    public long MaxShardBytes { get; set; } = 64L * 1024 * 1024;

    public bool Tls13Only { get; set; } = true;

    public int MaxRetainedDeltas { get; set; } = 512;

    public string? IrohRelayUrl { get; set; }

    public bool PreferIrohQuic { get; set; } = true;

    private static bool UsesLocalDefaults(string? topology)
        => string.IsNullOrWhiteSpace(topology)
            || string.Equals(topology.Trim(), "local", StringComparison.OrdinalIgnoreCase)
            || string.Equals(topology.Trim(), "desktop", StringComparison.OrdinalIgnoreCase);

    public static MeshOptions ResolveDesktopAware(
        MeshOptions? configured, string? topology = null, string? instanceName = null, bool isCandidate = false)
    {
        var opts = configured ?? new MeshOptions();
        if (isCandidate || opts.Enabled || !UsesLocalDefaults(topology))
        {
            return opts;
        }

        return new MeshOptions
        {
            Enabled = true,
            MeshPort = opts.MeshPort + ResolveClusterReplicaOffset(instanceName),
            BindAddress = string.IsNullOrWhiteSpace(opts.BindAddress) ? "0.0.0.0" : opts.BindAddress,
            Socks5ProxyUri = opts.Socks5ProxyUri,
            ShardStorageDirectory = opts.ShardStorageDirectory,
            MaxHostedBytesPerPeer = opts.MaxHostedBytesPerPeer,
            MaxShardBytes = opts.MaxShardBytes,
            Tls13Only = opts.Tls13Only,
            MaxRetainedDeltas = opts.MaxRetainedDeltas,
        };
    }

    public static int ResolveClusterReplicaOffset(string? instanceName)
    {
        if (string.IsNullOrWhiteSpace(instanceName))
        {
            return 0;
        }

        var trimmed = instanceName.Trim();
        var dash = trimmed.LastIndexOf('-');
        if (dash >= 0 && dash == trimmed.Length - 2 && char.ToLowerInvariant(trimmed[^1]) is >= 'a' and <= 'z' and var suffix)
        {
            return suffix - 'a';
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

        if (!string.IsNullOrWhiteSpace(Socks5ProxyUri)
            && (!Uri.TryCreate(Socks5ProxyUri, UriKind.Absolute, out var uri) || !string.Equals(uri.Scheme, "socks5", StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException($"Socks5ProxyUri must be an absolute socks5:// URI, got '{Socks5ProxyUri}'.");
        }
    }
}
