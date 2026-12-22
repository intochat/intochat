namespace IntoChat.Modules.Apps.Signals;

[IntoChat.Signal("apps.app-published")]
public sealed record AppPublished(
    string Name,
    string Version) : DigitalBrain.Signal;
