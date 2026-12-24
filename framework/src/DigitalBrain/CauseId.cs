using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using Orleans;

namespace DigitalBrain;

[GenerateSerializer, Immutable]
public readonly record struct CauseId([property: Id(0)] UInt128 Value) : IParsable<CauseId>
{
    public bool IsEmpty => Value == UInt128.Zero;

    public static CauseId New()
    {
        Span<byte> bytes = stackalloc byte[16];
        RandomNumberGenerator.Fill(bytes);
        var val = new UInt128(
            BitConverter.ToUInt64(bytes[..8]),
            BitConverter.ToUInt64(bytes[8..]));
        return val == UInt128.Zero ? new CauseId(UInt128.One) : new CauseId(val);
    }

    public static CauseId Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, provider, out var id) ? id : throw new FormatException($"'{s}' is not a valid CauseId.");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out CauseId result)
    {
        if (s is { Length: 32 }
            && UInt128.TryParse(s, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var raw)
            && raw != UInt128.Zero)
        {
            result = new CauseId(raw);
            return true;
        }

        result = default;
        return false;
    }

    public override string ToString() => IsEmpty ? string.Empty : Value.ToString("x32", CultureInfo.InvariantCulture);
}
