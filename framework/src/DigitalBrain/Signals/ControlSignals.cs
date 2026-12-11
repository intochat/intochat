// Lives in the DigitalBrain assembly (DigitalBrain.UI cannot reference it) but in the UI.Commands namespace, beside the control records.
namespace DigitalBrain.UI.Commands;

/// <summary>Sets a control's checked state: the absolute value, never a flip of what the sender last saw.</summary>
/// <param name="IsOn">True when on.</param>
[Signal("control.setChecked")]
public sealed record SetChecked(bool IsOn) : Signal;

/// <summary>Selects an item.</summary>
/// <param name="Id">The item id.</param>
[Signal("control.select")]
public sealed record Select(string Id) : Signal;

/// <summary>Expands or collapses a control.</summary>
/// <param name="IsExpanded">True when expanded.</param>
[Signal("control.expand")]
public sealed record Expand(bool IsExpanded) : Signal;

/// <summary>Submits a form's values.</summary>
/// <param name="Values">The submitted values by field name: every editable field that is not a secret, typed or not.</param>
/// <param name="SecretRefs">The secret fields the person filled in, by field name: the vault reference (<c>secret://{owner}/{name}</c>)
/// the client got back from storing the typed value, never the value itself.</param>
[Signal("control.submit")]
public sealed record Submit(IReadOnlyDictionary<string, string> Values, IReadOnlyDictionary<string, string>? SecretRefs = null) : Signal;

/// <summary>Closes or dismisses a control.</summary>
[Signal("control.close")]
public sealed record Close : Signal;

/// <summary>A control's new on/off state.</summary>
/// <param name="IsOn">True when on.</param>
[Signal("control.toggled")]
public sealed record Toggled(bool IsOn) : Signal;

/// <summary>The id of the newly selected item.</summary>
/// <param name="Id">The item id.</param>
[Signal("control.selectionChanged")]
public sealed record SelectionChanged(string Id) : Signal;

/// <summary>A control's new expanded state.</summary>
/// <param name="IsExpanded">True when expanded.</param>
[Signal("control.expanded")]
public sealed record Expanded(bool IsExpanded) : Signal;

/// <summary>The values a control submitted.</summary>
/// <param name="Values">The submitted values by field name.</param>
/// <param name="SecretRefs">The vault references the submit carried for secret fields, by field name; never a secret value.</param>
[Signal("control.submitted")]
public sealed record Submitted(IReadOnlyDictionary<string, string> Values, IReadOnlyDictionary<string, string>? SecretRefs = null) : Signal;

/// <summary>A control was closed or dismissed.</summary>
[Signal("control.closed")]
public sealed record Closed : Signal;

/// <summary>Replaces a live chart's points (only the last 200 are kept).</summary>
/// <param name="Points">The new points, oldest first.</param>
[Signal("control.replace")]
public sealed record Replace(IReadOnlyList<DigitalBrain.UI.LivePoint> Points) : Signal;

/// <summary>Appends a point to a live chart; a point whose event id the chart still holds is ignored.</summary>
/// <param name="Point">The point.</param>
[Signal("control.append")]
public sealed record Append(DigitalBrain.UI.LivePoint Point) : Signal;

/// <summary>A live chart changed.</summary>
/// <param name="Version">The chart's change counter after the change.</param>
[Signal("control.chartChanged")]
public sealed record ChartChanged(int Version) : Signal;

/// <summary>Orders a query table by a column: the column it is already ordered by flips direction, another orders it ascending. Back to page 1.</summary>
/// <param name="Column">The column id; one the slot's props do not show is refused (control.unknownColumn).</param>
[Signal("control.sort")]
public sealed record Sort(string Column) : Signal;

/// <summary>Filters a query table's rows by text. Back to page 1.</summary>
/// <param name="Text">The filter text; empty matches every row.</param>
[Signal("control.filter")]
public sealed record Filter(string Text) : Signal;

/// <summary>Shows a page of a query table; the current page reads it again.</summary>
/// <param name="Number">The page number, from 1; below 1 is refused (control.pageOutOfRange).</param>
[Signal("control.page")]
public sealed record Page(int Number) : Signal;

/// <summary>A query table's query changed (or its page was read again).</summary>
/// <param name="Filter">The filter text.</param>
/// <param name="SortBy">The column id the rows are ordered by, or null.</param>
/// <param name="Descending">True orders largest first.</param>
/// <param name="Page">The page shown.</param>
[Signal("control.tableChanged")]
public sealed record TableChanged(string Filter, string? SortBy, bool Descending, int Page) : Signal;

/// <summary>Selects a row of a query table by its id. Only inline rows have ids, so a table that reads a source refuses it.</summary>
/// <param name="RowId">The row id; one the slot's props do not hold is refused (control.unknownRow).</param>
[Signal("control.selectRow")]
public sealed record SelectRow(string RowId) : Signal;

/// <summary>The person selected a row of a query table.</summary>
/// <param name="RowId">The id of the selected row.</param>
[Signal("control.rowSelected")]
public sealed record RowSelected(string RowId) : Signal;

/// <summary>Appends a message to a chat thread; a message whose id the thread holds is ignored.</summary>
/// <param name="Message">The message.</param>
[Signal("control.appendMessage")]
public sealed record AppendMessage(DigitalBrain.UI.ThreadMessage Message) : Signal;

/// <summary>Changes a message a chat thread holds; an id it does not hold is ignored.</summary>
/// <param name="Id">The message id.</param>
/// <param name="Patch">What changes.</param>
[Signal("control.updateMessage")]
public sealed record UpdateMessage(string Id, DigitalBrain.UI.ThreadMessagePatch Patch) : Signal;

/// <summary>Imports messages into a chat thread: a held id is replaced in place, a new one appended; null entries, blank ids and repeated ids are skipped.</summary>
/// <param name="Messages">The messages, oldest first.</param>
/// <param name="Replace">True drops every held message the import does not name (the import is the whole thread). Safe only while one
/// writer owns the thread's messages (Ino for its conversation): a second writer's messages would be dropped by the next whole-thread import.</param>
[Signal("control.importMessages")]
public sealed record ImportMessages(IReadOnlyList<DigitalBrain.UI.ThreadMessage?>? Messages, bool Replace = false) : Signal;

/// <summary>Asks for a message's turn again; the thread only signals it.</summary>
/// <param name="Id">The message id; empty asks for the last turn.</param>
[Signal("control.retry")]
public sealed record Retry(string Id = "") : Signal;

/// <summary>Submits the composer's text.</summary>
/// <param name="Value">The typed text (the client's field value).</param>
[Signal("control.submitText")]
public sealed record SubmitText(string? Value = null) : Signal;

/// <summary>Selects a model for the conversation (and optionally pins it as the Chat role default).</summary>
/// <param name="Value">The chosen model id.</param>
/// <param name="Default">True to also pin the model as the person's Chat role default.</param>
[Signal("control.selectModel")]
public sealed record SelectModel(string? Value = null, bool Default = false) : Signal;

/// <summary>Asks the parent to stop what it is doing; the control only signals it.</summary>
[Signal("control.stop")]
public sealed record Stop : Signal;

/// <summary>A chat thread appended a message.</summary>
/// <param name="Id">The message id.</param>
[Signal("control.messageAppended")]
public sealed record MessageAppended(string Id) : Signal;

/// <summary>A chat thread changed a message.</summary>
/// <param name="Id">The message id.</param>
[Signal("control.messageUpdated")]
public sealed record MessageUpdated(string Id) : Signal;

/// <summary>The user asked for a message's turn again.</summary>
/// <param name="Id">The message id; empty asks for the last turn.</param>
[Signal("control.retryRequested")]
public sealed record RetryRequested(string Id) : Signal;

/// <summary>The user asked the parent to stop.</summary>
[Signal("control.stopRequested")]
public sealed record StopRequested : Signal;

/// <summary>Clears the active editing/artifact context chip in a chat thread composer.</summary>
[Signal("control.clearContext")]
public sealed record ClearContext : Signal;

/// <summary>The user cleared the active editing/artifact context chip in a chat thread composer.</summary>
[Signal("control.contextCleared")]
public sealed record ContextCleared : Signal;

/// <summary>The user chose a model for a chat (and optionally pinned it as the Chat role default).</summary>
/// <param name="ChatId">The full key of the chat that chose it.</param>
/// <param name="ModelId">The chosen model id.</param>
/// <param name="MakeDefault">True to also pin the model as the person's Chat role default.</param>
// The alias predates the move from the ui.chat signals: wires and journals already hold it, so it stays.
[Signal("ui.chat-model-selected")]
public sealed record ChatModelSelected(string ChatId, string ModelId, bool MakeDefault = false) : Signal;

/// <summary>Moves a kanban card to a column, at a position among that column's other cards.</summary>
/// <param name="CardId">The card id; one the slot's props do not hold is refused (control.unknownCard).</param>
/// <param name="ColumnId">The target column id; one the slot's props do not hold is refused (control.unknownColumn).</param>
/// <param name="Index">The card's position among the target column's other cards, from 0; past their count is refused (control.indexOutOfRange).</param>
[Signal("control.moveCard")]
public sealed record MoveCard(string CardId, string ColumnId, int Index = 0) : Signal;

/// <summary>The person moved a kanban card; the board stores no card, so the parent moves it in the props it renders.</summary>
/// <param name="CardId">The card id.</param>
/// <param name="ColumnId">The target column id.</param>
/// <param name="Index">The card's position among the target column's other cards.</param>
[Signal("control.cardMoved")]
public sealed record CardMoved(string CardId, string ColumnId, int Index) : Signal;

/// <summary>Expands or collapses one folder of a tree.</summary>
/// <param name="Id">The node id; one the slot's props do not hold is refused (control.unknownItem), a node that is no folder too (control.notAFolder).</param>
/// <param name="IsExpanded">True expands it.</param>
[Signal("control.expandNode")]
public sealed record ExpandNode(string Id, bool IsExpanded) : Signal;

/// <summary>A tree folder was expanded or collapsed.</summary>
/// <param name="Id">The node id.</param>
/// <param name="IsExpanded">True when expanded.</param>
[Signal("control.nodeExpanded")]
public sealed record NodeExpanded(string Id, bool IsExpanded) : Signal;

/// <summary>Sets a slider's value.</summary>
/// <param name="Value">The value; one outside the slot's props' range is refused (control.outOfRange).</param>
[Signal("control.setValue")]
public sealed record SetValue(double Value) : Signal;

/// <summary>A slider's new value.</summary>
/// <param name="Value">The value.</param>
[Signal("control.valueChanged")]
public sealed record ValueChanged(double Value) : Signal;

/// <summary>Clicks a button control.</summary>
[Signal("control.click")]
public sealed record Click : Signal;

/// <summary>A button control was clicked.</summary>
/// <param name="Key">The button control's key.</param>
[Signal("control.clicked")]
public sealed record Clicked(string Key) : Signal;

/// <summary>Submits or updates a search box query.</summary>
/// <param name="Value">The query text.</param>
[Signal("control.search")]
public sealed record Search(string Value = "") : Signal;

/// <summary>A search box query changed.</summary>
/// <param name="Value">The query text.</param>
[Signal("control.searched")]
public sealed record Searched(string Value) : Signal;
