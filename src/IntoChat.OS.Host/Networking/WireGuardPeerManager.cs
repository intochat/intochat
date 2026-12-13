using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Agreement;
using Org.BouncyCastle.Crypto.Parameters;

namespace IntoChat.OS.Host.Networking;

public sealed record WireGuardKeypair(byte[] PrivateKey32, byte[] PublicKey32)
{
    public string PublicKeyBase64 => Convert.ToBase64String(PublicKey32);

    public static WireGuardKeypair Generate()
    {
        var priv = RandomNumberGenerator.GetBytes(32);
        // RFC 7748 Curve25519 clamping
        priv[0] &= 248;
        priv[31] &= 127;
        priv[31] |= 64;

        var keyParams = new X25519PrivateKeyParameters(priv, 0);
        var pub = keyParams.GeneratePublicKey().GetEncoded();
        return new WireGuardKeypair(priv, pub);
    }

    public static WireGuardKeypair FromPrivateKey(ReadOnlySpan<byte> privateKey32)
    {
        if (privateKey32.Length != 32)
        {
            throw new ArgumentException("Curve25519 WireGuard private key must be 32 bytes.", nameof(privateKey32));
        }

        var clamped = privateKey32.ToArray();
        clamped[0] &= 248;
        clamped[31] &= 127;
        clamped[31] |= 64;
        var pub = new X25519PrivateKeyParameters(clamped, 0).GeneratePublicKey().GetEncoded();
        return new WireGuardKeypair(clamped, pub);
    }

    /// <summary>
    /// Deterministically derives the peer's zero-coordinator IPv6 ULA point-to-point tunnel address:
    /// <c>fd7a:6963:&lt;80-bit-SHA256-prefix-of-Curve25519-PublicKey&gt;/128</c> (zero central IPAM server required).
    /// </summary>
    public static IPAddress DeriveDeterministicUlaAddress(ReadOnlySpan<byte> curve25519PublicKey32)
    {
        if (curve25519PublicKey32.Length != 32)
        {
            throw new ArgumentException("Curve25519 WireGuard public key must be 32 bytes.", nameof(curve25519PublicKey32));
        }

        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(curve25519PublicKey32, hash);

        Span<byte> ipv6 = stackalloc byte[16];
        // fd7a:6963::/32 ("ic" = 0x6963 Sovereign IntoChat Mesh ULA prefix)
        ipv6[0] = 0xFD;
        ipv6[1] = 0x7A;
        ipv6[2] = 0x69;
        ipv6[3] = 0x63;
        hash[..12].CopyTo(ipv6[4..16]);
        return new IPAddress(ipv6);
    }
}

public sealed record WireGuardPeerConfig(
    byte[] PublicKeyCurve25519,
    byte[]? PresharedKey32,
    IPEndPoint? Endpoint,
    IPAddress PeerPointToPointUlaAddress,
    int PersistentKeepaliveSeconds = 25);

public interface IWireGuardBackend
{
    Task ConfigureInterfaceAsync(
        string interfaceName,
        byte[] privateKey32,
        int listenUdpPort,
        IReadOnlyList<WireGuardPeerConfig> peers,
        CancellationToken ct = default);

    Task UpdatePeerPresharedKeyAsync(
        string interfaceName,
        byte[] peerPublicKey32,
        byte[] presharedKey32,
        CancellationToken ct = default);

    Task UpdatePeerRoamingAndKeepaliveAsync(
        string interfaceName,
        byte[] peerPublicKey32,
        IPEndPoint? newEndpoint,
        int persistentKeepaliveSeconds,
        CancellationToken ct = default);
}

/// <summary>
/// Sovereign zero-shell WireGuard tunnel manager (<c>wg-personal0</c> for NVIDIA PAIR &amp; <c>wg-mesh0</c> for Friends <c>:7443</c> Mesh):
/// speaks the cross-platform WireGuard Userspace Configuration Protocol (<c>UAPI</c> over <c>/var/run/wireguard/{iface}.sock</c>)
/// with zero <c>/bin/sh</c>, zero <c>wg-quick</c>, and zero third-party coordination servers.
/// Enforces strict <c>/128</c> point-to-point <c>allowed_ip</c> routes per peer so no peer can scan lateral L3 subnets.
/// </summary>
public sealed class WireGuardPeerManager(IWireGuardBackend? backend = null)
{
    public const string PersonalClusterInterface = "wg-personal0";
    public const string FriendsMeshInterface = "wg-mesh0";

    private readonly IWireGuardBackend _backend = backend ?? new UnixSocketUapiWireGuardBackend();

    public static string BuildUapiSetPayload(
        ReadOnlySpan<byte> privateKey32,
        int listenUdpPort,
        IReadOnlyList<WireGuardPeerConfig> peers,
        bool replacePeers = true)
    {
        if (privateKey32.Length != 32)
        {
            throw new ArgumentException("WireGuard private key must be 32 bytes.", nameof(privateKey32));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(listenUdpPort);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(listenUdpPort, 65535);
        ArgumentNullException.ThrowIfNull(peers);

        var sb = new StringBuilder(512);
        sb.Append("set=1\n");
        sb.Append("private_key=").Append(Convert.ToHexStringLower(privateKey32)).Append('\n');
        if (listenUdpPort > 0)
        {
            sb.Append("listen_port=").Append(listenUdpPort.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        if (replacePeers)
        {
            sb.Append("replace_peers=true\n");
        }

        foreach (var peer in peers)
        {
            if (peer.PublicKeyCurve25519 is not { Length: 32 })
            {
                throw new ArgumentException("Peer Curve25519 public key must be 32 bytes.", nameof(peers));
            }

            if (peer.PeerPointToPointUlaAddress.AddressFamily != AddressFamily.InterNetworkV6)
            {
                throw new ArgumentException("Sovereign WireGuard peers must use deterministic /128 IPv6 ULA point-to-point addresses.", nameof(peers));
            }

            sb.Append("public_key=").Append(Convert.ToHexStringLower(peer.PublicKeyCurve25519)).Append('\n');
            if (peer.PresharedKey32 is { Length: 32 } psk)
            {
                sb.Append("preshared_key=").Append(Convert.ToHexStringLower(psk)).Append('\n');
            }

            if (peer.Endpoint is { } ep)
            {
                var formattedEp = ep.AddressFamily == AddressFamily.InterNetworkV6
                    ? $"[{ep.Address}]:{ep.Port.ToString(CultureInfo.InvariantCulture)}"
                    : $"{ep.Address}:{ep.Port.ToString(CultureInfo.InvariantCulture)}";
                sb.Append("endpoint=").Append(formattedEp).Append('\n');
            }

            sb.Append("replace_allowed_ips=true\n");
            // STRICT /128 POINT-TO-POINT ONLY: zero /10 or /24 subnet routing!
            sb.Append("allowed_ip=").Append(peer.PeerPointToPointUlaAddress).Append("/128\n");
            if (peer.PersistentKeepaliveSeconds > 0)
            {
                sb.Append("persistent_keepalive_interval=")
                  .Append(peer.PersistentKeepaliveSeconds.ToString(CultureInfo.InvariantCulture))
                  .Append('\n');
            }
        }

        sb.Append('\n');
        return sb.ToString();
    }

    public static string BuildUapiUpdatePskPayload(ReadOnlySpan<byte> peerPublicKey32, ReadOnlySpan<byte> presharedKey32)
    {
        if (peerPublicKey32.Length != 32 || presharedKey32.Length != 32)
        {
            throw new ArgumentException("Peer public key and Rosenpass PQ preshared key must each be 32 bytes.");
        }

        var sb = new StringBuilder(192);
        sb.Append("set=1\n");
        sb.Append("public_key=").Append(Convert.ToHexStringLower(peerPublicKey32)).Append('\n');
        sb.Append("preshared_key=").Append(Convert.ToHexStringLower(presharedKey32)).Append('\n');
        sb.Append('\n');
        return sb.ToString();
    }

    public static string BuildUapiRoamingPayload(
        ReadOnlySpan<byte> peerPublicKey32,
        IPEndPoint? newEndpoint,
        int persistentKeepaliveSeconds)
    {
        if (peerPublicKey32.Length != 32)
        {
            throw new ArgumentException("Peer Curve25519 public key must be 32 bytes.", nameof(peerPublicKey32));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(persistentKeepaliveSeconds);
        var sb = new StringBuilder(192);
        sb.Append("set=1\n");
        sb.Append("public_key=").Append(Convert.ToHexStringLower(peerPublicKey32)).Append('\n');
        if (newEndpoint is not null)
        {
            var formattedEp = newEndpoint.AddressFamily == AddressFamily.InterNetworkV6
                ? $"[{newEndpoint.Address}]:{newEndpoint.Port.ToString(CultureInfo.InvariantCulture)}"
                : $"{newEndpoint.Address}:{newEndpoint.Port.ToString(CultureInfo.InvariantCulture)}";
            sb.Append("endpoint=").Append(formattedEp).Append('\n');
        }

        sb.Append("persistent_keepalive_interval=")
          .Append(persistentKeepaliveSeconds.ToString(CultureInfo.InvariantCulture))
          .Append('\n');
        sb.Append('\n');
        return sb.ToString();
    }

    public Task RoamAndUpdateKeepaliveAsync(
        string interfaceName,
        byte[] peerPublicKey32,
        IPEndPoint? newEndpoint,
        int persistentKeepaliveSeconds,
        CancellationToken ct = default)
    {
        ValidateInterfaceName(interfaceName);
        return _backend.UpdatePeerRoamingAndKeepaliveAsync(interfaceName, peerPublicKey32, newEndpoint, persistentKeepaliveSeconds, ct);
    }

    public Task ConfigureInterfaceAsync(
        string interfaceName,
        byte[] privateKey32,
        int listenUdpPort,
        IReadOnlyList<WireGuardPeerConfig> peers,
        CancellationToken ct = default)
    {
        ValidateInterfaceName(interfaceName);
        return _backend.ConfigureInterfaceAsync(interfaceName, privateKey32, listenUdpPort, peers, ct);
    }

    public Task RotateRosenpassPresharedKeyAsync(
        string interfaceName,
        byte[] peerPublicKey32,
        byte[] presharedKey32,
        CancellationToken ct = default)
    {
        ValidateInterfaceName(interfaceName);
        return _backend.UpdatePeerPresharedKeyAsync(interfaceName, peerPublicKey32, presharedKey32, ct);
    }

    private static void ValidateInterfaceName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name.Length > 15 || !name.All(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            throw new ArgumentException($"Invalid WireGuard interface name '{name}'.", nameof(name));
        }
    }
}

public sealed class UnixSocketUapiWireGuardBackend(string socketDirectory = "/var/run/wireguard") : IWireGuardBackend
{
    public async Task ConfigureInterfaceAsync(
        string interfaceName,
        byte[] privateKey32,
        int listenUdpPort,
        IReadOnlyList<WireGuardPeerConfig> peers,
        CancellationToken ct = default)
    {
        var payload = WireGuardPeerManager.BuildUapiSetPayload(privateKey32, listenUdpPort, peers);
        await SendUapiAsync(interfaceName, payload, ct).ConfigureAwait(false);
    }

    public async Task UpdatePeerPresharedKeyAsync(
        string interfaceName,
        byte[] peerPublicKey32,
        byte[] presharedKey32,
        CancellationToken ct = default)
    {
        var payload = WireGuardPeerManager.BuildUapiUpdatePskPayload(peerPublicKey32, presharedKey32);
        await SendUapiAsync(interfaceName, payload, ct).ConfigureAwait(false);
    }

    public async Task UpdatePeerRoamingAndKeepaliveAsync(
        string interfaceName,
        byte[] peerPublicKey32,
        IPEndPoint? newEndpoint,
        int persistentKeepaliveSeconds,
        CancellationToken ct = default)
    {
        var payload = WireGuardPeerManager.BuildUapiRoamingPayload(peerPublicKey32, newEndpoint, persistentKeepaliveSeconds);
        await SendUapiAsync(interfaceName, payload, ct).ConfigureAwait(false);
    }

    private async Task SendUapiAsync(string interfaceName, string payload, CancellationToken ct)
    {
        var sockPath = Path.Combine(socketDirectory, $"{interfaceName}.sock");
        if (!File.Exists(sockPath))
        {
            return;
        }

        var bytes = Encoding.ASCII.GetBytes(payload);
        try
        {
            using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(sockPath), ct).ConfigureAwait(false);
            await socket.SendAsync(bytes, SocketFlags.None, ct).ConfigureAwait(false);

            var replyBuf = new byte[256];
            var n = await socket.ReceiveAsync(replyBuf, SocketFlags.None, ct).ConfigureAwait(false);
            var reply = Encoding.ASCII.GetString(replyBuf, 0, n);
            if (!reply.Contains("errno=0", StringComparison.Ordinal))
            {
                throw new IOException($"WireGuard UAPI on '{sockPath}' returned error: {reply.Trim()}");
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }
}

/// <summary>
/// Post-quantum hybrid WireGuard PSK rotator compatible with Rosenpass (Classic McEliece + Kyber 2-minute 32-byte PSK output files/sockets).
/// </summary>
public sealed class RosenpassPskSynchronizer(WireGuardPeerManager peerManager)
{
    public async Task SynchronizeFromPskFileAsync(
        string interfaceName,
        byte[] peerPublicKey32,
        string rosenpassPskFilePath,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rosenpassPskFilePath);
        var raw = (await File.ReadAllTextAsync(rosenpassPskFilePath, ct).ConfigureAwait(false)).Trim();
        var pskBytes = Convert.FromBase64String(raw);
        try
        {
            if (pskBytes.Length != 32)
            {
                throw new CryptographicException($"Rosenpass post-quantum PSK must decode to 32 bytes, got {pskBytes.Length}.");
            }

            await peerManager.RotateRosenpassPresharedKeyAsync(interfaceName, peerPublicKey32, pskBytes, ct).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pskBytes);
        }
    }
}
