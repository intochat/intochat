using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain.Engine.Thinking;

namespace DigitalBrain.Engine.Serialization;

public static class CauseHasher
{
    public static CauseId FromSignal(Signal signal, EngineJsonCodec? codec = null)
    {
        ArgumentNullException.ThrowIfNull(signal);
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hasher.AppendData(Encoding.UTF8.GetBytes(SignalName.Of(signal)));

        if (codec is not null && codec.Options.TryGetTypeInfo(signal.GetType(), out var typeInfo))
        {
            hasher.AppendData(JsonSerializer.SerializeToUtf8Bytes(signal, typeInfo));
        }
        else
        {
            hasher.AppendData(Encoding.UTF8.GetBytes(signal.ToString()));
            if (signal is IVectorSignal vectorSignal)
            {
                hasher.AppendData(MemoryMarshal.AsBytes(vectorSignal.Vector384.Span));
            }
        }

        Span<byte> digest = stackalloc byte[32];
        _ = hasher.GetHashAndReset(digest);
        var raw = BinaryPrimitives.ReadUInt128BigEndian(digest[..16]);
        return new CauseId(raw == UInt128.Zero ? UInt128.One : raw);
    }
}
