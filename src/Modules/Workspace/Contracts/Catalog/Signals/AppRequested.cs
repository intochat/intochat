namespace IntoChat.OS.Modules.Apps.Signals;

[IntoChat.OS.Signal("apps.app-requested")]
[IntoChat.OS.EphemeralSignal]
public sealed record AppRequested(string Operation, string Input, Guid RequestId) : DigitalBrain.Signal;
