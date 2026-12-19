using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace IntoChat.Mesh.Domain;

public sealed class BlindMeshRelay(TimeProvider? clock = null, TimeSpan? slotTtl = null) : IDisposable
{
    public const byte FrameMagic = 0x42;
    public const byte OpRegisterLeg = 0x01;
    public const byte OpForwardCiphertext = 0x02;
    public const int RendezvousTokenBytes = 32;
    public const int HeaderBytes = 2 + RendezvousTokenBytes;

    private readonly ConcurrentDictionary<string, RendezvousSlot> _slots = new(StringComparer.Ordinal);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly TimeSpan _slotTtl = slotTtl ?? TimeSpan.FromMinutes(3);
    private Socket? _udpSocket;

    public static byte[] DeriveRotatingRendezvousToken(ReadOnlySpan<byte> sharedPairSecret32, DateTimeOffset nowUtc)
    {
        if (sharedPairSecret32.Length < 32) { throw new ArgumentException("Shared pair secret must be at least 32 bytes.", nameof(sharedPairSecret32)); }
        var bucket = nowUtc.ToUnixTimeSeconds() / 300;
        Span<byte> bucketBytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bucketBytes, bucket);
        return HMACSHA256.HashData(sharedPairSecret32, bucketBytes);
    }

    public static byte[] PackFrame(byte opCode, ReadOnlySpan<byte> rendezvousToken32, ReadOnlySpan<byte> opaqueCiphertext)
    {
        if (rendezvousToken32.Length != RendezvousTokenBytes) { throw new ArgumentException("Rendezvous token must be 32 bytes.", nameof(rendezvousToken32)); }
        var frame = new byte[HeaderBytes + opaqueCiphertext.Length];
        frame[0] = FrameMagic;
        frame[1] = opCode;
        rendezvousToken32.CopyTo(frame.AsSpan(2, RendezvousTokenBytes));
        opaqueCiphertext.CopyTo(frame.AsSpan(HeaderBytes));
        return frame;
    }

    public (IPEndPoint TargetEndpoint, byte[] OpaqueCiphertext)? ProcessDatagram(IPEndPoint sender, ReadOnlySpan<byte> datagram)
    {
        ArgumentNullException.ThrowIfNull(sender);
        if (datagram.Length < HeaderBytes || datagram[0] != FrameMagic) { return null; }
        var op = datagram[1];
        if (op is not (OpRegisterLeg or OpForwardCiphertext)) { return null; }

        var now = _clock.GetUtcNow();
        SweepExpiredSlotsIfNeeded(now);
        var slot = _slots.GetOrAdd(Convert.ToHexStringLower(datagram.Slice(2, RendezvousTokenBytes)), _ => new RendezvousSlot(now));
        var peerTarget = UpdateSlotLeg(slot, sender, now);
        return op == OpRegisterLeg || peerTarget is null || datagram.Length == HeaderBytes ? null : (peerTarget, datagram[HeaderBytes..].ToArray());
    }

    private static IPEndPoint? UpdateSlotLeg(RendezvousSlot slot, IPEndPoint sender, DateTimeOffset now)
    {
        lock (slot.Gate)
        {
            slot.LastActivityUtc = now;
            if (slot.LegA is null || slot.LegA.Equals(sender)) { slot.LegA = sender; return slot.LegB; }
            if (slot.LegB is null || slot.LegB.Equals(sender)) { slot.LegB = sender; return slot.LegA; }
            slot.LegA = slot.LegB;
            slot.LegB = sender;
            return slot.LegA;
        }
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
        EndPoint anyRemote = sock.AddressFamily == AddressFamily.InterNetworkV6 ? new IPEndPoint(IPAddress.IPv6Any, 0) : new IPEndPoint(IPAddress.Any, 0);
        while (!ct.IsCancellationRequested)
        {
            var received = await sock.ReceiveFromAsync(buf, SocketFlags.None, anyRemote, ct).ConfigureAwait(false);
            if (received.RemoteEndPoint is IPEndPoint senderEp && ProcessDatagram(senderEp, buf.AsSpan(0, received.ReceivedBytes)) is { } forward)
            {
                var outbound = PackFrame(OpForwardCiphertext, buf.AsSpan(2, RendezvousTokenBytes), forward.OpaqueCiphertext);
                _ = await sock.SendToAsync(outbound, SocketFlags.None, forward.TargetEndpoint, ct).ConfigureAwait(false);
            }
        }
    }

    private void SweepExpiredSlotsIfNeeded(DateTimeOffset now)
    {
        if (_slots.Count < 256) { return; }
        foreach (var (key, slot) in _slots) { if (now - slot.LastActivityUtc > _slotTtl) { _ = _slots.TryRemove(key, out _); } }
    }

    public void Dispose() { _udpSocket?.Dispose(); _udpSocket = null; }

    private sealed class RendezvousSlot(DateTimeOffset createdUtc)
    {
        public Lock Gate { get; } = new();
        public IPEndPoint? LegA { get; set; }
        public IPEndPoint? LegB { get; set; }
        public DateTimeOffset LastActivityUtc { get; set; } = createdUtc;
    }
}
