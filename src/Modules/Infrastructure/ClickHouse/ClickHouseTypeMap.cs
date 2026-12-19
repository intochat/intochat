namespace IntoChat.OS.Modules.ClickHouse;

internal static class ClickHouseTypeMap
{
    public const string Text = "text";
    public const string Number = "number";
    public const string Date = "date";
    public const string Boolean = "boolean";

    public static string ToTableType(string clickHouseType)
    {
        var core = Unwrap(clickHouseType);
        if (core.Equals("Bool", StringComparison.Ordinal)) { return Boolean; }
        if (core.StartsWith("Date32", StringComparison.Ordinal) || core.Equals("Date", StringComparison.Ordinal)) { return Date; }
        if (core.StartsWith("Int", StringComparison.Ordinal)
            || core.StartsWith("UInt", StringComparison.Ordinal)
            || core.StartsWith("Float", StringComparison.Ordinal)
            || core.StartsWith("Decimal", StringComparison.Ordinal))
        {
            return Number;
        }
        return Text;
    }

    public static bool IsCategorical(string clickHouseType)
    {
        var core = Unwrap(clickHouseType);
        return core.StartsWith("LowCardinality", StringComparison.Ordinal)
            || core.StartsWith("Enum", StringComparison.Ordinal)
            || core.Equals("Bool", StringComparison.Ordinal);
    }

    public static string Unwrap(string clickHouseType)
    {
        var current = clickHouseType.Trim();
        while (TryUnwrapWrapper(current, "Nullable(", out var inner)
            || TryUnwrapWrapper(current, "LowCardinality(", out inner))
        {
            current = inner;
        }
        return current;
    }

    private static bool TryUnwrapWrapper(string value, string prefix, out string inner)
    {
        if (value.StartsWith(prefix, StringComparison.Ordinal) && value.EndsWith(')'))
        {
            inner = value[prefix.Length..^1].Trim();
            return true;
        }
        inner = value;
        return false;
    }
}
