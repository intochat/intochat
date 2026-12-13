using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace IntoChat.OS.Host.Networking;

/// <summary>
/// Minimal RFC 5389 STUN Binding Request / <c>XOR-MAPPED-ADDRESS</c> (<c>0x0020</c>) reflexive UDP endpoint discoverer
/// and stateless peer-to-peer UDP hole-puncher.
/// Zero hardcoded third-party SaaS coordination servers: when no STUN servers are configured (air-gapped LAN / direct IP),
/// zero external packets are ever transmitted.
/// </summary>
public sealed class StunUdpHolePuncher
{
    public const ushort BindingRequestType = 0x0001;
    public const ushort BindingSuccessResponseType = 0x0101;
    public const uint MagicCookie = 0x2112A442;
    public const ushort AttrMappedAddress = 0x0001;
    public const ushort AttrXorMappedAddress = 0x0020;

    public static byte[] BuildBindingRequest(out byte[] transactionId12)
    {
        transactionId12 = RandomNumberGenerator.GetBytes(12);
        var packet = new byte[20];
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(0, 2), BindingRequestType);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2, 2), 0); // Message Length = 0
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(4, 4), MagicCookie);
        transactionId12.CopyTo(packet.AsSpan(8, 12));
        return packet;
    }

    public static IPEndPoint? TryParseBindingResponse(ReadOnlySpan<byte> packet, ReadOnlySpan<byte> expectedTransactionId12)
    {
        if (packet.Length < 20 || expectedTransactionId12.Length != 12)
        {
            return null;
        }

        var msgType = BinaryPrimitives.ReadUInt16BigEndian(packet[0..2]);
        var msgLen = BinaryPrimitives.ReadUInt16BigEndian(packet[2..4]);
        var cookie = BinaryPrimitives.ReadUInt32BigEndian(packet[4..8]);
        if (msgType != BindingSuccessResponseType
            || cookie != MagicCookie
            || packet.Length < 20 + msgLen
            || !packet.Slice(8, 12).SequenceEqual(expectedTransactionId12))
        {
            return null;
        }

        var cursor = 20;
        var end = 20 + msgLen;
        IPEndPoint? fallbackMapped = null;

        while (cursor + 4 <= end)
        {
            var attrType = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(cursor, 2));
            var attrLen = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(cursor + 2, 2));
            cursor += 4;
            if (cursor + attrLen > end)
            {
                break;
            }

            var val = packet.Slice(cursor, attrLen);
            if (attrType == AttrXorMappedAddress && TryDecodeXorMappedAddress(val, packet.Slice(4, 16), out var xorEp))
            {
                return xorEp;
            }

            if (attrType == AttrMappedAddress && TryDecodePlainMappedAddress(val, out var plainEp))
            {
                fallbackMapped = plainEp;
            }

            // Attributes are padded to 4-byte boundaries
            cursor += (attrLen + 3) & ~3;
        }

        return fallbackMapped;
    }

    public async Task<IPEndPoint?> DiscoverReflexiveEndpointAsync(
        Socket udpSocket,
        IPEndPoint? stunServer,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(udpSocket);
        if (stunServer is null)
        {
            return null;
        }

        var request = BuildBindingRequest(out var txId);
        await udpSocket.SendToAsync(request, SocketFlags.None, stunServer, ct).ConfigureAwait(false);

        var recvBuf = new byte[512];
        var result = await udpSocket.ReceiveFromAsync(recvBuf, SocketFlags.None, stunServer, ct).ConfigureAwait(false);
        return TryParseBindingResponse(recvBuf.AsSpan(0, result.ReceivedBytes), txId);
    }

    private static bool TryDecodeXorMappedAddress(ReadOnlySpan<byte> val, ReadOnlySpan<byte> magicPlusTxId16, out IPEndPoint? endpoint)
    {
        endpoint = null;
        if (val.Length < 8)
        {
            return false;
        }

        var family = val[1];
        var xPort = BinaryPrimitives.ReadUInt16BigEndian(val[2..4]);
        var port = xPort ^ (ushort)(MagicCookie >> 16);

        if (family == 0x01 && val.Length >= 8)
        {
            Span<byte> ipv4 = stackalloc byte[4];
            for (var i = 0; i < 4; i++)
            {
                ipv4[i] = (byte)(val[4 + i] ^ magicPlusTxId16[i]);
            }

            endpoint = new IPEndPoint(new IPAddress(ipv4), port);
            return true;
        }

        if (family == 0x02 && val.Length >= 20)
        {
            Span<byte> ipv6 = stackalloc byte[16];
            for (var i = 0; i < 16; i++)
            {
                ipv6[i] = (byte)(val[4 + i] ^ magicPlusTxId16[i]);
            }

            endpoint = new IPEndPoint(new IPAddress(ipv6), port);
            return true;
        }

        return false;
    }

    private static bool TryDecodePlainMappedAddress(ReadOnlySpan<byte> val, out IPEndPoint? endpoint)
    {
        endpoint = null;
        if (val.Length < 8)
        {
            return false;
        }

        var family = val[1];
        var port = BinaryPrimitives.ReadUInt16BigEndian(val[2..4]);
        if (family == 0x01 && val.Length >= 8)
        {
            endpoint = new IPEndPoint(new IPAddress(val[4..8]), port);
            return true;
        }

        if (family == 0x02 && val.Length >= 20)
        {
            endpoint = new IPEndPoint(new IPAddress(val[4..20]), port);
            return true;
        }

        return false;
    }
}
