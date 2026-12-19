using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace IntoChat.OS.Modules.Infrastructure.Common;

internal static class SqlCellFormatter
{
    public const decimal MaxSafeJsonInteger = 9007199254740991m;

    public static bool IsSafeJsonInteger(decimal value)
        => value == decimal.Truncate(value) && decimal.Abs(value) <= MaxSafeJsonInteger;

    public static bool IsSafeJsonInteger(BigInteger value)
        => BigInteger.Abs(value) <= (BigInteger)MaxSafeJsonInteger;

    public static int SignificantDigits(decimal value)
    {
        var digits = decimal.Abs(value).ToString(CultureInfo.InvariantCulture).Replace(".", string.Empty, StringComparison.Ordinal).Trim('0');
        return digits.Length;
    }

    public static bool HasExcessivePrecision(decimal value)
        => value != 0m && SignificantDigits(value) > 15;

    public static string QuoteJsonString(string value)
        => JsonSerializer.Serialize(value, InfrastructureJsonContext.Default.String);

    public static string FormatScalarJson(object? value) => value switch
    {
        null or DBNull => "null",
        bool b => b ? "true" : "false",
        string s => QuoteJsonString(s),
        char c => QuoteJsonString(c.ToString()),
        Guid g => QuoteJsonString(g.ToString()),
        byte[] bytes => QuoteJsonString(Convert.ToBase64String(bytes)),
        sbyte or byte or short or ushort or int or uint => Convert.ToString(value, CultureInfo.InvariantCulture)!,
        long l => Math.Abs(l) <= (long)MaxSafeJsonInteger ? l.ToString(CultureInfo.InvariantCulture) : QuoteJsonString(l.ToString(CultureInfo.InvariantCulture)),
        ulong ul => ul <= (ulong)MaxSafeJsonInteger ? ul.ToString(CultureInfo.InvariantCulture) : QuoteJsonString(ul.ToString(CultureInfo.InvariantCulture)),
        decimal m => Math.Abs(m) <= MaxSafeJsonInteger && !HasExcessivePrecision(m) ? m.ToString(CultureInfo.InvariantCulture) : QuoteJsonString(m.ToString(CultureInfo.InvariantCulture)),
        BigInteger bi => IsSafeJsonInteger(bi) ? bi.ToString(CultureInfo.InvariantCulture) : QuoteJsonString(bi.ToString(CultureInfo.InvariantCulture)),
        float f => float.IsFinite(f) ? f.ToString("R", CultureInfo.InvariantCulture) : QuoteJsonString(f.ToString(CultureInfo.InvariantCulture)),
        double d => double.IsFinite(d) ? d.ToString("R", CultureInfo.InvariantCulture) : QuoteJsonString(d.ToString(CultureInfo.InvariantCulture)),
        DateTimeOffset dto => QuoteJsonString(dto.ToString("O", CultureInfo.InvariantCulture)),
        DateTime dt => QuoteJsonString((dt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : dt.ToUniversalTime()).ToString("O", CultureInfo.InvariantCulture)),
        DateOnly d => QuoteJsonString(d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
        TimeOnly t => QuoteJsonString(t.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture)),
        TimeSpan ts => QuoteJsonString(ts.ToString("c", CultureInfo.InvariantCulture)),
        _ => QuoteJsonString(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty),
    };
}
