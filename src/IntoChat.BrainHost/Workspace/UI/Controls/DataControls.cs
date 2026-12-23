using System.Globalization;
using DigitalBrain;
using IntoChat.Access;
using IntoChat.UI;
using IntoChat.UI.Commands;
using IntoChat.UI.Controls;
using IntoChat.Units;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.UI.Controls;

[Neuron("control.chatThread"), Publishes(typeof(MessageAppended)), Publishes(typeof(MessageUpdated)), Publishes(typeof(RetryRequested)), Publishes(typeof(Submitted)), Publishes(typeof(StopRequested)), Publishes(typeof(ChatModelSelected)), Publishes(typeof(ContextCleared))]
public sealed class ChatThreadNeuron : Screen<ChatThreadState>, IChatThreadControl
{
    private string Key => ControlKeys.Of(Id);
    [On]
    public Task AppendMessage(AppendMessage command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var message = command.Message ?? throw new ArgumentException("A message is required.", nameof(command));
        ArgumentException.ThrowIfNullOrWhiteSpace(message.Id);
        if (State.Messages.Any(held => held.Id == message.Id)) { return Task.CompletedTask; }
        return Show(State with { Messages = [.. State.Messages.Append(ChatThreadRenderer.Clean(message)).TakeLast(ChatThreadState.MaxMessages)] }, new MessageAppended(message.Id));
    }

    [On]
    public Task UpdateMessage(UpdateMessage command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Id);
        ArgumentNullException.ThrowIfNull(command.Patch);
        var index = ChatThreadRenderer.IndexOf(State.Messages, command.Id);
        if (index < 0) { return Task.CompletedTask; }
        var updated = ChatThreadRenderer.Clean(command.Patch.ApplyTo(State.Messages[index]));
        if (updated.Equals(State.Messages[index])) { return Task.CompletedTask; }
        var messages = State.Messages.ToArray();
        messages[index] = updated;
        return Show(State with { Messages = messages }, new MessageUpdated(command.Id));
    }

    [On]
    public Task ImportMessages(ImportMessages command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var next = ChatThreadRenderer.Merge(command.Replace ? [] : State.Messages, command.Messages ?? []);
        var updated = State with { Messages = next };
        return updated.Equals(State) ? Task.CompletedTask : Show(updated);
    }

    [On]
    public Task Retry(Retry command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var id = command.Id ?? string.Empty;
        if (id.Length > 0 && ChatThreadRenderer.IndexOf(State.Messages, id) < 0) { throw new ArgumentException($"The thread holds no message '{id}'.", nameof(command)); }
        return Publish(new RetryRequested(id));
    }

    [On]
    public Task SubmitText(SubmitText command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!State.AcceptsText) { throw new ActivationRefusedException("control.disabled"); }
        return string.IsNullOrWhiteSpace(command.Value) ? Task.CompletedTask : Publish(new Submitted(new Dictionary<string, string>(StringComparer.Ordinal) { ["text"] = command.Value }));
    }

    [On]
    public Task Stop(Stop command) { ArgumentNullException.ThrowIfNull(command); return Publish(new StopRequested()); }

    [On]
    public Task ClearContext(ClearContext command) { ArgumentNullException.ThrowIfNull(command); return Publish(new ContextCleared()); }

    [On]
    public Task SelectModel(SelectModel command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return string.IsNullOrWhiteSpace(command.Value) ? Task.CompletedTask : Publish(new ChatModelSelected(Id.FullKey(), command.Value.Trim(), command.Default));
    }

    public static IReadOnlyList<ThreadMessage> Merge(IReadOnlyList<ThreadMessage> held, IReadOnlyList<ThreadMessage?> incoming)
        => ChatThreadRenderer.Merge(held, incoming);

    public static ChatThreadView Draw(string key, IReadOnlyList<ThreadMessage> messages, bool showsStop = false, bool showsRetry = false)
        => ChatThreadRenderer.Draw(key, messages, showsStop, showsRetry);

    protected override View Render(ChatThreadState state) { ArgumentNullException.ThrowIfNull(state); return new(Key, Draw(Key, state.Messages, state.ShowsStop, state.ShowsRetry)); }
}

[Neuron("control.codeDiff"), Publishes(typeof(DiffUpdated)), Publishes(typeof(DiffCommentAdded))]
public sealed class DiffNeuron : Screen<CodeDiffState>, IDiffControl
{
    private string Key => ControlKeys.Of(Id);
    [On]
    public Task SetDiff(SetDiff command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Files);
        ArgumentOutOfRangeException.ThrowIfLessThan(command.ReviewRound, 1, nameof(command));
        ArgumentOutOfRangeException.ThrowIfLessThan(command.MaxRounds, 1, nameof(command));
        var verdict = Enum.TryParse<DiffVerdict>(command.Verdict, ignoreCase: true, out var parsed) ? parsed : throw new ArgumentException($"Unsupported diff verdict '{command.Verdict}'.", nameof(command));
        var files = command.Files.ToArray();
        return Show(State with { Files = files, ReviewRound = command.ReviewRound, MaxRounds = command.MaxRounds, Verdict = verdict }, new DiffUpdated(files.Length, command.ReviewRound, command.MaxRounds, verdict));
    }

    [On]
    public Task AddInlineComment(AddInlineComment command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.FilePath);
        ArgumentOutOfRangeException.ThrowIfLessThan(command.LineNumber, 1, nameof(command));
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Body);
        var author = ResolveAuthor(Context.Caller, command.Author) ?? throw new ArgumentException("Comment author is required.", nameof(command));
        var id = string.Create(CultureInfo.InvariantCulture, $"comment-{State.Comments.Count + 1}");
        var comment = new DiffCommentEntry(id, command.FilePath.Trim(), command.LineNumber, author, command.Body.Trim());
        return Show(State with { Comments = [.. State.Comments, comment] }, new DiffCommentAdded(id, comment.FilePath, command.LineNumber, author));
    }

    private static string? ResolveAuthor(Caller? caller, string? fallback)
        => !string.IsNullOrWhiteSpace(caller?.For?.Account) ? caller.For.Account.Trim()
            : caller?.Actor is Actor.Person p && !string.IsNullOrWhiteSpace(p.Principal) ? p.Principal.Trim()
            : caller?.Actor is Actor.Agent a && !string.IsNullOrWhiteSpace(a.For.Principal) ? a.For.Principal.Trim()
            : caller?.Actor is Actor.Module m && !string.IsNullOrWhiteSpace(m.Id) ? m.Id.Trim()
            : string.IsNullOrWhiteSpace(fallback) ? null : fallback.Trim();

    protected override View Render(CodeDiffState state) { ArgumentNullException.ThrowIfNull(state); return new(Key, new CodeDiffView(Key, state.Files, state.ReviewRound, state.MaxRounds, state.Verdict, state.Comments)); }
}

[Neuron("control.kanban"), Publishes(typeof(SelectionChanged)), Publishes(typeof(CardMoved))]
public sealed class KanbanNeuron : Screen<KanbanState>, IKanbanControl
{
    private string Key => ControlKeys.Of(Id);

    [On]
    public Task Select(Select command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Id);
        return command.Id == State.SelectedCardId ? Task.CompletedTask : Show(State with { SelectedCardId = command.Id }, new SelectionChanged(command.Id));
    }

    [On]
    public Task MoveCard(MoveCard command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.CardId);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.ColumnId);
        ArgumentOutOfRangeException.ThrowIfNegative(command.Index, nameof(command));
        return Publish(new CardMoved(command.CardId, command.ColumnId, command.Index));
    }

    protected override View Render(KanbanState state) { ArgumentNullException.ThrowIfNull(state); return new(Key, new KanbanView(Key, state.SelectedCardId)); }
}

[Neuron("control.liveChart"), Publishes(typeof(ChartChanged))]
public sealed class LiveChartNeuron : Screen<LiveChartState>, ILiveChartControl
{
    private string Key => ControlKeys.Of(Id);
    [On]
    public Task Replace(Replace command) { ArgumentNullException.ThrowIfNull(command); ArgumentNullException.ThrowIfNull(command.Points); return Change([.. command.Points.TakeLast(LiveChartState.MaxPoints)]); }

    [On]
    public Task Append(Append command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var point = command.Point ?? throw new ArgumentException("A point is required.", nameof(command));
        ArgumentException.ThrowIfNullOrWhiteSpace(point.Label);
        if (!string.IsNullOrWhiteSpace(point.EventId) && State.Points.Any(held => held.EventId == point.EventId)) { return Task.CompletedTask; }
        return Change([.. State.Points.Append(point).TakeLast(LiveChartState.MaxPoints)]);
    }

    private Task Change(IReadOnlyList<LivePoint> points) { var v = State.Version + 1; return Show(State with { Version = v, Points = points }, new ChartChanged(v)); }

    protected override View Render(LiveChartState state) { ArgumentNullException.ThrowIfNull(state); return new(Key, new LiveChartView(Key, state.Version, [.. state.Points.Select(p => new ChartPointNode(p.Label, p.Value))])); }
}

[Neuron("control.queryTable"), Publishes(typeof(TableChanged)), Publishes(typeof(RowSelected))]
public sealed partial class QueryTableNeuron(ILogger<QueryTableNeuron> logger) : Screen<QueryTableState>, IQueryTableControl
{
    private string Key => ControlKeys.Of(Id);
    private Shown? _shown;
    private sealed record Shown(IReadOnlyList<string> ColumnIds, IReadOnlyList<IReadOnlyList<string>> Rows, int Total, string? Error);

    [On]
    public Task Sort(Sort command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Column);
        return Change(State with { SortBy = command.Column, Descending = State.SortBy == command.Column && !State.Descending, Page = 1 });
    }

    [On]
    public Task Filter(Filter command) { ArgumentNullException.ThrowIfNull(command); return Change(State with { Filter = command.Text ?? "", Page = 1 }); }

    [On]
    public Task Page(Page command) { ArgumentNullException.ThrowIfNull(command); ArgumentOutOfRangeException.ThrowIfLessThan(command.Number, 1, nameof(command)); return Change(State with { Page = command.Number }); }

    [On]
    public Task SelectRow(SelectRow command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.RowId);
        return command.RowId == State.SelectedRowId ? Task.CompletedTask : Show(State with { SelectedRowId = command.RowId }, new RowSelected(command.RowId));
    }

    private Task Change(QueryTableState next) => Show(next, new TableChanged(next.Filter, next.SortBy, next.Descending, next.Page));

    protected override View Render(QueryTableState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new(Key, new QueryTableView(Key, state.Filter, state.SortBy, state.Descending, state.Page, QueryTableState.PageSize, _shown?.Total ?? 0, _shown is not null, _shown?.ColumnIds ?? [], _shown?.Rows ?? [], _shown?.Error, state.SelectedRowId));
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "The table source {Source} of {Table} failed")]
        public static partial void SourceFailed(ILogger logger, Exception error, string source, string table);
        [LoggerMessage(Level = LogLevel.Warning, Message = "The table {Table} got a command without props, so it has no source")]
        public static partial void NoSource(ILogger logger, string table);
        [LoggerMessage(Level = LogLevel.Warning, Message = "The table {Table} was not given a table source: {Source}")]
        public static partial void NotASource(ILogger logger, string source, string table);
    }
}
