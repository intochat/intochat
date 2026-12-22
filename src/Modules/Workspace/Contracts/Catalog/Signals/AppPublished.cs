namespace IntoChat.OS.Modules.Apps.Signals;

[IntoChat.OS.Signal("apps.app-published")]
public sealed record AppPublished(
    string Name,
    string Version) : DigitalBrain.Signal;
