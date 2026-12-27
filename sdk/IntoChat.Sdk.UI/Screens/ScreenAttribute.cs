using System.Text.Json.Serialization;
using Orleans;

namespace IntoChat.Sdk.UI.Screens;

[JsonConverter(typeof(JsonStringEnumConverter<AppLaunch>))]
public enum AppLaunch
{
    Windowed,
    Maximized,
}

[JsonConverter(typeof(JsonStringEnumConverter<WindowRole>))]
public enum WindowRole
{
    Workspace,
    Inspector,
    Utility,
    Studio,
    Sheet,
}

[JsonConverter(typeof(JsonStringEnumConverter<WindowPlacement>))]
public enum WindowPlacement
{
    Auto,
    CenterMonitor,
    CenterParent,
    Cascade,
}

[GenerateSerializer, Alias("ui.window-spec")]
public sealed record WindowSpec(
    [property: Id(0)] WindowRole Role = WindowRole.Workspace,
    [property: Id(1)] int Width = 0,
    [property: Id(2)] int Height = 0,
    [property: Id(3)] int MinWidth = 0,
    [property: Id(4)] int MinHeight = 0,
    [property: Id(5)] WindowPlacement Placement = WindowPlacement.Auto);

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ScreenAttribute(string? alias = null) : Attribute
{
    public string? Alias { get; } = alias;
    public string? Title { get; init; }
    public string? Icon { get; init; }
    public string? Category { get; set; }
    public int Dock { get; init; } = -1;
    public AppLaunch Launch { get; init; } = AppLaunch.Windowed;
    public WindowRole Role { get; init; } = WindowRole.Workspace;
    public int Width { get; init; }
    public int Height { get; init; }
    public int MinWidth { get; init; }
    public int MinHeight { get; init; }
    public WindowPlacement Placement { get; init; } = WindowPlacement.Auto;

    public WindowSpec ToWindowSpec() => new(Role, Width, Height, MinWidth, MinHeight, Placement);
}
