using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace DigitalBrain;

public readonly record struct CauseId(UInt128 Value) : IParsable<CauseId>
{
    public bool IsEmpty => Value == UInt128.Zero;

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
