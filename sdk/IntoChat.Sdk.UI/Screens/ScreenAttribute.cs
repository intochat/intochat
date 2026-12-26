using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
namespace IntoChat.Sdk.UI.Screens;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ScreenAttribute(string? alias = null) : Attribute
{
    public string? Alias { get; } = alias;
    public string? Title { get; init; }
    public string? Icon { get; init; }
    public string? Category { get; set; }
    public int Dock { get; init; } = -1;
    public AppLaunch Launch { get; init; } = AppLaunch.Windowed;
}
