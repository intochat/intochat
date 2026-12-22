namespace IntoChat.Modules.Apps.Signals;

[IntoChat.Signal("apps.app-changed2")]
public sealed record AppChanged(
    string Name,
    string Version,
    AppStatus Status) : DigitalBrain.Signal;
