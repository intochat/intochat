namespace IntoChat.Modules.Apps.Signals;

[IntoChat.Signal("apps.presentation-changed")]
[IntoChat.EphemeralSignal]
public sealed record PresentationChanged(string App, long ProgramRevision, long Revision) : DigitalBrain.Signal;
