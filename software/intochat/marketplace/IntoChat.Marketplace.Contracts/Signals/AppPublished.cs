namespace IntoChat.Apps.Signals;

[IntoChat.Signal("apps.app-published")]
public sealed record AppPublished(
    string Name,
    string Version) : DigitalBrain.Signal;
