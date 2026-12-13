using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace IntoChat.Mesh.Domain;

/// <summary>
/// Stateless zero-knowledge blind ciphertext UDP/QUIC/WireGuard packet forwarder for hard double-symmetric NATs.
/// <list type="bullet">
/// <item>Keyed strictly by rotating 32-byte blinded rendezvous tokens (<c>HMAC-SHA256(sharedPairSecret, timeWindow)</c>) — the relay never learns BrainIds, social graph edges, or inner identities.</item>
/// <item>Forwards opaque outer WireGuard (<c>ChaCha20-Poly1305</c>) / inner <c>:7443</c> TLS 1.3 mTLS ciphertext datagrams verbatim without terminating either encryption layer.</item>
/// </list>
/// </summary>
public sealed class BlindMeshRelay : IDisposable
{
    public const byte FrameMagic = 0x42; // 'B'
    public const byte OpRegisterLeg = 0x01;
    public const byte OpForwardCiphertext = 0x02;
    public const int RendezvousTokenBytes = 32;
    public const int HeaderBytes = 2 + RendezvousTokenBytes;

    private readonly ConcurrentDictionary<string, RendezvousSlot> _slots = new(StringComparer.Ordinal);
    private readonly TimeProvider _clock;
    private readonly TimeSpan _slotTtl;
    private Socket? _udpSocket;

    public BlindMeshRelay(TimeProvider? clock = null, TimeSpan? slotTtl = null)
    {
        _clock = clock ?? TimeProvider.System;
        _slotTtl = slotTtl ?? TimeSpan.FromMinutes(3);
    }

    public static byte[] DeriveRotatingRendezvousToken(ReadOnlySpan<byte> sharedPairSecret32, DateTimeOffset nowUtc)
    {
        if (sharedPairSecret32.Length < 32)
        {
            throw new ArgumentException("Shared pair secret must be at least 32 bytes.", nameof(sharedPairSecret32));
        }

        // Rotate blinded rendezvous token every 5 minutes so even a passive relay operator cannot correlate sessions across windows
        var bucket = nowUtc.ToUnixTimeSeconds() / 300;
        Span<byte> bucketBytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bucketBytes, bucket);
        return HMACSHA256.HashData(sharedPairSecret32, bucketBytes);
    }

    public static byte[] PackFrame(byte opCode, ReadOnlySpan<byte> rendezvousToken32, ReadOnlySpan<byte> opaqueCiphertext)
    {
        if (rendezvousToken32.Length != RendezvousTokenBytes)
        {
            throw new ArgumentException("Rendezvous token must be 32 bytes.", nameof(rendezvousToken32));
        }

        var frame = new byte[HeaderBytes + opaqueCiphertext.Length];
        frame[0] = FrameMagic;
        frame[1] = opCode;
        rendezvousToken32.CopyTo(frame.AsSpan(2, RendezvousTokenBytes));
        opaqueCiphertext.CopyTo(frame.AsSpan(HeaderBytes));
        return frame;
    }

    /// <summary>
    /// Processes one inbound UDP datagram from <paramref name="sender"/> and returns the paired peer's <see cref="IPEndPoint"/>
    /// and verbatim opaque ciphertext slice when both legs are registered (or <see langword="null"/> on registration / unknown peer).
    /// </summary>
    public (IPEndPoint TargetEndpoint, byte[] OpaqueCiphertext)? ProcessDatagram(IPEndPoint sender, ReadOnlySpan<byte> datagram)
    {
        ArgumentNullException.ThrowIfNull(sender);
        if (datagram.Length < HeaderBytes || datagram[0] != FrameMagic)
        {
            return null;
        }

        var op = datagram[1];
        if (op is not (OpRegisterLeg or OpForwardCiphertext))
        {
            return null;
        }

        var tokenHex = Convert.ToHexStringLower(datagram.Slice(2, RendezvousTokenBytes));
        var now = _clock.GetUtcNow();
        SweepExpiredSlotsIfNeeded(now);

        var slot = _slots.GetOrAdd(tokenHex, _ => new RendezvousSlot(now));
        IPEndPoint? peerTarget = null;
        lock (slot.Gate)
        {
            slot.LastActivityUtc = now;
            if (slot.LegA is null || slot.LegA.Equals(sender))
            {
                slot.LegA = sender;
                peerTarget = slot.LegB;
            }
            else if (slot.LegB is null || slot.LegB.Equals(sender))
            {
                slot.LegB = sender;
                peerTarget = slot.LegA;
            }
            else
            {
                // Replace oldest leg on NAT port rebind
                slot.LegA = slot.LegB;
                slot.LegB = sender;
                peerTarget = slot.LegA;
            }
        }

        if (op == OpRegisterLeg || peerTarget is null || datagram.Length == HeaderBytes)
        {
            return null;
        }

        return (peerTarget, datagram[HeaderBytes..].ToArray());
    }

    public int BindUdp(IPEndPoint bindEndpoint)
    {
        _udpSocket?.Dispose();
        var sock = new Socket(bindEndpoint.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
        sock.Bind(bindEndpoint);
        _udpSocket = sock;
        return ((IPEndPoint)sock.LocalEndPoint!).Port;
    }

    public async Task RunUdpForwardLoopAsync(CancellationToken ct = default)
    {
        var sock = _udpSocket ?? throw new InvalidOperationException("Call BindUdp before RunUdpForwardLoopAsync.");
        var buf = new byte[65535];
        EndPoint anyRemote = sock.AddressFamily == AddressFamily.InterNetworkV6
            ? new IPEndPoint(IPAddress.IPv6Any, 0)
            : new IPEndPoint(IPAddress.Any, 0);

        while (!ct.IsCancellationRequested)
        {
            var received = await sock.ReceiveFromAsync(buf, SocketFlags.None, anyRemote, ct).ConfigureAwait(false);
            if (received.RemoteEndPoint is IPEndPoint senderEp
                && ProcessDatagram(senderEp, buf.AsSpan(0, received.ReceivedBytes)) is { } forward)
            {
                var outboundFrame = PackFrame(
                    OpForwardCiphertext,
                    buf.AsSpan(2, RendezvousTokenBytes),
                    forward.OpaqueCiphertext);
                await sock.SendToAsync(outboundFrame, SocketFlags.None, forward.TargetEndpoint, ct).ConfigureAwait(false);
            }
        }
    }

    private void SweepExpiredSlotsIfNeeded(DateTimeOffset now)
    {
        if (_slots.Count < 256)
        {
            return;
        }

        foreach (var (key, slot) in _slots)
        {
            if (now - slot.LastActivityUtc > _slotTtl)
            {
                _slots.TryRemove(key, out _);
            }
        }
    }

    public void Dispose()
    {
        _udpSocket?.Dispose();
        _udpSocket = null;
    }

    private sealed class RendezvousSlot(DateTimeOffset createdUtc)
    {
        public Lock Gate { get; } = new();
        public IPEndPoint? LegA { get; set; }
        public IPEndPoint? LegB { get; set; }
        public DateTimeOffset LastActivityUtc { get; set; } = createdUtc;
    }
}
