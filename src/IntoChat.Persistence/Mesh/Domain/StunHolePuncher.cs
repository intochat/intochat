using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace IntoChat.Mesh.Domain;

public sealed class StunHolePuncher
{
    public const uint MagicCookie = 0x2112A442u;
    public const ushort BindingRequestType = 0x0001;
    public const ushort BindingSuccessResponseType = 0x0101;
    public const ushort AttrMappedAddress = 0x0001;
    public const ushort AttrXorMappedAddress = 0x0020;
    public const int HeaderBytes = 20;
    public const int TransactionIdBytes = 12;
    public const string DefaultStunServer = "stun:stun.cloudflare.com:3478";

    public static byte[] BuildBindingRequest(ReadOnlySpan<byte> transactionId12)
    {
        if (transactionId12.Length != TransactionIdBytes) { throw new ArgumentException("STUN transaction ID must be 12 bytes.", nameof(transactionId12)); }
        var packet = new byte[HeaderBytes];
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(0, 2), BindingRequestType);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2, 2), 0);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(4, 4), MagicCookie);
        transactionId12.CopyTo(packet.AsSpan(8, TransactionIdBytes));
        return packet;
    }

    public static bool TryParseBindingResponse(ReadOnlySpan<byte> packet, ReadOnlySpan<byte> expectedTx12, out IPEndPoint? reflexiveEndpoint)
    {
        reflexiveEndpoint = null;
        if (!IsValidStunResponseHeader(packet, expectedTx12, out var limit)) { return false; }
        reflexiveEndpoint = ScanResponseAttributes(packet, limit, expectedTx12);
        return reflexiveEndpoint is not null;
    }

    private static bool IsValidStunResponseHeader(ReadOnlySpan<byte> packet, ReadOnlySpan<byte> expectedTx12, out int limit)
    {
        limit = 0;
        if (expectedTx12.Length != TransactionIdBytes || packet.Length < HeaderBytes) { return false; }
        var msgType = BinaryPrimitives.ReadUInt16BigEndian(packet[..2]);
        var msgLen = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(2, 2));
        var cookie = BinaryPrimitives.ReadUInt32BigEndian(packet.Slice(4, 4));
        if (msgType != BindingSuccessResponseType || cookie != MagicCookie || (msgLen & 0x03) != 0
            || packet.Length < HeaderBytes + msgLen || !packet.Slice(8, TransactionIdBytes).SequenceEqual(expectedTx12))
        {
            return false;
        }

        limit = HeaderBytes + msgLen;
        return true;
    }

    private static IPEndPoint? ScanResponseAttributes(ReadOnlySpan<byte> packet, int limit, ReadOnlySpan<byte> expectedTx12)
    {
        IPEndPoint? fallbackMapped = null;
        var offset = HeaderBytes;
        while (offset + 4 <= limit)
        {
            var attrType = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset, 2));
            var attrLen = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset + 2, 2));
            var valueStart = offset + 4;
            if (valueStart + attrLen > limit) { return null; }
            var attrValue = packet.Slice(valueStart, attrLen);
            if (attrType == AttrXorMappedAddress && TryParseAddressAttribute(attrValue, true, expectedTx12, out var xorEp)) { return xorEp; }
            if (attrType == AttrMappedAddress && fallbackMapped is null && TryParseAddressAttribute(attrValue, false, expectedTx12, out var mapped)) { fallbackMapped = mapped; }
            offset = valueStart + ((attrLen + 3) & ~3);
        }

        return fallbackMapped;
    }

    public static (string Host, int Port) ParseStunUri(string? stunServerUri)
    {
        var raw = string.IsNullOrWhiteSpace(stunServerUri) ? DefaultStunServer : stunServerUri.Trim();
        if (raw.StartsWith("stun:", StringComparison.OrdinalIgnoreCase)) { raw = raw["stun:".Length..].TrimStart('/'); }
        var colon = raw.LastIndexOf(':');
        if (colon > 0 && int.TryParse(raw[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is > 0 and <= 65535)
        {
            return (raw[..colon], port);
        }

        return (raw.Length == 0 ? "stun.cloudflare.com" : raw, 3478);
    }

    public async Task<IPEndPoint?> DiscoverReflexiveEndpointAsync(
        string? stunServerUri = DefaultStunServer, int localBindPort = 0, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        try
        {
            return await QueryStunServerAsync(stunServerUri, localBindPort, timeout ?? TimeSpan.FromMilliseconds(1200), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or ObjectDisposedException)
        {
            if (ct.IsCancellationRequested) { throw; }
            return null;
        }
    }

    private static async Task<IPEndPoint?> QueryStunServerAsync(string? stunServerUri, int localBindPort, TimeSpan timeout, CancellationToken ct)
    {
        var (host, port) = ParseStunUri(stunServerUri);
        var addresses = await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
        var serverIp = addresses.FirstOrDefault(static ip => ip.AddressFamily == AddressFamily.InterNetwork) ?? addresses.FirstOrDefault();
        if (serverIp is null) { return null; }

        using var udp = new Socket(serverIp.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
        var anyIp = serverIp.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any;
        udp.Bind(new IPEndPoint(anyIp, localBindPort));
        var txId = RandomNumberGenerator.GetBytes(TransactionIdBytes);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        _ = await udp.SendToAsync(BuildBindingRequest(txId), SocketFlags.None, new IPEndPoint(serverIp, port), timeoutCts.Token).ConfigureAwait(false);
        var buf = new byte[512];
        var received = await udp.ReceiveFromAsync(buf, SocketFlags.None, new IPEndPoint(anyIp, 0), timeoutCts.Token).ConfigureAwait(false);
        return TryParseBindingResponse(buf.AsSpan(0, received.ReceivedBytes), txId, out var reflexive) ? reflexive : null;
    }

    private static bool TryParseAddressAttribute(ReadOnlySpan<byte> value, bool xor, ReadOnlySpan<byte> txId12, out IPEndPoint? endpoint)
    {
        endpoint = null;
        if (value.Length < 4) { return false; }
        var family = value[1];
        var rawPort = BinaryPrimitives.ReadUInt16BigEndian(value.Slice(2, 2));
        var port = xor ? (ushort)(rawPort ^ (ushort)(MagicCookie >> 16)) : rawPort;
        if (family == 0x01 && value.Length >= 8) { endpoint = DecodeIpv4Endpoint(value.Slice(4, 4), xor, port); return true; }
        if (family == 0x02 && value.Length >= 20) { endpoint = DecodeIpv6Endpoint(value.Slice(4, 16), xor, txId12, port); return true; }
        return false;
    }

    private static IPEndPoint DecodeIpv4Endpoint(ReadOnlySpan<byte> raw4, bool xor, ushort port)
    {
        Span<byte> ip = stackalloc byte[4];
        raw4.CopyTo(ip);
        if (xor)
        {
            Span<byte> cookie = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(cookie, MagicCookie);
            for (var i = 0; i < 4; i++) { ip[i] ^= cookie[i]; }
        }

        return new IPEndPoint(new IPAddress(ip), port);
    }

    private static IPEndPoint DecodeIpv6Endpoint(ReadOnlySpan<byte> raw16, bool xor, ReadOnlySpan<byte> txId12, ushort port)
    {
        Span<byte> ip = stackalloc byte[16];
        raw16.CopyTo(ip);
        if (xor)
        {
            Span<byte> mask = stackalloc byte[16];
            BinaryPrimitives.WriteUInt32BigEndian(mask[..4], MagicCookie);
            txId12.CopyTo(mask[4..]);
            for (var i = 0; i < 16; i++) { ip[i] ^= mask[i]; }
        }

        return new IPEndPoint(new IPAddress(ip), port);
    }
}
