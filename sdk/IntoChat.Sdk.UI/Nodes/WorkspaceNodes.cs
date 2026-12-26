using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
namespace IntoChat.Sdk.UI.Nodes;

public sealed record KanbanBoard(
    string Key,
    IReadOnlyList<KanbanColumnItem> Columns,
    IReadOnlyList<KanbanCardItem> Cards,
    Command OnMoveCard,
    string? SelectedCardId = null) : Node;

public sealed record CodeDiff(
    string Key,
    IReadOnlyList<DiffFileEntry> Files,
    DiffVerdict Verdict,
    IReadOnlyList<DiffCommentEntry> Comments,
    Command? OnComment = null) : Node;

public sealed record DiagramCanvas(
    string Key,
    int Revision,
    IReadOnlyList<CanvasElement> Elements,
    IReadOnlyList<CanvasEdge> Edges,
    string? SelectedElementId = null,
    Command? OnMutate = null) : Node;

public sealed record PagedTable(
    string Key,
    IReadOnlyList<QueryTableColumn> Columns,
    IReadOnlyList<IReadOnlyList<string>> Rows,
    int Page,
    int Total,
    Command OnQuery,
    string? SelectedRowId = null,
    string? Error = null) : Node;
