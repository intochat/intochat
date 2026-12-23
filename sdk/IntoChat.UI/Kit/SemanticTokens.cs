using System.Collections.Frozen;

namespace IntoChat.UI;

public static class SemanticTokens
{
    public static FrozenSet<string> All { get; } = BuildAll();

    public static bool IsValid(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) { return false; }
        var span = token.AsSpan().Trim();
        const string prefix = "IcSemantic.";
        if (span.StartsWith(prefix, StringComparison.Ordinal)) { span = span[prefix.Length..]; }
        return All.GetAlternateLookup<ReadOnlySpan<char>>().Contains(span);
    }

    private static FrozenSet<string> BuildAll() => new[]
    {
        "surfacePage", "surfaceSunk", "surfaceCard", "surfaceElevated", "surfaceInk",
        "surfaceChrome", "surfaceTitleBarFocused", "surfaceTitleBarBlurred",
        "inkStrong", "inkBody", "inkMuted", "inkSubtle", "inkOnInk", "inkOnAccent",
        "borderHairline", "borderInput", "borderStrong", "borderSpecular", "borderChrome",
        "accentPrimary", "accentHover", "accentCopy", "accentTint", "accentRing",
        "statusDone", "statusDoneBg", "statusWorking", "statusWorkingBg",
        "statusError", "statusErrorBg", "statusIdle", "chartContext",
        "overlayHover", "overlaySelected",
        "accentOnInk", "windowFocusHalo", "statusNeedsYou", "statusNeedsYouBg",
        "surfaceBubbleMine", "inkOnBubbleMine", "overlayBarHover",
    }.ToFrozenSet(StringComparer.Ordinal);
}
