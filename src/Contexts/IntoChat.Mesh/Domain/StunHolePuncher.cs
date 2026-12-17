using System.Buffers.Binary;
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
        if (transactionId12.Length != TransactionIdBytes)
        {
            throw new ArgumentException("STUN transaction ID must be 12 bytes.", nameof(transactionId12));
        }

        var packet = new byte[HeaderBytes];
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(0, 2), BindingRequestType);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2, 2), 0);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(4, 4), MagicCookie);
        transactionId12.CopyTo(packet.AsSpan(8, TransactionIdBytes));
        return packet;
    }

    public static bool TryParseBindingResponse(
        ReadOnlySpan<byte> packet,
        ReadOnlySpan<byte> expectedTransactionId12,
        out IPEndPoint? reflexiveEndpoint)
    {
        reflexiveEndpoint = null;
        if (expectedTransactionId12.Length != TransactionIdBytes || packet.Length < HeaderBytes)
        {
            return false;
        }

        var msgType = BinaryPrimitives.ReadUInt16BigEndian(packet[..2]);
        var msgLen = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(2, 2));
        var cookie = BinaryPrimitives.ReadUInt32BigEndian(packet.Slice(4, 4));
        if (msgType != BindingSuccessResponseType
            || cookie != MagicCookie
            || (msgLen & 0x03) != 0
            || packet.Length < HeaderBytes + msgLen
            || !packet.Slice(8, TransactionIdBytes).SequenceEqual(expectedTransactionId12))
        {
            return false;
        }

        IPEndPoint? fallbackMapped = null;
        var offset = HeaderBytes;
        var limit = HeaderBytes + msgLen;
        while (offset + 4 <= limit)
        {
            var attrType = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset, 2));
            var attrLen = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset + 2, 2));
            var valueStart = offset + 4;
            if (valueStart + attrLen > limit)
            {
                return false;
            }

            var attrValue = packet.Slice(valueStart, attrLen);
            if (attrType == AttrXorMappedAddress && TryParseAddressAttribute(attrValue, xor: true, expectedTransactionId12, out var xorEp))
            {
                reflexiveEndpoint = xorEp;
                return true;
            }

            if (attrType == AttrMappedAddress && fallbackMapped is null && TryParseAddressAttribute(attrValue, xor: false, expectedTransactionId12, out var mappedEp))
            {
                fallbackMapped = mappedEp;
            }

            var padded = (attrLen + 3) & ~3;
            offset = valueStart + padded;
        }

        reflexiveEndpoint = fallbackMapped;
        return reflexiveEndpoint is not null;
    }

    public static (string Host, int Port) ParseStunUri(string? stunServerUri)
    {
        var raw = string.IsNullOrWhiteSpace(stunServerUri) ? DefaultStunServer : stunServerUri.Trim();
        if (raw.StartsWith("stun:", StringComparison.OrdinalIgnoreCase))
        {
            raw = raw["stun:".Length..].TrimStart('/');
        }

        var colon = raw.LastIndexOf(':');
        if (colon > 0 && int.TryParse(raw[(colon + 1)..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var port) && port is > 0 and <= 65535)
        {
            return (raw[..colon], port);
        }

        return (raw.Length == 0 ? "stun.cloudflare.com" : raw, 3478);
    }

    public async Task<IPEndPoint?> DiscoverReflexiveEndpointAsync(
        string? stunServerUri = DefaultStunServer,
        int localBindPort = 0,
        TimeSpan? timeout = null,
        CancellationToken ct = default)
    {
        try
        {
            var (host, port) = ParseStunUri(stunServerUri);
            var addresses = await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
            var serverIp = addresses.FirstOrDefault(static ip => ip.AddressFamily == AddressFamily.InterNetwork)
                ?? addresses.FirstOrDefault();
            if (serverIp is null)
            {
                return null;
            }

            using var udp = new Socket(serverIp.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            udp.Bind(new IPEndPoint(serverIp.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, localBindPort));

            var txId = RandomNumberGenerator.GetBytes(TransactionIdBytes);
            var req = BuildBindingRequest(txId);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeout ?? TimeSpan.FromMilliseconds(1200));

            await udp.SendToAsync(req, SocketFlags.None, new IPEndPoint(serverIp, port), timeoutCts.Token).ConfigureAwait(false);

            var buf = new byte[512];
            EndPoint remote = new IPEndPoint(serverIp.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, 0);
            var received = await udp.ReceiveFromAsync(buf, SocketFlags.None, remote, timeoutCts.Token).ConfigureAwait(false);
            return TryParseBindingResponse(buf.AsSpan(0, received.ReceivedBytes), txId, out var reflexive) ? reflexive : null;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or ObjectDisposedException)
        {
            if (ct.IsCancellationRequested)
            {
                throw;
            }

            return null;
        }
    }

    private static bool TryParseAddressAttribute(
        ReadOnlySpan<byte> value,
        bool xor,
        ReadOnlySpan<byte> txId12,
        out IPEndPoint? endpoint)
    {
        endpoint = null;
        if (value.Length < 4)
        {
            return false;
        }

        var family = value[1];
        var rawPort = BinaryPrimitives.ReadUInt16BigEndian(value.Slice(2, 2));
        var port = xor ? (ushort)(rawPort ^ (ushort)(MagicCookie >> 16)) : rawPort;

        if (family == 0x01 && value.Length >= 8)
        {
            Span<byte> ipv4 = stackalloc byte[4];
            value.Slice(4, 4).CopyTo(ipv4);
            if (xor)
            {
                Span<byte> cookieBytes = stackalloc byte[4];
                BinaryPrimitives.WriteUInt32BigEndian(cookieBytes, MagicCookie);
                for (var i = 0; i < 4; i++)
                {
                    ipv4[i] ^= cookieBytes[i];
                }
            }

            endpoint = new IPEndPoint(new IPAddress(ipv4), port);
            return true;
        }

        if (family == 0x02 && value.Length >= 20)
        {
            Span<byte> ipv6 = stackalloc byte[16];
            value.Slice(4, 16).CopyTo(ipv6);
            if (xor)
            {
                Span<byte> mask = stackalloc byte[16];
                BinaryPrimitives.WriteUInt32BigEndian(mask[..4], MagicCookie);
                txId12.CopyTo(mask[4..]);
                for (var i = 0; i < 16; i++)
                {
                    ipv6[i] ^= mask[i];
                }
            }

            endpoint = new IPEndPoint(new IPAddress(ipv6), port);
            return true;
        }

        return false;
    }
}
