using DigitalBrain;

namespace IntoChat.OS.Apps.Tasks;

[Signal("tasks.open")]
public sealed partial record TasksOpen(string? Input = null, string? FlowId = null, string? View = null) : Signal;

[Signal("tasks.view")]
public sealed partial record TasksView(string? View = null) : Signal;

[Signal("tasks.filter")]
public sealed partial record TasksFilter(string? Owner = null, string? Status = null, string? Type = null) : Signal;

[Signal("tasks.select")]
public sealed partial record TasksSelect(string? FlowId = null) : Signal;

[Signal("tasks.new")]
public sealed partial record TasksNew(string? Title = null, string? Description = null, string? Stage = null) : Signal;

[Signal("tasks.cancel")]
public sealed partial record TasksCancel(string? FlowId = null, string? Reason = null) : Signal;

[Signal("tasks.relate-kind")]
public sealed partial record TasksRelateKind(string? Kind = null) : Signal;

[Signal("tasks.relate")]
public sealed partial record TasksRelate(string? FlowId = null, string? Kind = null, string? Target = null, string? Lag = null) : Signal;

[Signal("tasks.show-source")]
public sealed partial record TasksShowSource(string? FlowId = null) : Signal;

[Signal("tasks.ask-ino")]
public sealed partial record TasksAskIno(string? FlowId = null) : Signal;

[Signal("tasks.move")]
public sealed partial record TasksMove(string? TaskId = null, string? Stage = null) : Signal;

[Signal("tasks.advance")]
public sealed partial record TasksAdvance : Signal;

[Signal("tasks.complete")]
public sealed partial record TasksComplete : Signal;

[Signal("tasks.clear-done")]
public sealed partial record TasksClearDone : Signal;

[Signal("tasks.add-task")]
public sealed partial record TasksAddTask : Signal;

[Signal("tasks.toggle-status-filter")]
public sealed partial record TasksToggleStatusFilter(string? Status = null) : Signal;

[Signal("tasks.toggle-owner-filter")]
public sealed partial record TasksToggleOwnerFilter(string? Owner = null) : Signal;

[Signal("tasks.edit-draft")]
public sealed partial record TasksEditDraft(string? Field = null, string? Value = null) : Signal;
