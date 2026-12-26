using IntoChat.Sdk.Sandbox.Apps;
namespace IntoChat.Sdk.Sandbox.Signals;

[GenerateSerializer, Alias("apps.app-activity")]
[IntoChat.Signal("apps.app-activity")]
[IntoChat.EphemeralSignal]
public sealed record AppActivity(
    [property: Id(0)] string App,
    [property: Id(1)] string State,
    [property: Id(2)] string Detail) : DigitalBrain.Signal
{
    public static readonly string[] States =
        ["idle", "listening", "accepted", "working", "reading", "searching", "waiting", "completed", "attention", "disconnected"];
}
