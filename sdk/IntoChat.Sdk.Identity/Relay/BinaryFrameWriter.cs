using IntoChat.Sdk.Identity.Keys;
using IntoChat.Invocation;
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace IntoChat.Sdk.Identity.Relay;

internal static class BinaryFrameWriter
{
    public static void WriteLengthPrefixed(byte[] destination, ref int offset, ReadOnlySpan<byte> value)
    {
        BinaryPrimitives.WriteInt32BigEndian(destination.AsSpan(offset, 4), value.Length);
        offset += 4;
        value.CopyTo(destination.AsSpan(offset));
        offset += value.Length;
    }

    public static void WriteFixed(byte[] destination, ref int offset, ReadOnlySpan<byte> value)
    {
        value.CopyTo(destination.AsSpan(offset));
        offset += value.Length;
    }

    public static ReadOnlySpan<byte> ReadLengthPrefixed(ReadOnlySpan<byte> source, ref int offset, int maxLength, string fieldName)
    {
        if (offset + 4 > source.Length)
        {
            throw new CryptographicException($"{fieldName} length prefix is truncated.");
        }
        var length = BinaryPrimitives.ReadInt32BigEndian(source.Slice(offset, 4));
        offset += 4;
        if (length < 0 || length > maxLength || offset + length > source.Length)
        {
            throw new CryptographicException($"{fieldName} length is invalid or truncated.");
        }
        var slice = source.Slice(offset, length);
        offset += length;
        return slice;
    }

    public static ReadOnlySpan<byte> ReadFixed(ReadOnlySpan<byte> source, ref int offset, int length, string fieldName)
    {
        if (offset + length > source.Length)
        {
            throw new CryptographicException($"{fieldName} is truncated.");
        }
        var slice = source.Slice(offset, length);
        offset += length;
        return slice;
    }
}
