using System.Text.Json.Serialization;

namespace IntoChat.Sdk.UI.Screens;

[JsonConverter(typeof(JsonStringEnumConverter<AppLaunch>))]
public enum AppLaunch
{
    Windowed,
    Maximized,
}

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
