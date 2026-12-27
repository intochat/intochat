using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;

namespace IntoChat.Sdk.UI.Kit;

public static class Space
{
    public const double Xxs = 2;
    public const double Xs = 4;
    public const double S6 = 6;
    public const double Sm = 8;
    public const double S10 = 10;
    public const double Md = 12;
    public const double S14 = 14;
    public const double Lg = 16;
    public const double S18 = 18;
    public const double S20 = 20;
    public const double Xl = 24;
    public const double S28 = 28;
    public const double Xxl = 32;
    public const double Xxxl = 48;
}

public enum StatusKind
{
    Done,
    Working,
    Error,
    Idle,
    NeedsYou,
}

/// <summary>16 WinUI-inspired reusable Text Styles (IcText/*) shared 1:1 with FigCraft V8 &amp; Flutter.</summary>
public static class TextRole
{
    public const string Caption = "caption";
    public const string CaptionStrong = "captionStrong";
    public const string Overline = "overline";
    public const string Body = "body";
    public const string BodyStrong = "bodyStrong";
    public const string BodyLarge = "bodyLarge";
    public const string BodyLargeStrong = "bodyLargeStrong";
    public const string Subtitle = "subtitle";
    public const string Title = "title";
    public const string TitleLarge = "titleLarge";
    public const string Display = "display";
    public const string EditorialTitle = "editorialTitle";
    public const string EditorialBody = "editorialBody";
    public const string CodeBlock = "codeBlock";
    public const string CodeInline = "codeInline";
    public const string KeyCap = "keyCap";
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

/// <summary>Semantic 4-tier asset ID helpers resolved by Flutter's IcAssetResolver.</summary>
public static class BrandAssets
{
    public static string App(string id) => $"app:{id}";
    public static string Brand(string id) => $"brand:{id}";
    public static string Devicon(string id) => $"devicon:{id}";
    public static string Studio(string id) => $"studio:{id}";
    public static string Mascot(string id) => $"mascot:{id}";
}

/// <summary>Canonical V8 Phosphor UI glyph names (Page 04 · Iconography).</summary>
public static class Icons
{
    public const string ArrowSquareOut = "arrow-square-out";
    public const string ArrowsClockwise = "arrows-clockwise";
    public const string Bell = "bell";
    public const string BellFill = "bell-fill";
    public const string CaretDown = "caret-down";
    public const string CaretLeft = "caret-left";
    public const string CaretRight = "caret-right";
    public const string ChatCircle = "chat-circle";
    public const string ChatCircleFill = "chat-circle-fill";
    public const string Check = "check";
    public const string CircleNotch = "circle-notch";
    public const string Command = "command";
    public const string Copy = "copy";
    public const string Desktop = "desktop";
    public const string DotsThree = "dots-three";
    public const string Eye = "eye";
    public const string EyeSlash = "eye-slash";
    public const string Folder = "folder";
    public const string FolderFill = "folder-fill";
    public const string Gear = "gear";
    public const string GearFill = "gear-fill";
    public const string Hand = "hand";
    public const string HardDrives = "hard-drives";
    public const string House = "house";
    public const string HouseFill = "house-fill";
    public const string Key = "key";
    public const string KeyFill = "key-fill";
    public const string Keyboard = "keyboard";
    public const string Lock = "lock";
    public const string LockFill = "lock-fill";
    public const string MagnifyingGlass = "magnifying-glass";
    public const string Microphone = "microphone";
    public const string Minus = "minus";
    public const string Moon = "moon";
    public const string MoonFill = "moon-fill";
    public const string PaperPlaneRight = "paper-plane-right";
    public const string PlugsConnected = "plugs-connected";
    public const string PlugsConnectedFill = "plugs-connected-fill";
    public const string Plus = "plus";
    public const string Power = "power";
    public const string ShieldCheck = "shield-check";
    public const string ShieldCheckFill = "shield-check-fill";
    public const string SlidersHorizontal = "sliders-horizontal";
    public const string Sparkle = "sparkle";
    public const string SparkleFill = "sparkle-fill";
    public const string SquaresFour = "squares-four";
    public const string SquaresFourFill = "squares-four-fill";
    public const string Sun = "sun";
    public const string SunFill = "sun-fill";
    public const string Trash = "trash";
    public const string Users = "users";
    public const string UsersFill = "users-fill";
    public const string Warning = "warning";
    public const string WarningFill = "warning-fill";
    public const string X = "x";

    // Backwards-compatible aliases routed to canonical Phosphor slugs
    public const string LoaderCircle = CircleNotch;
    public const string TriangleAlert = Warning;
    public const string Search = MagnifyingGlass;
    public const string Sliders = SlidersHorizontal;
    public const string Sparkles = Sparkle;
    public const string Landmark = "landmark";
    public const string PanelLeft = "panel-left";
    public const string RefreshCw = ArrowsClockwise;
    public const string Trash2 = Trash;
    public const string KeyRound = Key;
    public const string Play = "play";
    public const string FileText = "file-text";
    public const string MessageSquare = ChatCircle;
    public const string LayoutGrid = SquaresFour;
}
