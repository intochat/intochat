using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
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
    private readonly ConcurrentDictionary<string, WebSocketRendezvousSlot> _wsSlots = new(StringComparer.Ordinal);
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

    public async Task RunWebSocketLegAsync(WebSocket socket, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(socket);
        var buf = new byte[65535];
        var registeredTokens = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var received = await ReceiveFullBinaryFrameAsync(socket, buf, ct).ConfigureAwait(false);
                if (received < 0) { break; }
                await ProcessWebSocketFrameAsync(socket, buf, received, registeredTokens, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            CleanupWebSocketLegs(socket, registeredTokens);
        }
    }

    private async Task ProcessWebSocketFrameAsync(
        WebSocket socket, byte[] buf, int received, HashSet<string> registeredTokens, CancellationToken ct)
    {
        if (received < HeaderBytes || buf[0] != FrameMagic) { return; }
        var op = buf[1];
        if (op is not (OpRegisterLeg or OpForwardCiphertext)) { return; }

        var now = _clock.GetUtcNow();
        SweepExpiredWebSocketSlotsIfNeeded(now);
        var tokenHex = Convert.ToHexStringLower(buf.AsSpan(2, RendezvousTokenBytes));
        _ = registeredTokens.Add(tokenHex);
        var slot = _wsSlots.GetOrAdd(tokenHex, _ => new WebSocketRendezvousSlot(now));
        var peerSocket = UpdateWebSocketSlotLeg(slot, socket, now);
        if (op == OpForwardCiphertext && peerSocket is { State: WebSocketState.Open } && received > HeaderBytes)
        {
            var outbound = PackFrame(OpForwardCiphertext, buf.AsSpan(2, RendezvousTokenBytes), buf.AsSpan(HeaderBytes, received - HeaderBytes));
            await peerSocket.SendAsync(outbound, WebSocketMessageType.Binary, endOfMessage: true, ct).ConfigureAwait(false);
        }
    }

    private void CleanupWebSocketLegs(WebSocket socket, HashSet<string> registeredTokens)
    {
        foreach (var tokenHex in registeredTokens)
        {
            if (_wsSlots.TryGetValue(tokenHex, out var slot)) { RemoveWebSocketLeg(slot, socket); }
        }
    }

    private static async Task<int> ReceiveFullBinaryFrameAsync(WebSocket socket, byte[] buffer, CancellationToken ct)
    {
        var total = 0;
        while (true)
        {
            if (total >= buffer.Length) { return -1; }
            var res = await socket.ReceiveAsync(new ArraySegment<byte>(buffer, total, buffer.Length - total), ct).ConfigureAwait(false);
            if (res.MessageType == WebSocketMessageType.Close)
            {
                if (socket.State == WebSocketState.CloseReceived)
                {
                    await socket.CloseOutputAsync(res.CloseStatus ?? WebSocketCloseStatus.NormalClosure, res.CloseStatusDescription, ct).ConfigureAwait(false);
                }

                return -1;
            }

            if (res.MessageType != WebSocketMessageType.Binary) { return 0; }
            total += res.Count;
            if (res.EndOfMessage) { return total; }
        }
    }

    private static WebSocket? UpdateWebSocketSlotLeg(WebSocketRendezvousSlot slot, WebSocket sender, DateTimeOffset now)
    {
        lock (slot.Gate)
        {
            slot.LastActivityUtc = now;
            if (slot.LegA is null || ReferenceEquals(slot.LegA, sender) || slot.LegA.State != WebSocketState.Open) { slot.LegA = sender; return slot.LegB; }
            if (slot.LegB is null || ReferenceEquals(slot.LegB, sender) || slot.LegB.State != WebSocketState.Open) { slot.LegB = sender; return slot.LegA; }
            slot.LegA = slot.LegB;
            slot.LegB = sender;
            return slot.LegA;
        }
    }

    private static void RemoveWebSocketLeg(WebSocketRendezvousSlot slot, WebSocket socket)
    {
        lock (slot.Gate)
        {
            if (ReferenceEquals(slot.LegA, socket)) { slot.LegA = null; }
            if (ReferenceEquals(slot.LegB, socket)) { slot.LegB = null; }
        }
    }

    private void SweepExpiredSlotsIfNeeded(DateTimeOffset now)
    {
        if (_slots.Count < 256) { return; }
        foreach (var (key, slot) in _slots) { if (now - slot.LastActivityUtc > _slotTtl) { _ = _slots.TryRemove(key, out _); } }
    }

    private void SweepExpiredWebSocketSlotsIfNeeded(DateTimeOffset now)
    {
        if (_wsSlots.Count < 256) { return; }
        foreach (var (key, slot) in _wsSlots) { if (now - slot.LastActivityUtc > _slotTtl) { _ = _wsSlots.TryRemove(key, out _); } }
    }

    public void Dispose() { _udpSocket?.Dispose(); _udpSocket = null; _wsSlots.Clear(); }

    private sealed class RendezvousSlot(DateTimeOffset createdUtc)
    {
        public Lock Gate { get; } = new();
        public IPEndPoint? LegA { get; set; }
        public IPEndPoint? LegB { get; set; }
        public DateTimeOffset LastActivityUtc { get; set; } = createdUtc;
    }

    private sealed class WebSocketRendezvousSlot(DateTimeOffset createdUtc)
    {
        public Lock Gate { get; } = new();
        public WebSocket? LegA { get; set; }
        public WebSocket? LegB { get; set; }
        public DateTimeOffset LastActivityUtc { get; set; } = createdUtc;
    }
}
