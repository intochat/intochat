namespace IntoChat.Modules.Apps.Signals;

[IntoChat.Signal("apps.app-activity")]
[IntoChat.EphemeralSignal]
public sealed record AppActivity(
    string App,
    string State,
    string Detail) : DigitalBrain.Signal
{
    public static readonly string[] States =
        ["idle", "listening", "accepted", "working", "reading", "searching", "waiting", "completed", "attention", "disconnected"];
}
