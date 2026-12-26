using IntoChat.Rules;
using IntoChat.Sdk.Sandbox.Rules;

namespace IntoChat.Aspire.Screens;

internal static class AspireAppStateRouting
{
    public static bool TryNormalizeBaseUrl(string? candidate, out string? normalized)
    {
        normalized = null;
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        foreach (var part in candidate.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (TryNormalizeUriPart(part, out normalized))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryNormalizeUriPart(string part, out string? normalized)
    {
        normalized = null;
        if (!Uri.TryCreate(part, UriKind.Absolute, out var uri)) { return false; }
        if ((uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrWhiteSpace(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            return false;
        }

        var path = uri.AbsolutePath.TrimEnd('/');
        normalized = string.IsNullOrEmpty(path) ? uri.GetLeftPart(UriPartial.Authority) : $"{uri.GetLeftPart(UriPartial.Authority)}{path}";
        return true;
    }

    public static bool IsValidTraceId(string? traceId)
    {
        var trimmed = traceId?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length is < 8 or > 64) { return false; }

        var hasNonZero = false;
        foreach (var ch in trimmed)
        {
            if (!(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_')) { return false; }
            if (ch != '0' && ch != '-') { hasNonZero = true; }
        }

        return hasNonZero;
    }

    public static bool IsHexTraceId(string? traceId)
    {
        var trimmed = traceId?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length is < 8 or > 64) { return false; }

        var hasNonZero = false;
        foreach (var ch in trimmed)
        {
            if (!Uri.IsHexDigit(ch)) { return false; }
            if (ch != '0') { hasNonZero = true; }
        }

        return hasNonZero;
    }

    public static void ClassifyRouteOrInput(string rawRoute, out string? routeSection, out string? effectiveTraceId, List<Rule> rules)
    {
        routeSection = null;
        effectiveTraceId = null;
        var trimmed = rawRoute.Trim();
        if (trimmed.Length == 0) { return; }
        if (AspireAppState.ResolveCanonicalSection(trimmed) is { } canonical) { routeSection = canonical; return; }

        var stripped = trimmed.TrimStart('#').TrimStart('/');
        const string detailPrefix = "traces/detail/";
        if (stripped.StartsWith(detailPrefix, StringComparison.OrdinalIgnoreCase))
        {
            ClassifyTraceOrFlowId(stripped[detailPrefix.Length..].Trim('/'), out routeSection, out effectiveTraceId, rules);
            return;
        }

        if (stripped.StartsWith("trace/", StringComparison.OrdinalIgnoreCase) || stripped.StartsWith("trace:", StringComparison.OrdinalIgnoreCase))
        {
            ClassifyTraceOrFlowId(stripped[6..].Trim(), out routeSection, out effectiveTraceId, rules);
            return;
        }

        ClassifyTraceOrFlowId(trimmed, out routeSection, out effectiveTraceId, rules);
    }

    public static void ClassifyTraceOrFlowId(string rawCandidate, out string? routeSection, out string? effectiveTraceId, List<Rule> rules)
    {
        routeSection = null;
        effectiveTraceId = null;
        var clean = rawCandidate.Trim();
        if (clean.StartsWith("trace:", StringComparison.OrdinalIgnoreCase) || clean.StartsWith("trace/", StringComparison.OrdinalIgnoreCase))
        {
            clean = clean[6..].Trim();
        }

        if (IsHexTraceId(clean)) { routeSection = "traces"; effectiveTraceId = clean; return; }
        if (IsSafeFlowIdentifier(clean, out var trailingKey))
        {
            routeSection = "traces";
            effectiveTraceId = trailingKey is not null && IsHexTraceId(trailingKey) ? trailingKey : null;
            return;
        }

        rules.Add(AspireAppState.ValidTraceIdRule(rawCandidate));
    }

    private static bool IsSafeFlowIdentifier(string? candidate, out string? trailingKey)
    {
        trailingKey = null;
        var trimmed = candidate?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length is < 2 or > 128
            || trimmed.Contains("..", StringComparison.Ordinal) || trimmed.IndexOfAny([':', '?', '#', '\\']) >= 0)
        {
            return false;
        }

        if (trimmed.Contains('/', StringComparison.Ordinal))
        {
            var segments = trimmed.Split('/');
            if (segments.Length != 3 || segments.Any(string.IsNullOrWhiteSpace) || !segments[1].StartsWith("flow.", StringComparison.OrdinalIgnoreCase)
                || segments.Any(static s => !s.All(static ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.')))
            {
                return false;
            }

            trailingKey = segments[2];
            return true;
        }

        return trimmed.Any(char.IsAsciiLetterOrDigit) && trimmed.All(static ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.');
    }
}
