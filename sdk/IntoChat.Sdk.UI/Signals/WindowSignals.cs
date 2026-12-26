using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.WebView;
namespace IntoChat.Sdk.UI.Signals;

[GenerateSerializer, Alias("ui.window-open-requested")]
[Signal("ui.window.open-requested")]
public sealed record WindowOpenRequested(
    [property: Id(0)] string AppId,
    [property: Id(1)] string? DocumentPath = null,
    [property: Id(2)] bool PopOut = true) : Signal;
