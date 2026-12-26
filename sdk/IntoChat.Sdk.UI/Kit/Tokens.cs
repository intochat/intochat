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
