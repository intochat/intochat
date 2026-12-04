using System.Buffers.Binary;

namespace IntoChat.OS.Modules.AI.Voice.Huddle;

internal static class HuddleWireFrame
{
    public const int HeaderBytes = 7; // [1B frameType][2B participantSlot][4B seq]
    public const byte FrameTypeOpusAudio = 1;
    public const byte FrameTypePcm16Tap = 2;
    public const byte FrameTypeControlJson = 3;

    public static byte[] Encode(byte frameType, ushort participantSlot, uint seq, ReadOnlySpan<byte> payload)
    {
        var buffer = new byte[HeaderBytes + payload.Length];
        buffer[0] = frameType;
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(1, 2), participantSlot);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(3, 4), seq);
        payload.CopyTo(buffer.AsSpan(HeaderBytes));
        return buffer;
    }

    public static bool TryDecode(
        ReadOnlySpan<byte> buffer,
        out byte frameType,
        out ushort participantSlot,
        out uint seq,
        out ReadOnlySpan<byte> payload)
    {
        if (buffer.Length < HeaderBytes)
        {
            frameType = 0;
            participantSlot = 0;
            seq = 0;
            payload = default;
            return false;
        }

        frameType = buffer[0];
        participantSlot = BinaryPrimitives.ReadUInt16BigEndian(buffer.Slice(1, 2));
        seq = BinaryPrimitives.ReadUInt32BigEndian(buffer.Slice(3, 4));
        payload = buffer.Slice(HeaderBytes);
        return true;
    }
}
