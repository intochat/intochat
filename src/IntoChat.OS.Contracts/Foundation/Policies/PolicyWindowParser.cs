using System.Globalization;

namespace DigitalBrain.Limits;

internal static class PolicyWindowParser
{
    private static readonly TimeSpan MinimumRollingSpan = PolicyWindow.MinimumRollingSpan;

    public static PolicyWindow Parse(string window)
    {
        if (string.IsNullOrWhiteSpace(window)) { throw new PolicyGrammarException("grammar: window must not be empty."); }
        var trimmed = window.Trim();
        if (string.Equals(trimmed, nameof(PolicyWindowKind.None), StringComparison.OrdinalIgnoreCase)) { return new(PolicyWindowKind.None, null); }
        if (string.Equals(trimmed, nameof(PolicyWindowKind.Day), StringComparison.OrdinalIgnoreCase)) { return new(PolicyWindowKind.Day, null); }
        if (string.Equals(trimmed, nameof(PolicyWindowKind.Week), StringComparison.OrdinalIgnoreCase)) { return new(PolicyWindowKind.Week, null); }
        if (string.Equals(trimmed, nameof(PolicyWindowKind.Month), StringComparison.OrdinalIgnoreCase)) { return new(PolicyWindowKind.Month, null); }
        if (trimmed.StartsWith("Rolling", StringComparison.OrdinalIgnoreCase)) { return ParseRolling(window, trimmed["Rolling".Length..].Trim()); }
        throw new PolicyGrammarException($"grammar: unknown window '{window}'.");
    }

    private static PolicyWindow ParseRolling(string window, string rest)
    {
        if (rest.StartsWith(':') || rest.StartsWith('=')) { rest = rest[1..].Trim(); }
        else if (rest.StartsWith('(') && rest.EndsWith(')') && rest.Length >= 2) { rest = rest[1..^1].Trim(); }
        if (!TryParseSpan(rest, out var span) || span < MinimumRollingSpan)
        {
            throw new PolicyGrammarException($"grammar: rolling window '{window}' must specify a TimeSpan of at least one hour.");
        }
        return new PolicyWindow(PolicyWindowKind.Rolling, span);
    }

    private static bool TryParseSpan(string text, out TimeSpan span)
    {
        span = default;
        if (string.IsNullOrWhiteSpace(text)) { return false; }
        if (TimeSpan.TryParse(text, CultureInfo.InvariantCulture, out span)) { return true; }
        if (text.Length < 2 || !double.TryParse(text[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value <= 0) { return false; }
        span = char.ToLowerInvariant(text[^1]) switch
        {
            'h' => TimeSpan.FromHours(value),
            'm' => TimeSpan.FromMinutes(value),
            'd' => TimeSpan.FromDays(value),
            _ => default,
        };
        return span > TimeSpan.Zero;
    }

    public static string Render(PolicyWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return window.Kind switch
        {
            PolicyWindowKind.None => "call",
            PolicyWindowKind.Day => "day",
            PolicyWindowKind.Week => "week",
            PolicyWindowKind.Month => "month",
            PolicyWindowKind.Rolling when window.Span is { } span && span >= MinimumRollingSpan => $"rolling {span.ToString("c", CultureInfo.InvariantCulture)}",
            PolicyWindowKind.Rolling => throw new PolicyGrammarException("grammar: rolling window must specify a TimeSpan of at least one hour."),
            _ => throw new PolicyGrammarException($"grammar: unknown window kind '{window.Kind}'."),
        };
    }
}
