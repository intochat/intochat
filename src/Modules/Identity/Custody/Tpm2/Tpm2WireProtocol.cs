using System.Buffers.Binary;
using System.Security.Cryptography;

namespace IntoChat.OS.Host.Custody.Tpm2;

internal static class Tpm2WireProtocol
{
    internal static void WritePcrSelectionSha256(ref TpmBufferWriter writer, ReadOnlySpan<int> pcrIndices)
    {
        Span<byte> bitmap = stackalloc byte[3];
        bitmap.Clear();
        foreach (var idx in pcrIndices)
        {
            if (idx is < 0 or > 23)
            {
                throw new ArgumentOutOfRangeException(nameof(pcrIndices), $"PCR index {idx} is outside 0..23.");
            }

            bitmap[idx / 8] |= (byte)(1 << (idx % 8));
        }

        writer.WriteUInt32(1);
        writer.WriteUInt16(Tpm2DeviceClient.AlgSha256);
        writer.WriteByte(3);
        writer.WriteBytes(bitmap);
    }

    internal static void WriteEmptyPasswordAuthArea(ref TpmBufferWriter writer)
    {
        writer.WriteUInt32(9);
        writer.WriteUInt32(TpmHandle.RsPw.Value);
        writer.WriteUInt16(0);
        writer.WriteByte(0x01);
        writer.WriteUInt16(0);
    }

    internal static void WritePolicySessionAuthArea(ref TpmBufferWriter writer, TpmHandle session, bool continueSession)
    {
        writer.WriteUInt32(9);
        writer.WriteUInt32(session.Value);
        writer.WriteUInt16(0);
        writer.WriteByte(continueSession ? (byte)0x01 : (byte)0x00);
        writer.WriteUInt16(0);
    }

    internal static void WriteHeader(Span<byte> buffer, ushort tag, uint size, uint commandCode)
    {
        BinaryPrimitives.WriteUInt16BigEndian(buffer[0..2], tag);
        BinaryPrimitives.WriteUInt32BigEndian(buffer[2..6], size);
        BinaryPrimitives.WriteUInt32BigEndian(buffer[6..10], commandCode);
    }

    internal static uint ReadResponseCode(ReadOnlySpan<byte> response)
    {
        if (response.Length < 10)
        {
            throw new Tpm2CustodyException(Tpm2DiagnosticCode.ProtocolError, "Truncated TPM 2.0 response header.");
        }

        return BinaryPrimitives.ReadUInt32BigEndian(response[6..10]);
    }
}

internal struct TpmBufferWriter(int initialCapacity)
{
    private readonly byte[] _buffer = new byte[initialCapacity];
    private int _position = 0;

    public readonly int Position => _position;
    public readonly ReadOnlySpan<byte> WrittenSpan => _buffer.AsSpan(0, _position);

    public void WriteByte(byte value) => _buffer[_position++] = value;

    public void WriteUInt16(ushort value)
    {
        BinaryPrimitives.WriteUInt16BigEndian(_buffer.AsSpan(_position, 2), value);
        _position += 2;
    }

    public void WriteUInt32(uint value)
    {
        BinaryPrimitives.WriteUInt32BigEndian(_buffer.AsSpan(_position, 4), value);
        _position += 4;
    }

    public void WriteUInt64(ulong value)
    {
        BinaryPrimitives.WriteUInt64BigEndian(_buffer.AsSpan(_position, 8), value);
        _position += 8;
    }

    public void WriteBytes(ReadOnlySpan<byte> bytes)
    {
        bytes.CopyTo(_buffer.AsSpan(_position, bytes.Length));
        _position += bytes.Length;
    }

    public void WriteTPM2B(ReadOnlySpan<byte> payload)
    {
        WriteUInt16((ushort)payload.Length);
        WriteBytes(payload);
    }

    public readonly void ZeroSlice(int offset, int length)
    {
        if (length > 0 && offset >= 0 && offset + length <= _buffer.Length)
        {
            CryptographicOperations.ZeroMemory(_buffer.AsSpan(offset, length));
        }
    }
}

internal ref struct TpmBufferReader(ReadOnlySpan<byte> span)
{
    private readonly ReadOnlySpan<byte> _span = span;
    private int _position = 0;

    public byte ReadByte()
    {
        if (_position + 1 > _span.Length)
        {
            throw new Tpm2CustodyException(Tpm2DiagnosticCode.ProtocolError, "Unexpected end of TPM 2.0 response buffer.");
        }

        return _span[_position++];
    }

    public ushort ReadUInt16()
    {
        if (_position + 2 > _span.Length)
        {
            throw new Tpm2CustodyException(Tpm2DiagnosticCode.ProtocolError, "Unexpected end of TPM 2.0 response buffer.");
        }

        var v = BinaryPrimitives.ReadUInt16BigEndian(_span.Slice(_position, 2));
        _position += 2;
        return v;
    }

    public uint ReadUInt32()
    {
        if (_position + 4 > _span.Length)
        {
            throw new Tpm2CustodyException(Tpm2DiagnosticCode.ProtocolError, "Unexpected end of TPM 2.0 response buffer.");
        }

        var v = BinaryPrimitives.ReadUInt32BigEndian(_span.Slice(_position, 4));
        _position += 4;
        return v;
    }

    public ReadOnlySpan<byte> ReadBytes(int length)
    {
        if (length < 0 || _position + length > _span.Length)
        {
            throw new Tpm2CustodyException(Tpm2DiagnosticCode.ProtocolError, "Unexpected end of TPM 2.0 response buffer.");
        }

        var s = _span.Slice(_position, length);
        _position += length;
        return s;
    }

    public ReadOnlySpan<byte> ReadTPM2B() => ReadBytes(ReadUInt16());
}
