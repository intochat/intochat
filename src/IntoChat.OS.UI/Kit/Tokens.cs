using System.Linq.Expressions;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.UI.Dispatch;

namespace IntoChat.OS.UI;

/// <summary>
/// Canonical 4px spacing scale tokens from <c>DESIGN.md</c> §4.1.
/// </summary>
// The DESIGN.md spacing scale: 2-6 inside controls, 8-12 between related items, 14-18 inside cards and rows, 24-28 between
// blocks, 32-56 page margins.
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

/// <summary>
/// Semantic status vocabulary from <c>DESIGN.md</c> §2.5 ("Status Is Never Colour Alone").
/// </summary>
public enum StatusKind
{
    Done,
    Working,
    Error,
    Idle,
    NeedsYou,
}

/// <summary>
/// Common Lucide icon slugs used across IntoChat OS surfaces.
/// </summary>
public static class Icons
{
    public const string Check = "check";
    public const string LoaderCircle = "loader-circle";
    public const string TriangleAlert = "triangle-alert";
    public const string Hand = "hand";
    public const string Plus = "plus";
    public const string Search = "search";
    public const string Sliders = "sliders-horizontal";
    public const string Sparkles = "sparkles";
    public const string Landmark = "landmark";
    public const string PanelLeft = "panel-left";
    public const string RefreshCw = "refresh-cw";
    public const string Trash2 = "trash-2";
    public const string KeyRound = "key-round";
    public const string Folder = "folder";
    public const string Play = "play";
    public const string FileText = "file-text";
    public const string MessageSquare = "message-square";
    public const string LayoutGrid = "layout-grid";
}

/// <summary>
/// Base fluent builder node in <see cref="Kit"/> that converts implicitly to a wire-compatible <see cref="DigitalBrain.UI.Node"/>.
/// </summary>
public abstract class KitNode
{
    /// <summary>Materializes this fluent builder into an immutable <see cref="DigitalBrain.UI.Node"/>.</summary>
    public abstract Node ToNode();

    /// <summary>Implicitly converts any <see cref="KitNode"/> builder into a <see cref="DigitalBrain.UI.Node"/>.</summary>
    public static implicit operator Node(KitNode builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ToNode();
    }
}

