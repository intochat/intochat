using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Calls.Infrastructure;

[GenerateSerializer, Alias("calls.screen-state")]
internal sealed record CallsScreenState(
    [property: Id(0)] string ActiveRoomId = "",
    [property: Id(1)] string Status = "Idle")
{
    public CallsScreenState() : this("", "Idle") { }
}

[Signal("calls.screen.join")]
public sealed record CallsScreenJoinRoom(string Value = "") : Signal;

[GrainType("app.calls")]
[Screen("app.calls", Title = "Calls", Icon = "phone", Category = "Communication", Dock = 2)]
internal sealed class CallsScreen(
    [PersistentState("calls-screen", "brain-state")] IPersistentState<CallsScreenState> state)
    : Screen<CallsScreenState>(state)
{
    protected override View Render(CallsScreenState s) => new("Calls",
        Ui.VStack(
            Space.Md,
            Ui.Heading("Calls", 2, string.IsNullOrWhiteSpace(s.ActiveRoomId) ? "Voice & video rooms" : $"Room {s.ActiveRoomId}"),
            Ui.TextBox("textbox:room-id", "Room ID", new CallsScreenJoinRoom(), value: s.ActiveRoomId, placeholder: "standup"),
            Ui.StatusPill(string.IsNullOrWhiteSpace(s.ActiveRoomId) ? StatusKind.Idle : StatusKind.Done, s.Status)));

    [On]
    public Task On(CallsScreenJoinRoom msg)
    {
        var roomId = msg.Value.Trim();
        return Show(State with { ActiveRoomId = roomId, Status = roomId.Length > 0 ? $"Joined {roomId}" : "Idle" });
    }
}
