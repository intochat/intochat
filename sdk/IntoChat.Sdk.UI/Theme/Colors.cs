namespace IntoChat.Sdk.UI.Theme;

public static class SurfaceKind
{
    public const string Acrylic = "acrylic";
    public const string Elevated = "elevated";
    public const string Recessed = "recessed";
    public const string Subtle = "subtle";
    public const string Vellum = "vellum";
}

public enum StatusKind
{
    Done,
    Working,
    Error,
    Idle,
    NeedsYou,
}

/// <summary>Semantic UI tone tokens resolved by the Flutter theme palette.</summary>
public static class UiTone
{
    public const string Neutral = "neutral";
    public const string Muted = "muted";
    public const string Accent = "accent";
    public const string Info = "info";
    public const string Success = "success";
    public const string Warning = "warning";
    public const string Danger = "danger";
}

/// <summary>Semantic accent color tokens replacing hardcoded hex literals in C# neurons.</summary>
public static class AccentToken
{
    public const string Primary = "primary";
    public const string Blue = "blue";
    public const string Green = "green";
    public const string Amber = "amber";
    public const string Purple = "purple";
    public const string Red = "red";
    public const string Cyan = "cyan";
    public const string Orange = "orange";
    public const string Pink = "pink";
    public const string Teal = "teal";
    public const string Indigo = "indigo";
    public const string Rose = "rose";
    public const string Neutral = "neutral";
}
