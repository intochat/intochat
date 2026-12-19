using System.Buffers.Binary;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Connections;

internal interface IPcmAudioDecoder
{
    byte[] DecodeToMonoPcm16(DataContent data, int targetSampleRate);
}

internal static class DefaultPcmAudioFallback
{
    internal static byte[] Decode(DataContent data, IPcmAudioDecoder? registered, int targetSampleRate)
    {
        if (registered is not null) { return registered.DecodeToMonoPcm16(data, targetSampleRate); }
        var bytes = data.Data.ToArray();
        if (bytes.Length == 0) { return []; }
        if (data.MediaType.StartsWith("audio/pcm", StringComparison.OrdinalIgnoreCase)) { return bytes; }
        if (bytes.Length > 44 && bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) && bytes.AsSpan(8, 4).SequenceEqual("WAVE"u8))
        {
            var offset = 12;
            while (offset + 8 <= bytes.Length)
            {
                var size = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset + 4, 4));
                if (bytes.AsSpan(offset, 4).SequenceEqual("data"u8) && size >= 0 && offset + 8 + size <= bytes.Length)
                {
                    return bytes.AsSpan(offset + 8, size).ToArray();
                }
                offset += 8 + Math.Max(0, size);
            }
        }
        throw new NotSupportedException($"Unsupported audio media type '{data.MediaType}' without registered audio decoder.");
    }
}
