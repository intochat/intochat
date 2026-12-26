using DigitalBrain;
using IntoChat.Software.Settings.Notifications;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.UI.Rules;
using IntoChat.Sdk.UI.Synapses;

await foreach (var ev in Brain.On<TaskMoved>(ct: ct))
{
    var moved = ev.Signal;
    await Brain.SendAsync(new TaskBoardUpdated(moved.TaskId, moved.TargetColumn), ct);
}

public sealed record TaskMoved(string TaskId, string TargetColumn) : Signal;

public sealed record TaskBoardUpdated(string TaskId, string Column) : Signal;
