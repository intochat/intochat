using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.UI.Controls;
using IntoChat.OS.Modules.UI.Controls;
using Microsoft.Extensions.Logging;

namespace IntoChat.Markdraw.Screens;

public sealed partial class MarkdrawApp
{
    [On]
    public Task SelectTool(MarkdrawSelectTool request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ApplyDecisionAsync(State.SelectTool(request.Tool));
    }

    [On]
    public Task SetZoom(MarkdrawSetZoom request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ApplyDecisionAsync(State.SetZoom(request.Percent));
    }

    [On]
    public Task SelectLayer(MarkdrawSelectLayer request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ApplyDecisionAsync(State.SelectLayer(request.Layer));
    }

    [On]
    public async Task SwitchTemplate(MarkdrawSwitchTemplate request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var decision = State.SwitchTemplate(request.Template ?? string.Empty);
        await ApplyDecisionAsync(decision);
        if (decision.IsAccepted && decision.Next is { } next) { await SyncCanvasChildAsync(next); }
    }

    [On]
    public Task SetViewLens(MarkdrawSetViewLens request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ApplyDecisionAsync(State.SwitchViewLens(request.Id ?? request.Lens));
    }

    [On]
    public async Task SelectElement(MarkdrawSelectElement request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var targetId = request.Id ?? request.ElementId;
        var decision = State.SelectElement(targetId);
        await ApplyDecisionAsync(decision);
        if (decision.IsAccepted && !string.IsNullOrWhiteSpace(targetId)) { await TrySelectCanvasElementAsync(targetId.Trim()); }
    }

    [On]
    public Task OnCanvasSelectionChanged(SelectionChanged signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (SignalChild != CanvasChildKey) { return Task.CompletedTask; }
        return signal.Id == State.SelectedElementId ? Task.CompletedTask : Show(State with { SelectedElementId = signal.Id });
    }

    [On]
    public async Task OnCanvasElementAdded(CanvasElementAdded signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (SignalChild != CanvasChildKey || _syncingCanvasChild || signal.Revision <= _lastSyncedCanvasRevision) { return; }
        await ReconcileFromLiveCanvasAsync(State.SelectedElementId, $"Canvas element '{signal.Id}' added (canvas rev {signal.Revision})");
    }

    [On]
    public async Task OnCanvasEdgeConnected(CanvasEdgeConnected signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (SignalChild != CanvasChildKey || _syncingCanvasChild || signal.Revision <= _lastSyncedCanvasRevision) { return; }
        await ReconcileFromLiveCanvasAsync(State.SelectedElementId, $"Connected {signal.FromNodeId} -> {signal.ToNodeId} (canvas rev {signal.Revision})");
    }

    [On]
    public async Task OnCanvasElementUpdated(CanvasElementUpdated signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (SignalChild != CanvasChildKey || _syncingCanvasChild || signal.Revision <= _lastSyncedCanvasRevision) { return; }
        await ReconcileFromLiveCanvasAsync(signal.Id, $"Updated canvas element '{signal.Id}' (canvas rev {signal.Revision})");
    }

    [On]
    public async Task OnCanvasSceneImported(CanvasSceneImported signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (SignalChild != CanvasChildKey || _syncingCanvasChild || signal.Revision <= _lastSyncedCanvasRevision) { return; }
        await ReconcileFromLiveCanvasAsync(null, $"Imported {signal.NodeCount} node(s) and {signal.EdgeCount} edge(s) (canvas rev {signal.Revision})");
    }

    [On]
    public Task OnCanvasCleared(CanvasCleared signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (SignalChild != CanvasChildKey || _syncingCanvasChild || signal.Revision <= _lastSyncedCanvasRevision) { return Task.CompletedTask; }
        return Show(State with { SelectedElementId = null, Status = $"Canvas cleared (canvas rev {signal.Revision})" });
    }

    private async Task TrySelectCanvasElementAsync(string elementId)
    {
        try
        {
            if (Context.ClassOf("control.canvas") is null || !string.Equals(State.ViewLens, "canvas", StringComparison.OrdinalIgnoreCase)) { return; }
            await Send(new Command(CanvasChildKey, "control.select", RuntimeProtocol.SerializeToElement(new Select(elementId), typeof(Select))));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnSelectingCanvasElement(_logger, error);
        }
    }

    private async Task EnsureInitialCanvasSyncedAsync()
    {
        if (State.Elements.Length == 0) { return; }
        if (await TryReadCanvasViewAsync() is { Elements.Count: 0 }) { await SyncCanvasChildAsync(State); }
    }

    private async Task ReconcileFromLiveCanvasAsync(string? selectedId, string status)
    {
        if (await TryReadCanvasViewAsync() is { Elements.Count: > 0 } canvasView)
        {
            var reconciledContent = MarkdrawSceneEngine.ReconcileCanvasSnapshot(State.Content, canvasView.Elements, canvasView.Edges);
            var elements = MarkdrawSceneEngine.ParseSceneElements(reconciledContent);
            if (elements.Length > 0)
            {
                await Show(State with { Content = reconciledContent, Elements = elements, Revision = State.Revision + 1, SelectedElementId = selectedId, Status = status });
                return;
            }
        }
        await Show(State with { SelectedElementId = selectedId, Status = status });
    }

    private async Task<CanvasView?> TryReadCanvasViewAsync()
    {
        if (!IsAttached || Context.ClassOf("control.canvas") is null) { return null; }
        try
        {
            if (await ReadChild(CanvasChildKey) is not { } published) { return null; }
            return (RuntimeProtocol.Deserialize(published.View, typeof(View)) as View)?.Root as CanvasView;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnReadingLiveCanvas(_logger, error);
            return null;
        }
    }

    private async Task SyncCanvasChildAsync(MarkdrawAppState state)
    {
        if (!IsAttached || Context.ClassOf("control.canvas") is null) { return; }
        _syncingCanvasChild = true;
        try
        {
            await Send(new Command(CanvasChildKey, "control.clear"));
            var nodeIds = await SendNodesToCanvasAsync(state.Elements);
            await SendEdgesToCanvasAsync(state.Elements, nodeIds);
            if (await TryReadCanvasViewAsync() is { } synced) { _lastSyncedCanvasRevision = Math.Max(_lastSyncedCanvasRevision, synced.Revision); }
        }
        finally { _syncingCanvasChild = false; }
    }

    private async Task<HashSet<string>> SendNodesToCanvasAsync(MarkdrawElementSummary[] elements)
    {
        var nodeIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var el in elements.Where(e => e.Kind is not ("arrow" or "line")))
        {
            nodeIds.Add(el.Id);
            var addCmd = new AddNode(el.Id, el.Kind, string.IsNullOrWhiteSpace(el.Label) ? el.Id : el.Label, el.X, el.Y, Math.Max(40, el.Width), Math.Max(32, el.Height), el.Color);
            await Send(new Command(CanvasChildKey, "control.addNode", RuntimeProtocol.SerializeToElement(addCmd, typeof(AddNode))));
        }
        return nodeIds;
    }

    private async Task SendEdgesToCanvasAsync(MarkdrawElementSummary[] elements, HashSet<string> nodeIds)
    {
        foreach (var edge in elements.Where(e => e.Kind is "arrow" or "line"))
        {
            if (string.IsNullOrWhiteSpace(edge.FromId) || string.IsNullOrWhiteSpace(edge.ToId) || !nodeIds.Contains(edge.FromId) || !nodeIds.Contains(edge.ToId)) { continue; }
            var connectCmd = new ConnectEdge(edge.Id, edge.FromId, edge.ToId, string.IsNullOrWhiteSpace(edge.Label) ? null : edge.Label, Directed: edge.Kind != "line");
            await Send(new Command(CanvasChildKey, "control.connectEdge", RuntimeProtocol.SerializeToElement(connectCmd, typeof(ConnectEdge))));
        }
    }
}
