namespace DigitalBrain.UI.Commands;

[Signal("control.setChecked")]
public sealed record SetChecked(bool IsOn) : Signal;

[Signal("control.select")]
public sealed record Select(string Id) : Signal;

[Signal("control.expand")]
public sealed record Expand(bool IsExpanded) : Signal;

[Signal("control.submit")]
public sealed record Submit(IReadOnlyDictionary<string, string> Values, IReadOnlyDictionary<string, string>? SecretRefs = null) : Signal;

[Signal("control.close")]
public sealed record Close : Signal;

[Signal("control.toggled")]
public sealed record Toggled(bool IsOn) : Signal;

[Signal("control.selectionChanged")]
public sealed record SelectionChanged(string Id) : Signal;

[Signal("control.expanded")]
public sealed record Expanded(bool IsExpanded) : Signal;

[Signal("control.submitted")]
public sealed record Submitted(IReadOnlyDictionary<string, string> Values, IReadOnlyDictionary<string, string>? SecretRefs = null) : Signal;

[Signal("control.closed")]
public sealed record Closed : Signal;

[Signal("control.replace")]
public sealed record Replace(IReadOnlyList<DigitalBrain.UI.LivePoint> Points) : Signal;

[Signal("control.append")]
public sealed record Append(DigitalBrain.UI.LivePoint Point) : Signal;

[Signal("control.chartChanged")]
public sealed record ChartChanged(int Version) : Signal;

[Signal("control.sort")]
public sealed record Sort(string Column) : Signal;

[Signal("control.filter")]
public sealed record Filter(string Text) : Signal;

[Signal("control.page")]
public sealed record Page(int Number) : Signal;

[Signal("control.tableChanged")]
public sealed record TableChanged(string Filter, string? SortBy, bool Descending, int Page) : Signal;

[Signal("control.selectRow")]
public sealed record SelectRow(string RowId) : Signal;

[Signal("control.rowSelected")]
public sealed record RowSelected(string RowId) : Signal;

[Signal("control.appendMessage")]
public sealed record AppendMessage(DigitalBrain.UI.ThreadMessage Message) : Signal;

[Signal("control.updateMessage")]
public sealed record UpdateMessage(string Id, DigitalBrain.UI.ThreadMessagePatch Patch) : Signal;

[Signal("control.importMessages")]
public sealed record ImportMessages(IReadOnlyList<DigitalBrain.UI.ThreadMessage?>? Messages, bool Replace = false) : Signal;

[Signal("control.retry")]
public sealed record Retry(string Id = "") : Signal;

[Signal("control.submitText")]
public sealed record SubmitText(string? Value = null) : Signal;

[Signal("control.selectModel")]
public sealed record SelectModel(string? Value = null, bool Default = false) : Signal;

[Signal("control.stop")]
public sealed record Stop : Signal;

[Signal("control.messageAppended")]
public sealed record MessageAppended(string Id) : Signal;

[Signal("control.messageUpdated")]
public sealed record MessageUpdated(string Id) : Signal;

[Signal("control.retryRequested")]
public sealed record RetryRequested(string Id) : Signal;

[Signal("control.stopRequested")]
public sealed record StopRequested : Signal;

[Signal("control.clearContext")]
public sealed record ClearContext : Signal;

[Signal("control.contextCleared")]
public sealed record ContextCleared : Signal;

[Signal("ui.chat-model-selected")]
public sealed record ChatModelSelected(string ChatId, string ModelId, bool MakeDefault = false) : Signal;

[Signal("control.moveCard")]
public sealed record MoveCard(string CardId, string ColumnId, int Index = 0) : Signal;

[Signal("control.cardMoved")]
public sealed record CardMoved(string CardId, string ColumnId, int Index) : Signal;

[Signal("control.expandNode")]
public sealed record ExpandNode(string Id, bool IsExpanded) : Signal;

[Signal("control.nodeExpanded")]
public sealed record NodeExpanded(string Id, bool IsExpanded) : Signal;

[Signal("control.setValue")]
public sealed record SetValue(double Value) : Signal;

[Signal("control.valueChanged")]
public sealed record ValueChanged(double Value) : Signal;

[Signal("control.click")]
public sealed record Click : Signal;

[Signal("control.clicked")]
public sealed record Clicked(string Key) : Signal;

[Signal("control.search")]
public sealed record Search(string Value = "") : Signal;

[Signal("control.searched")]
public sealed record Searched(string Value) : Signal;
