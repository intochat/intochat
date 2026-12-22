namespace IntoChat.Modules.Apps.Signals;

[IntoChat.Signal("apps.app-requested")]
[IntoChat.EphemeralSignal]
public sealed record AppRequested(string Operation, string Input, Guid RequestId) : DigitalBrain.Signal;
