using DigitalBrain.Rules;

namespace IntoChat.OS.Apps.DevUI;

internal static class DevUiRouteParser
{
    public const string DefaultRuntimeBase = "/devui/";
    public const string DefaultOrleansBase = "/orleans";

    public static string? ResolveCanonicalSection(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var slug = raw.Trim().TrimStart('#').Trim('/').ToLowerInvariant();
        return slug switch
        {
            "runtime" or "devui" or "console" => "runtime",
            "overview" or "dashboard" or "orleans" => "overview",
            "grains" or "grain" => "grains",
            "silos" or "silo" => "silos",
            "reminders" or "reminder" => "reminders",
            _ => null,
        };
    }

    public static string FormatSectionLabel(string section) => section switch
    {
        "runtime" => "Runtime",
        "overview" => "Orleans Overview",
        "grains" => "Orleans Grains",
        "silos" => "Orleans Silos",
        "reminders" => "Orleans Reminders",
        _ => "Runtime",
    };

    public static bool TryNormalizeDashboardBase(string? candidate, out string? normalized)
    {
        normalized = null;
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        var trimmed = candidate.Trim();
        if (IsRuntimePath(trimmed))
        {
            normalized = DefaultRuntimeBase;
            return true;
        }

        if (IsOrleansPath(trimmed))
        {
            normalized = DefaultOrleansBase;
            return true;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrWhiteSpace(uri.Host)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            return false;
        }

        var path = uri.AbsolutePath.TrimEnd('/');
        normalized = string.IsNullOrEmpty(path)
            ? $"{uri.GetLeftPart(UriPartial.Authority)}{DefaultOrleansBase}"
            : $"{uri.GetLeftPart(UriPartial.Authority)}{path}";
        return true;
    }

    public static bool IsValidGrainFilter(string? grainFilter)
    {
        if (string.IsNullOrWhiteSpace(grainFilter))
        {
            return false;
        }

        var trimmed = grainFilter.Trim();
        if (trimmed.Length is < 1 or > 128)
        {
            return false;
        }

        var hasLetterOrDigit = false;
        foreach (var ch in trimmed)
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                hasLetterOrDigit = true;
                continue;
            }

            if (ch is not ('_' or '-' or '.' or ':' or '+' or '`'))
            {
                return false;
            }
        }

        return hasLetterOrDigit;
    }

    public static bool IsRuntimePath(string? raw)
        => string.Equals(raw?.Trim(), "/devui", StringComparison.OrdinalIgnoreCase)
            || string.Equals(raw?.Trim(), DefaultRuntimeBase, StringComparison.OrdinalIgnoreCase);

    public static bool IsOrleansPath(string? raw)
        => string.Equals(raw?.Trim(), DefaultOrleansBase, StringComparison.OrdinalIgnoreCase)
            || string.Equals(raw?.Trim(), "/orleans/", StringComparison.OrdinalIgnoreCase);

    public static string NormalizeDashboardBaseOrFallback(string? raw, string fallback)
        => TryNormalizeDashboardBase(raw, out var normalized) ? normalized! : fallback;

    public static void ClassifyRouteOrInput(
        string rawRoute,
        out string? routeSection,
        out string? effectiveGrainFilter,
        List<Rule> rules,
        Func<string?, Rule> validGrainFilterRule)
    {
        routeSection = null;
        effectiveGrainFilter = null;
        var clean = rawRoute.Trim();
        if (clean.Length == 0) { return; }
        if (IsRuntimePath(clean)) { routeSection = "runtime"; return; }

        clean = StripOrleansPrefix(clean, out var isRootOrleans);
        if (isRootOrleans) { routeSection = "overview"; return; }
        if (clean.Length == 0) { return; }
        if (ResolveCanonicalSection(clean) is { } canonical) { routeSection = canonical; return; }

        const string grainsPrefix = "grains/";
        routeSection = "grains";
        effectiveGrainFilter = clean.StartsWith(grainsPrefix, StringComparison.OrdinalIgnoreCase)
            ? clean[grainsPrefix.Length..].Trim('/')
            : clean;
        rules.Add(validGrainFilterRule(effectiveGrainFilter));
    }

    private static string StripOrleansPrefix(string clean, out bool isRootOrleans)
    {
        isRootOrleans = false;
        var hashIdx = clean.IndexOf('#', StringComparison.Ordinal);
        if (hashIdx >= 0)
        {
            return clean[(hashIdx + 1)..].Trim('/');
        }

        if (clean.StartsWith("/orleans/", StringComparison.OrdinalIgnoreCase))
        {
            return clean["/orleans/".Length..].Trim('/');
        }

        if (string.Equals(clean, "/orleans", StringComparison.OrdinalIgnoreCase))
        {
            isRootOrleans = true;
            return string.Empty;
        }

        return clean.Trim('/');
    }
}
