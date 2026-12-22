namespace IntoChat.OS.Modules.Apps.Signals;

[IntoChat.OS.Signal("apps.presentation-changed")]
[IntoChat.OS.EphemeralSignal]
public sealed record PresentationChanged(string App, long ProgramRevision, long Revision) : DigitalBrain.Signal;
