namespace IntoChat.OS.Modules.Apps.Signals;

[IntoChat.OS.Signal("apps.app-activity")]
[IntoChat.OS.EphemeralSignal]
public sealed record AppActivity(
    string App,
    string State,
    string Detail) : DigitalBrain.Signal
{
    public static readonly string[] States =
        ["idle", "listening", "accepted", "working", "reading", "searching", "waiting", "completed", "attention", "disconnected"];
}
