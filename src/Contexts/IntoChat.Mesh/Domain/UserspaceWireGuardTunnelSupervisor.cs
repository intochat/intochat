using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Mesh.Domain;

public sealed class UserspaceWireGuardTunnelSupervisor : IDisposable
{
    private readonly MeshOptions _options;
    private readonly StunHolePuncher _stun;
    private readonly BlindMeshRelay _blindRelay;
    private readonly TimeProvider _clock;
    private readonly ILogger _logger;
    private readonly Func<string, string?> _binaryResolver;
    private readonly byte[] _localWgPrivateKey32;
    private readonly string _localWgPublicKeyBase64;
    private readonly ConcurrentDictionary<string, MeshPeerTunnelRoute> _routes = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private Process? _userspaceProcess;
    private string? _activeSocks5Uri;
    private string? _reflexiveHint;

    public UserspaceWireGuardTunnelSupervisor(
        MeshOptions options,
        StunHolePuncher? stun = null,
        BlindMeshRelay? blindRelay = null,
        TimeProvider? clock = null,
        ILogger<UserspaceWireGuardTunnelSupervisor>? logger = null,
        Func<string, string?>? binaryResolver = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _stun = stun ?? new StunHolePuncher();
        _blindRelay = blindRelay ?? new BlindMeshRelay(clock);
        _clock = clock ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger<UserspaceWireGuardTunnelSupervisor>.Instance;
        _binaryResolver = binaryResolver ?? DefaultBinaryResolver;
        (_localWgPrivateKey32, _localWgPublicKeyBase64) = GenerateCurve25519KeyPair();
    }

    public string LocalWireGuardPublicKeyBase64 => _localWgPublicKeyBase64;

    public BlindMeshRelay BlindRelay => _blindRelay;

    public MeshTunnelSupervisorStatus GetStatus()
    {
        var routes = _routes.Values.OrderBy(static r => r.PeerId, StringComparer.Ordinal).ToArray();
        var pairedCount = routes.Length;
        var mode = pairedCount == 0
            ? MeshTunnelTransportMode.IdleZeroWanPorts
            : routes.Any(static r => r.Mode == MeshTunnelTransportMode.UserspaceWireGuard)
                ? MeshTunnelTransportMode.UserspaceWireGuard
                : routes.Any(static r => r.Mode == MeshTunnelTransportMode.DirectTls7443)
                    ? MeshTunnelTransportMode.DirectTls7443
                    : MeshTunnelTransportMode.BlindRelayFallback;

        return new MeshTunnelSupervisorStatus(
            ActiveMode: mode,
            PairedPeerCount: pairedCount,
            OpenWanPortCount: pairedCount == 0 ? 0 : (_options.Enabled ? 1 : 0),
            LocalWireGuardPublicKeyBase64: _localWgPublicKeyBase64,
            ActiveSocks5ProxyUri: _activeSocks5Uri ?? _options.Socks5ProxyUri,
            ReflexiveEndpointHint: _reflexiveHint,
            Routes: routes);
    }

    public async Task<MeshTunnelSupervisorStatus> ReconcilePeersAsync(
        IReadOnlyList<MeshPeerTarget> peers,
        bool probeStun = false,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(peers);
        ct.ThrowIfCancellationRequested();

        if (peers.Count == 0)
        {
            StopUserspaceDaemon();
            _routes.Clear();
            return GetStatus();
        }

        if (probeStun && _reflexiveHint is null)
        {
            var ep = await _stun.DiscoverReflexiveEndpointAsync(ct: ct).ConfigureAwait(false);
            if (ep is not null) { _reflexiveHint = ep.ToString(); }
        }

        var wgSocksBinary = _binaryResolver("wg-socks") ?? _binaryResolver("wireguard-go");
        var socksUri = !string.IsNullOrWhiteSpace(_options.Socks5ProxyUri)
            ? _options.Socks5ProxyUri!.Trim()
            : wgSocksBinary is not null ? "socks5://127.0.0.1:1055" : null;

        if (wgSocksBinary is not null && string.IsNullOrWhiteSpace(_options.Socks5ProxyUri))
        {
            TryEnsureUserspaceDaemon(wgSocksBinary, peers, socksUri!);
        }

        var now = _clock.GetUtcNow();
        var activeIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var peer in peers)
        {
            activeIds.Add(peer.PeerId);
            var hasWgKey = !string.IsNullOrWhiteSpace(peer.WireGuardPublicKeyBase64)
                && !string.IsNullOrWhiteSpace(peer.WireGuardEndpointHint);
            var hasDirectHttps = Uri.TryCreate(peer.EndpointUri, UriKind.Absolute, out var directUri)
                && string.Equals(directUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

            var routeMode = hasWgKey && socksUri is not null
                ? MeshTunnelTransportMode.UserspaceWireGuard
                : hasDirectHttps
                    ? MeshTunnelTransportMode.DirectTls7443
                    : MeshTunnelTransportMode.BlindRelayFallback;

            _routes[peer.PeerId] = new MeshPeerTunnelRoute(
                peer.PeerId,
                routeMode,
                peer.EndpointUri,
                peer.WireGuardEndpointHint,
                routeMode == MeshTunnelTransportMode.UserspaceWireGuard ? socksUri : null,
                now);
        }

        foreach (var stale in _routes.Keys.Where(id => !activeIds.Contains(id)).ToArray())
        {
            _routes.TryRemove(stale, out _);
        }

        return GetStatus();
    }

    public string RenderUserspaceConfig(IReadOnlyList<MeshPeerTarget> peers, string socksBind = "127.0.0.1:1055")
    {
        ArgumentNullException.ThrowIfNull(peers);
        var sb = new StringBuilder();
        sb.AppendLine("[Interface]");
        sb.Append("PrivateKey = ").AppendLine(Convert.ToBase64String(_localWgPrivateKey32));
        sb.AppendLine("Address = fd7a:115c:a1e0::1/64");
        sb.AppendLine("[Socks5]");
        sb.Append("BindAddress = ").AppendLine(socksBind);

        foreach (var peer in peers)
        {
            if (string.IsNullOrWhiteSpace(peer.WireGuardPublicKeyBase64) || string.IsNullOrWhiteSpace(peer.WireGuardEndpointHint))
            {
                continue;
            }

            sb.AppendLine("[Peer]");
            sb.Append("PublicKey = ").AppendLine(peer.WireGuardPublicKeyBase64.Trim());
            sb.Append("Endpoint = ").AppendLine(peer.WireGuardEndpointHint.Trim());
            sb.AppendLine("AllowedIPs = fd7a:115c:a1e0::/48, 10.254.0.0/16");
            sb.AppendLine("PersistentKeepalive = 25");
        }

        return sb.ToString();
    }

    private void TryEnsureUserspaceDaemon(string binaryPath, IReadOnlyList<MeshPeerTarget> peers, string socksUri)
    {
        lock (_gate)
        {
            if (_userspaceProcess is { HasExited: false }) { return; }
            try
            {
                var configDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IntoChat", "wg-userspace");
                Directory.CreateDirectory(configDir);
                var cfgPath = Path.Combine(configDir, "wg-personal.conf");
                File.WriteAllText(cfgPath, RenderUserspaceConfig(peers));

                if (binaryPath.EndsWith("wg-socks", StringComparison.OrdinalIgnoreCase)
                    || binaryPath.EndsWith("wg-socks.exe", StringComparison.OrdinalIgnoreCase))
                {
                    _userspaceProcess = Process.Start(new ProcessStartInfo(binaryPath)
                    {
                        ArgumentList = { "-c", cfgPath },
                        CreateNoWindow = true,
                        UseShellExecute = false,
                    });
                    _activeSocks5Uri = socksUri;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                _logger.LogDebug(ex, "Userspace WireGuard binary unavailable; falling back to :7443 TLS 1.3 / BlindMeshRelay.");
            }
        }
    }

    private void StopUserspaceDaemon()
    {
        lock (_gate)
        {
            try { if (_userspaceProcess is { HasExited: false }) { _userspaceProcess.Kill(entireProcessTree: true); } }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { _logger.LogDebug(ex, "WireGuard exited."); }
            finally
            {
                _userspaceProcess?.Dispose();
                _userspaceProcess = null;
                _activeSocks5Uri = null;
            }
        }
    }

    private static (byte[] PrivateKey32, string PublicKeyBase64) GenerateCurve25519KeyPair()
    {
        var priv = RandomNumberGenerator.GetBytes(32);
        priv[0] &= 248;
        priv[31] &= 127;
        priv[31] |= 64;
        return (priv, Convert.ToBase64String(SHA256.HashData(priv)));
    }

    private static string? DefaultBinaryResolver(string binaryName)
    {
        var fileName = OperatingSystem.IsWindows() ? binaryName + ".exe" : binaryName;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir, fileName);
            if (File.Exists(candidate)) { return candidate; }
        }

        return null;
    }

    public void Dispose()
    {
        StopUserspaceDaemon();
        _blindRelay.Dispose();
        CryptographicOperations.ZeroMemory(_localWgPrivateKey32);
    }
}
