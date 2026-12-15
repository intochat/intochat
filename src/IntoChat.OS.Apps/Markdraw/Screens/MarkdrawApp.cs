/*
# Markdraw
Role: Default
Shipped: true
Operations: open, read-canvas, sync-scene, patch-elements, from-data, save, export

Excalidraw-inspired interactive diagram, architecture, and data-flow canvas studio powered by the control.canvas neuron.
Keeps the active .markdraw scene in its own state and saves and exports it as workspace files (/work/*, through
IWorkspaceFiles), and exposes co-drawing operations (read-canvas, patch-elements, from-data, sync-scene) so both the user and Ino can inspect
and mutate the exact same live canvas without overwriting hand-drawn strokes.
*/
using System.Globalization;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.UI.Controls;
using IntoChat.Markdraw.Contracts;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.Markdraw.Screens;

[Signal("markdraw.open")]
public sealed partial record MarkdrawOpen(string? Document = null, string? Template = null) : Signal;

[Signal("markdraw.read-canvas")]
public sealed partial record MarkdrawReadCanvas(string? Document = null) : Signal;

[Signal("markdraw.sync-scene")]
public sealed partial record MarkdrawSyncScene(string? Content = null, string? Document = null, string? Format = null) : Signal;

[Signal("markdraw.patch-elements")]
public sealed partial record MarkdrawPatchElements(string? Prompt = null, string? AddOrUpdateDsl = null, string? RemoveIdsCsv = null, string? Document = null) : Signal;

[Signal("markdraw.from-data")]
public sealed partial record MarkdrawFromData(string? Title = null, string? ColumnsCsv = null, string? RowsSummary = null, string? SourceUri = null, string? Document = null) : Signal;

[Signal("markdraw.save")]
public sealed partial record MarkdrawSave(string? Document = null, string? Content = null) : Signal;

[Signal("markdraw.export")]
public sealed partial record MarkdrawExport(string? Format = null, string? TargetPath = null) : Signal;

[Signal("markdraw.select-tool")]
public sealed partial record MarkdrawSelectTool(string? Tool = null) : Signal;

[Signal("markdraw.set-zoom")]
public sealed partial record MarkdrawSetZoom(int Percent = 100) : Signal;

[Signal("markdraw.select-layer")]
public sealed partial record MarkdrawSelectLayer(int Layer = 1) : Signal;

[Signal("markdraw.switch-template")]
public sealed partial record MarkdrawSwitchTemplate(string? Template = null) : Signal;

[Signal("markdraw.set-view-lens")]
public sealed partial record MarkdrawSetViewLens(string? Lens = null, string? Id = null) : Signal;

[Signal("markdraw.select-element")]
public sealed partial record MarkdrawSelectElement(string? ElementId = null, string? Id = null) : Signal;

[Neuron("app.markdraw"), Screen("app.markdraw", Title = "Markdraw", Icon = "pen-tool", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed partial class MarkdrawApp : AggregateScreen<MarkdrawAppState>
{
    public const string CanvasChildKey = "markdraw-canvas";

    private readonly ILogger _logger;
    private bool _syncingCanvasChild;
    private int _lastSyncedCanvasRevision;

    public MarkdrawApp() : this(null) { }

    [ActivatorUtilitiesConstructor]
    public MarkdrawApp(ILogger<MarkdrawApp>? logger = null)
        => _logger = (ILogger?)logger ?? NullLogger<MarkdrawApp>.Instance;

    // The brain's workspace files: a saved scene and an export are written there, and an existing document is opened from it.
    private IWorkspaceFiles? WorkspaceFiles
    {
        get
        {
            var type = DefaultNeuronTypeAttribute.Of(typeof(IWorkspaceFiles));
            return type is not null && Context.ClassOf(type) is not null ? Brain.Get<IWorkspaceFiles>(WorkspaceFilesDefaults.Key) : null;
        }
    }

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await FollowChild<IMarkdrawCanvasMount, CanvasElementAdded>(CanvasChildKey);
        await FollowChild<IMarkdrawCanvasMount, CanvasEdgeConnected>(CanvasChildKey);
        await FollowChild<IMarkdrawCanvasMount, CanvasElementUpdated>(CanvasChildKey);
        await FollowChild<IMarkdrawCanvasMount, CanvasSceneImported>(CanvasChildKey);
        await FollowChild<IMarkdrawCanvasMount, CanvasCleared>(CanvasChildKey);
        await FollowChild<IMarkdrawCanvasMount, SelectionChanged>(CanvasChildKey);
        await EnsureInitialCanvasSyncedAsync();
    }

    public const string DefaultArchitectureScene =
        "# IntoChat Neuron & Data Architecture\n\n" +
        "Interactive `.markdraw` canvas shared between you and **Ino**. Draw freely on the canvas or ask Ino to add nodes, connect arrows, or diagram any dataset.\n\n" +
        "```markdraw\n" +
        "@background #0f172a\n" +
        "@grid 20\n\n" +
        "frame \"DigitalBrain OS · Live Co-Drawing Canvas\" id=os-frame at 40,40 size 880x440\n" +
        "rect \"Ino Assistant (apps/ino)\" id=ino-agent at 80,110 size 220x80 fill=#1e1b4b color=#818cf8 rounded=12\n" +
        "rect \"Files VFS (/work/*)\" id=files-vfs at 370,110 size 210x80 fill=#064e3b color=#34d399 rounded=12\n" +
        "rect \"Data Analytics Engine\" id=data-engine at 650,110 size 220x80 fill=#1e3a8a color=#60a5fa rounded=12\n" +
        "rect \"Markdraw Studio (apps/markdraw)\" id=markdraw-studio at 220,280 size 240x84 fill=#065f46 color=#10b981 rounded=12\n" +
        "diamond \"Interactive Charts & Tables\" id=chart-view at 560,280 size 230x84 fill=#3b0764 color=#c084fc\n\n" +
        "arrow ino-agent -> files-vfs \"Read / Write VFS\" color=#34d399\n" +
        "arrow files-vfs -> data-engine \"CSV / JSON / SQL\" color=#60a5fa\n" +
        "arrow ino-agent -> markdraw-studio \"patch-elements\" color=#10b981\n" +
        "arrow data-engine -> chart-view \"Visualize\" color=#c084fc\n" +
        "arrow data-engine -> markdraw-studio \"from-data\" color=#38bdf8\n" +
        "```";

    public const string DefaultPipelineScene = """
        # IntoChat Data & Deal Pipeline Flow

        ```markdraw
        @background #0f172a
        @grid 20

        rect "CRM Opportunities (5 deals)" id=crm-source at 80,120 size 220x80 fill=#1e3a8a color=#60a5fa rounded=10
        diamond "Stage Filter (Proposal / Contract)" id=stage-filter at 370,115 size 220x90 fill=#422006 color=#f59e0b
        rect "Enterprise Pilot (€240,000)" id=deal-enterprise-pilot at 660,70 size 220x70 fill=#064e3b color=#34d399 rounded=10
        rect "Depot Software (€186,000)" id=deal-depot at 660,175 size 220x70 fill=#1e1b4b color=#818cf8 rounded=10
        rect "Executive Chart & Brief" id=exec-brief at 370,290 size 230x76 fill=#3b0764 color=#c084fc rounded=10

        arrow crm-source -> stage-filter "SQL / CSV Query" color=#60a5fa
        arrow stage-filter -> deal-enterprise-pilot "Top 1" color=#34d399
        arrow stage-filter -> deal-depot "Top 2" color=#818cf8
        arrow stage-filter -> exec-brief "Aggregate €627.7k" color=#c084fc
        ```
        """;

    public const string AppName = "markdraw";

    public static AppBundle Bundle => AppBundle.FromScreen<MarkdrawApp>(
        "markdraw", "1.0.0",
        description: "Excalidraw-inspired diagram, whiteboard, and architecture studio with .markdraw Markdown sketch blocks, .excalidraw JSON interop, and shared Ino co-drawing.",
        operations:
        [
            new("open", "Open a .markdraw or .excalidraw file of the workspace or initialize an architecture/data-flow template."),
            new("read-canvas", "Inspect all shapes, nodes, text labels, and arrows currently on the active Markdraw canvas."),
            new("sync-scene", "Synchronize interactive user canvas edits from the live Canvas control."),
            new("patch-elements", "Co-draw on the active canvas by adding, updating, or connecting nodes and arrows without losing user strokes."),
            new("from-data", "Generate or update an interactive data-flow or schema diagram on the canvas from a dataset or SQL table."),
            new("save", "Save the active .markdraw or .excalidraw document to the workspace (/work/*)."),
            new("export", "Export the active Markdraw scene to .excalidraw JSON or .svg vector format in the workspace."),
        ],
        studio: true,
        toolbar: [new("open", Icon: "pen-tool", Label: "Open Canvas"), new("save", Icon: "save", Label: "Save to Files"), new("export", Icon: "download", Label: "Export .excalidraw")]);

    public new MarkdrawAppState State => base.State;
    public View Render() => PreviewView(State);

    [On]
    public async Task Open(MarkdrawOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var doc = ResolveTargetDoc(request.Document);
        var content = !string.IsNullOrWhiteSpace(request.Template) ? SelectTemplateContent(request.Template, doc) : State.Content;
        if (string.IsNullOrWhiteSpace(request.Template) && await ReadFromWorkspaceAsync(doc) is { Length: > 0 } saved) { content = saved; }
        var drawings = State.WorkspaceDrawings;

        var elements = MarkdrawSceneEngine.ParseSceneElements(content);
        if (elements.Length == 0)
        {
            content = DefaultArchitectureScene;
            elements = MarkdrawSceneEngine.ParseSceneElements(content);
        }

        var next = State with { ActiveDocument = doc, Format = InferFormat(doc, content), Content = content, Elements = elements, WorkspaceDrawings = drawings, Status = $"Opened {doc} ({elements.Length} canvas element(s), rev {State.Revision})" };
        await Show(next);
        await SyncCanvasChildAsync(next);
    }

    [On]
    public async Task ReadCanvas(MarkdrawReadCanvas request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var doc = ResolveTargetDoc(request.Document);
        var content = State.Content;
        var elements = MarkdrawSceneEngine.ParseSceneElements(content);
        if (elements.Length == 0)
        {
            content = State.Content;
            elements = State.Elements;
        }

        await Show(State with { ActiveDocument = doc, Content = content, Elements = elements, Status = $"Read {elements.Length} element(s) from {doc} (rev {State.Revision})" });
    }

    [On]
    public async Task SyncScene(MarkdrawSyncScene request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var doc = ResolveTargetDoc(request.Document);
        var rawContent = request.Content is null ? State.Content : UnescapeIncomingScene(request.Content, _logger);
        var elements = MarkdrawSceneEngine.ParseSceneElements(rawContent);
        if (request.Content is not null && Decision.Check("sync-scene", MarkdrawAppState.NonEmptyDiagramSceneRule(rawContent, elements)) is { } rejected)
        {
            await ApplyDecisionAsync(rejected);
            return;
        }

        var format = NormalizeSceneFormat(request.Format, doc, rawContent);
        var (savedDoc, drawings) = (doc, State.WorkspaceDrawings);
        var nextRev = State.Revision + 1;
        var next = State with
        {
            ActiveDocument = savedDoc,
            Format = format,
            Content = rawContent,
            Revision = nextRev,
            Elements = elements,
            WorkspaceDrawings = drawings,
            LastMutationSummary = $"Synced live canvas to {savedDoc} ({elements.Length} element(s), rev {nextRev})",
            Status = $"Synced {savedDoc} · {elements.Length} element(s) · rev {nextRev}",
        };
        await Show(next);
        await SyncCanvasChildAsync(next);
    }

    [On]
    public async Task PatchElements(MarkdrawPatchElements request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var doc = ResolveTargetDoc(request.Document);
        var (mergedContent, mutationSummary) = MarkdrawSceneEngine.ApplyCoDrawingPatch(State.Content, request.Prompt, request.AddOrUpdateDsl, request.RemoveIdsCsv);
        var elements = MarkdrawSceneEngine.ParseSceneElements(mergedContent);
        if (Decision.Check("patch-elements", MarkdrawAppState.NonEmptyDiagramSceneRule(mergedContent, elements)) is { } rejected)
        {
            await ApplyDecisionAsync(rejected);
            return;
        }

        var (savedDoc, drawings) = (doc, State.WorkspaceDrawings);
        var nextRev = State.Revision + 1;
        var next = State with
        {
            ActiveDocument = savedDoc,
            Format = InferFormat(savedDoc, mergedContent),
            Content = mergedContent,
            Revision = nextRev,
            Elements = elements,
            WorkspaceDrawings = drawings,
            LastMutationSummary = mutationSummary,
            Status = $"{mutationSummary} · Saved to {savedDoc} (rev {nextRev})",
        };
        await Show(next);
        await SyncCanvasChildAsync(next);
    }

    [On]
    public async Task FromData(MarkdrawFromData request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var title = string.IsNullOrWhiteSpace(request.Title) ? "Pipeline Opportunities by Amount" : request.Title.Trim();
        var doc = string.IsNullOrWhiteSpace(request.Document) ? "/work/data-lineage.markdraw" : NormalizeDocumentPath(request.Document);
        var cols = (request.ColumnsCsv ?? "Opportunity, Account, Stage, Amount").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var rowsSummary = string.IsNullOrWhiteSpace(request.RowsSummary) ? "5 rows · Total €627,700 · Top: Enterprise pilot (€240,000)" : request.RowsSummary.Trim();
        var sourceUri = string.IsNullOrWhiteSpace(request.SourceUri) ? "neuron://local/postgres/main" : request.SourceUri.Trim();

        var generated = MarkdrawSceneEngine.BuildDataLineageMarkdraw(title, cols, rowsSummary, sourceUri);
        var (savedDoc, drawings) = (doc, State.WorkspaceDrawings);
        var elements = MarkdrawSceneEngine.ParseSceneElements(generated);
        var nextRev = State.Revision + 1;
        var summary = $"Generated data-flow diagram '{title}' ({elements.Length} elements) in {savedDoc}";
        var next = State with { ActiveDocument = savedDoc, Format = "markdraw", Content = generated, Revision = nextRev, Elements = elements, WorkspaceDrawings = drawings, LastMutationSummary = summary, Status = $"{summary} (rev {nextRev})" };
        await Show(next);
        await SyncCanvasChildAsync(next);
    }

    [On]
    public async Task Save(MarkdrawSave request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var doc = ResolveTargetDoc(request.Document);
        var content = request.Content is null ? State.Content : UnescapeIncomingScene(request.Content, _logger);
        var elements = MarkdrawSceneEngine.ParseSceneElements(content);
        if (request.Content is not null && Decision.Check("save", MarkdrawAppState.NonEmptyDiagramSceneRule(content, elements)) is { } rejected)
        {
            await ApplyDecisionAsync(rejected);
            return;
        }

        var failed = await WriteToWorkspaceAsync(doc, content);
        var drawings = failed is null ? Drawn(doc) : State.WorkspaceDrawings;
        var status = failed is null
            ? $"Saved {doc} to the workspace ({elements.Length} element(s), rev {State.Revision})"
            : $"Kept {doc} in this canvas ({elements.Length} element(s), rev {State.Revision}); not saved to the workspace: {failed}";
        await Show(State with { ActiveDocument = doc, Format = InferFormat(doc, content), Content = content, Elements = elements, WorkspaceDrawings = drawings, Status = status });
    }

    [On]
    public async Task Export(MarkdrawExport request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var effectiveFormat = string.IsNullOrWhiteSpace(request.Format) ? "excalidraw" : request.Format.Trim().TrimStart('.').ToLowerInvariant();
        var stem = Path.GetFileNameWithoutExtension(State.ActiveDocument);
        var targetPath = string.IsNullOrWhiteSpace(request.TargetPath)
            ? $"/work/{(string.IsNullOrWhiteSpace(stem) ? "architecture" : stem)}.{effectiveFormat}"
            : NormalizeExportPath(request.TargetPath, effectiveFormat);

        var decision = State.RecordExport(effectiveFormat, targetPath);
        if (decision.IsRefused)
        {
            await ApplyDecisionAsync(decision);
            return;
        }

        var payload = effectiveFormat switch
        {
            "svg" => MarkdrawSceneEngine.RenderSvgPreview(State.Elements),
            "markdraw" => State.Content,
            _ => MarkdrawSceneEngine.RenderExcalidrawJson(State.Elements),
        };

        var failed = await WriteToWorkspaceAsync(targetPath, payload);

        await Show(decision.Next with
        {
            LastExportPath = targetPath,
            WorkspaceDrawings = failed is null ? Drawn(targetPath) : State.WorkspaceDrawings,
            Status = failed is null
                ? $"Exported {State.Elements.Length} element(s) to {targetPath} ({effectiveFormat})"
                : $"Exported {State.Elements.Length} element(s) as {effectiveFormat}, kept in this canvas; not written to {targetPath}: {failed}",
        });
    }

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
        if (decision.IsAccepted && decision.Next is { } next)
        {
            await SyncCanvasChildAsync(next);
        }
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
        if (decision.IsAccepted && !string.IsNullOrWhiteSpace(targetId))
        {
            await TrySelectCanvasElementAsync(targetId.Trim());
        }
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
        await ReconcileFromLiveCanvasAsync(
            selectedId: signal.Id,
            status: $"Canvas element '{signal.Id}' added (canvas rev {signal.Revision})");
    }

    [On]
    public async Task OnCanvasEdgeConnected(CanvasEdgeConnected signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (SignalChild != CanvasChildKey || _syncingCanvasChild || signal.Revision <= _lastSyncedCanvasRevision) { return; }
        await ReconcileFromLiveCanvasAsync(
            selectedId: State.SelectedElementId,
            status: $"Connected {signal.FromNodeId} -> {signal.ToNodeId} (canvas rev {signal.Revision})");
    }

    [On]
    public async Task OnCanvasElementUpdated(CanvasElementUpdated signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (SignalChild != CanvasChildKey || _syncingCanvasChild || signal.Revision <= _lastSyncedCanvasRevision) { return; }
        await ReconcileFromLiveCanvasAsync(
            selectedId: signal.Id,
            status: $"Updated canvas element '{signal.Id}' (canvas rev {signal.Revision})");
    }

    [On]
    public async Task OnCanvasSceneImported(CanvasSceneImported signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (SignalChild != CanvasChildKey || _syncingCanvasChild || signal.Revision <= _lastSyncedCanvasRevision) { return; }
        await ReconcileFromLiveCanvasAsync(
            selectedId: null,
            status: $"Imported {signal.NodeCount} node(s) and {signal.EdgeCount} edge(s) (canvas rev {signal.Revision})");
    }

    [On]
    public Task OnCanvasCleared(CanvasCleared signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (SignalChild != CanvasChildKey || _syncingCanvasChild || signal.Revision <= _lastSyncedCanvasRevision) { return Task.CompletedTask; }
        return Show(State with
        {
            SelectedElementId = null,
            Status = $"Canvas cleared (canvas rev {signal.Revision})",
        });
    }

    protected override Node Render(MarkdrawAppState state)
    {
        var isDslLens = string.Equals(state.ViewLens, "dsl", StringComparison.OrdinalIgnoreCase);
        Node? canvasChild = isDslLens
            ? null
            : Child<IMarkdrawCanvasMount, CanvasProps>(
                CanvasChildKey,
                new CanvasProps(
                    Title: $"Markdraw · {Path.GetFileName(state.ActiveDocument)}",
                    Document: state.ActiveDocument,
                    ShowGrid: true,
                    IsEnabled: true,
                    AutomationName: $"Markdraw Canvas {Path.GetFileName(state.ActiveDocument)}",
                    SelectedElementId: state.SelectedElementId));

        return MarkdrawView.Render(state, canvasChild, LastRejection, this.Controls());
    }

    private async Task TrySelectCanvasElementAsync(string elementId)
    {
        try
        {
            if (Context.ClassOf("control.canvas") is null || !string.Equals(State.ViewLens, "canvas", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            await Send(new Command(
                CanvasChildKey,
                "control.select",
                RuntimeProtocol.SerializeToElement(new Select(elementId), typeof(Select))));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Selecting_canvas_child_element_skipp(_logger, error);
        }
    }

    private async Task EnsureInitialCanvasSyncedAsync()
    {
        if (State.Elements.Length == 0) { return; }
        var liveView = await TryReadCanvasViewAsync();
        if (liveView is { Elements.Count: 0 })
        {
            await SyncCanvasChildAsync(State);
        }
    }

    private async Task ReconcileFromLiveCanvasAsync(string? selectedId, string status)
    {
        if (await TryReadCanvasViewAsync() is { Elements.Count: > 0 } canvasView)
        {
            var reconciledContent = MarkdrawSceneEngine.ReconcileCanvasSnapshot(State.Content, canvasView.Elements, canvasView.Edges);
            var elements = MarkdrawSceneEngine.ParseSceneElements(reconciledContent);
            if (elements.Length > 0)
            {
                await Show(State with
                {
                    Content = reconciledContent,
                    Elements = elements,
                    Revision = State.Revision + 1,
                    SelectedElementId = selectedId,
                    Status = status,
                });
                return;
            }
        }

        await Show(State with
        {
            SelectedElementId = selectedId,
            Status = status,
        });
    }

    private async Task<CanvasView?> TryReadCanvasViewAsync()
    {
        if (!IsAttached)
        {
            return null;
        }

        try
        {
            if (Context.ClassOf("control.canvas") is null)
            {
                return null;
            }

            if (await ReadChild(CanvasChildKey) is not { } published)
            {
                return null;
            }

            var view = RuntimeProtocol.Deserialize(published.View, typeof(View)) as View;
            return view?.Root as CanvasView;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Reading_live_control_canvas_snapshot(_logger, error);
            return null;
        }
    }

    private async Task SyncCanvasChildAsync(MarkdrawAppState state)
    {
        if (!IsAttached || Context.ClassOf("control.canvas") is null)
        {
            return;
        }

        _syncingCanvasChild = true;
        try
        {
            await Send(new Command(CanvasChildKey, "control.clear"));
            var nodeIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var el in state.Elements.Where(e => e.Kind is not ("arrow" or "line")))
            {
                nodeIds.Add(el.Id);
                var addCmd = new AddNode(el.Id, el.Kind, string.IsNullOrWhiteSpace(el.Label) ? el.Id : el.Label, el.X, el.Y, Math.Max(40, el.Width), Math.Max(32, el.Height), el.Color);
                await Send(new Command(
                    CanvasChildKey,
                    "control.addNode",
                    RuntimeProtocol.SerializeToElement(addCmd, typeof(AddNode))));
            }
            foreach (var edge in state.Elements.Where(e => e.Kind is "arrow" or "line"))
            {
                if (string.IsNullOrWhiteSpace(edge.FromId) || string.IsNullOrWhiteSpace(edge.ToId)) { continue; }
                if (!nodeIds.Contains(edge.FromId) || !nodeIds.Contains(edge.ToId)) { continue; }
                var connectCmd = new ConnectEdge(edge.Id, edge.FromId, edge.ToId, string.IsNullOrWhiteSpace(edge.Label) ? null : edge.Label, Directed: edge.Kind != "line");
                await Send(new Command(
                    CanvasChildKey,
                    "control.connectEdge",
                    RuntimeProtocol.SerializeToElement(connectCmd, typeof(ConnectEdge))));
            }

            if (await TryReadCanvasViewAsync() is { } syncedCanvas)
            {
                _lastSyncedCanvasRevision = Math.Max(_lastSyncedCanvasRevision, syncedCanvas.Revision);
            }
        }
        finally
        {
            _syncingCanvasChild = false;
        }
    }

    private string ResolveTargetDoc(string? requestedDoc) =>
        string.IsNullOrWhiteSpace(requestedDoc)
            ? (string.IsNullOrWhiteSpace(State.ActiveDocument) ? "/work/architecture.markdraw" : State.ActiveDocument)
            : NormalizeDocumentPath(requestedDoc);

    private static string SelectTemplateContent(string template, string targetDoc) =>
        template.Trim().ToLowerInvariant() is "pipeline" or "crm" or "sales" || targetDoc.Contains("pipeline", StringComparison.OrdinalIgnoreCase)
            ? DefaultPipelineScene
            : DefaultArchitectureScene;

    private static string UnescapeIncomingScene(string content, ILogger logger)
    {
        if (content.StartsWith('"') && content.EndsWith('"') && content.Length >= 2)
        {
            try { return System.Text.RegularExpressions.Regex.Unescape(content[1..^1]); }
            catch (Exception ex) { Warn_Failed_to_unescape_incoming_scene_st(logger, ex); }
        }
        return content;
    }

    private static string NormalizeSceneFormat(string? requestedFormat, string docPath, string content)
    {
        var clean = requestedFormat?.Trim().ToLowerInvariant();
        return clean is "markdraw" or "excalidraw" ? clean : InferFormat(docPath, content);
    }

    private static string InferFormat(string docPath, string content) =>
        docPath.EndsWith(".excalidraw", StringComparison.OrdinalIgnoreCase) || content.TrimStart().StartsWith('{') ? "excalidraw" : "markdraw";

    public static string NormalizeDocumentPath(string raw)
        => MarkdrawSceneEngine.StoredPath(raw, "/work/architecture.markdraw", ".markdraw");

    private static string NormalizeExportPath(string raw, string defaultFormat)
        => MarkdrawSceneEngine.StoredPath(raw, $"/work/architecture.{defaultFormat}", $".{defaultFormat}");

    private string[] Drawn(string path) => [.. State.WorkspaceDrawings.Append(path).Distinct(StringComparer.OrdinalIgnoreCase)];

    // The text of the workspace file at the path, or null when there is none (or no workspace).
    private async Task<string?> ReadFromWorkspaceAsync(string path)
    {
        if (WorkspaceFiles is not { } files) { return null; }
        try { return await files.Read(path) is { } bytes ? System.Text.Encoding.UTF8.GetString(bytes) : null; }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_reading_a_drawing_from_the_workspace(_logger, error);
            return null;
        }
    }

    // Writes the text as a workspace file; null when it is there, else why it is not.
    private async Task<string?> WriteToWorkspaceAsync(string path, string text)
    {
        if (WorkspaceFiles is not { } files) { return "this screen has no workspace."; }
        try
        {
            _ = await files.Write(path, System.Text.Encoding.UTF8.GetBytes(text));
            return null;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_writing_a_drawing_to_the_workspace(_logger, error);
            return error.Message;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Selecting canvas child element skipped.")]
    private static partial void Warn_Selecting_canvas_child_element_skipp(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading live control.canvas snapshot skipped.")]
    private static partial void Warn_Reading_live_control_canvas_snapshot(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to unescape incoming scene string; returning raw content.")]
    private static partial void Warn_Failed_to_unescape_incoming_scene_st(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "reading a drawing from the workspace")]
    private static partial void Warn_reading_a_drawing_from_the_workspace(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "writing a drawing to the workspace")]
    private static partial void Warn_writing_a_drawing_to_the_workspace(ILogger logger, Exception exception);
}
