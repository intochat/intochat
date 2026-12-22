using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace DigitalBrain.Engine.Serialization;

public static class CauseHasher
{
    private static readonly byte[] Separator = [0];

    public static CauseId FromSignal(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hasher.AppendData(Encoding.UTF8.GetBytes(SignalName.Of(signal)));
        hasher.AppendData(Separator);

        if (signal is ICanonicalSignal canonical)
        {
            canonical.WriteCanonical(hasher);
        }
        else
        {
            hasher.AppendData(Encoding.UTF8.GetBytes(signal.ToString()));
        }

        Span<byte> digest = stackalloc byte[32];
        _ = hasher.GetHashAndReset(digest);
        var raw = BinaryPrimitives.ReadUInt128BigEndian(digest[..16]);
        return new CauseId(raw == UInt128.Zero ? UInt128.One : raw);
    }
}
