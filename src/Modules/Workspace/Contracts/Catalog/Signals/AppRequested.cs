namespace IntoChat.OS.Modules.Apps.Signals;

[DigitalBrain.Signal("apps.app-requested")]
[DigitalBrain.EphemeralSignal]
public sealed record AppRequested(string Operation, string Input, Guid RequestId) : DigitalBrain.Signal;
