using System.Collections.Frozen;
using DigitalBrain.UI.Commands;

namespace IntoChat.OS.Apps.Gallery;

internal static class GallerySignalMap
{
    private static readonly FrozenDictionary<Type, string> Aliases = new Dictionary<Type, string>
    {
        [typeof(Append)] = "control.append",
        [typeof(ImportMessages)] = "control.importMessages",
        [typeof(SelectionChanged)] = "control.selectionChanged",
        [typeof(Toggled)] = "control.toggled",
        [typeof(CardMoved)] = "control.cardMoved",
        [typeof(Expanded)] = "control.expanded",
        [typeof(NodeExpanded)] = "control.nodeExpanded",
        [typeof(ValueChanged)] = "control.valueChanged",
        [typeof(Submitted)] = "control.submitted",
        [typeof(ChartChanged)] = "control.chartChanged",
        [typeof(TableChanged)] = "control.tableChanged",
        [typeof(RowSelected)] = "control.rowSelected",
        [typeof(MessageAppended)] = "control.messageAppended",
        [typeof(MessageUpdated)] = "control.messageUpdated",
        [typeof(RetryRequested)] = "control.retryRequested",
        [typeof(StopRequested)] = "control.stopRequested",
        [typeof(Clicked)] = "control.clicked",
        [typeof(CanvasElementAdded)] = "control.canvasElementAdded",
        [typeof(CanvasEdgeConnected)] = "control.canvasEdgeConnected",
        [typeof(CanvasElementUpdated)] = "control.canvasElementUpdated",
        [typeof(CanvasSceneImported)] = "control.canvasSceneImported",
        [typeof(CanvasCleared)] = "control.canvasCleared",
        [typeof(DiffUpdated)] = "control.diffUpdated",
        [typeof(DiffCommentAdded)] = "control.diffCommentAdded",
        [typeof(Searched)] = "control.searched",
    }.ToFrozenDictionary();

    internal static string AliasOf(Type signalType) => Aliases.TryGetValue(signalType, out var alias)
        ? alias
        : throw new InvalidOperationException($"Unregistered Gallery signal type '{signalType.FullName}'.");
}
