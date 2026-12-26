using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace IntoChat.Sdk.Identity;

public readonly partial record struct Handle : IParsable<Handle>
{
    public string Value { get; }

    private Handle(string value) => Value = value;

    public static string Normalize(string? raw)
        => raw?.Trim().TrimStart('@').Trim().ToLowerInvariant() ?? string.Empty;

    public static bool IsValid(string? raw)
        => raw is not null && Pattern().IsMatch(raw);

    public static Handle Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, out var handle) ? handle : throw new FormatException($"Invalid handle '{s}'.");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out Handle result)
        => TryParse(s, out result);

    public static bool TryParse(string? raw, out Handle handle)
    {
        var normalized = Normalize(raw);
        if (!Pattern().IsMatch(normalized))
        {
            handle = default;
            return false;
        }

        handle = new Handle(normalized);
        return true;
    }

    public override string ToString() => Value ?? string.Empty;

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{2,31}$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
