using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.UI.Controls;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.Markdraw.Screens;

[Neuron("app.markdraw"), Screen("app.markdraw", Title = "Markdraw", Icon = "pen-tool", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed partial class MarkdrawApp : AggregateScreen<MarkdrawAppState>
{
    public const string CanvasChildKey = "markdraw-canvas";
    public const string AppName = "markdraw";

    private readonly ILogger _logger;
    private bool _syncingCanvasChild;
    private int _lastSyncedCanvasRevision;

    [ActivatorUtilitiesConstructor]
    public MarkdrawApp(ILogger<MarkdrawApp> logger) => _logger = logger;

    public static string DefaultArchitectureScene => MarkdrawScenes.Architecture;
    public static string DefaultPipelineScene => MarkdrawScenes.Pipeline;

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

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await FollowChild<IMarkdrawCanvas, CanvasElementAdded>(CanvasChildKey);
        await FollowChild<IMarkdrawCanvas, CanvasEdgeConnected>(CanvasChildKey);
        await FollowChild<IMarkdrawCanvas, CanvasElementUpdated>(CanvasChildKey);
        await FollowChild<IMarkdrawCanvas, CanvasSceneImported>(CanvasChildKey);
        await FollowChild<IMarkdrawCanvas, CanvasCleared>(CanvasChildKey);
        await FollowChild<IMarkdrawCanvas, SelectionChanged>(CanvasChildKey);
        await EnsureInitialCanvasSyncedAsync();
    }

    [On]
    public async Task Open(MarkdrawOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var doc = ResolveTargetDoc(request.Document);
        var content = !string.IsNullOrWhiteSpace(request.Template) ? SelectTemplateContent(request.Template, doc) : State.Content;
        if (string.IsNullOrWhiteSpace(request.Template) && await ReadFromWorkspaceAsync(doc) is { Length: > 0 } saved) { content = saved; }
        var elements = MarkdrawSceneEngine.ParseSceneElements(content);
        if (elements.Length == 0)
        {
            content = DefaultArchitectureScene;
            elements = MarkdrawSceneEngine.ParseSceneElements(content);
        }

        var next = State with
        {
            ActiveDocument = doc,
            Format = InferFormat(doc, content),
            Content = content,
            Elements = elements,
            Status = $"Opened {doc} ({elements.Length} canvas element(s), rev {State.Revision})",
        };
        await Show(next);
        await SyncCanvasChildAsync(next);
    }

    [On]
    public async Task ReadCanvas(MarkdrawReadCanvas request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var doc = ResolveTargetDoc(request.Document);
        var elements = MarkdrawSceneEngine.ParseSceneElements(State.Content);
        if (elements.Length == 0) { elements = State.Elements; }
        await Show(State with { ActiveDocument = doc, Elements = elements, Status = $"Read {elements.Length} element(s) from {doc} (rev {State.Revision})" });
    }

    [On]
    public async Task SyncScene(MarkdrawSyncScene request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var doc = ResolveTargetDoc(request.Document);
        var rawContent = request.Content is null ? State.Content : UnescapeIncomingScene(request.Content);
        var elements = MarkdrawSceneEngine.ParseSceneElements(rawContent);
        if (request.Content is not null && Decision.Check("sync-scene", MarkdrawAppState.NonEmptyDiagramSceneRule(rawContent, elements)) is { } rejected)
        {
            await ApplyDecisionAsync(rejected);
            return;
        }

        var nextRev = State.Revision + 1;
        var next = State with
        {
            ActiveDocument = doc,
            Format = NormalizeSceneFormat(request.Format, doc, rawContent),
            Content = rawContent,
            Revision = nextRev,
            Elements = elements,
            LastMutationSummary = $"Synced live canvas to {doc} ({elements.Length} element(s), rev {nextRev})",
            Status = $"Synced {doc} · {elements.Length} element(s) · rev {nextRev}",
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

        var nextRev = State.Revision + 1;
        var next = State with
        {
            ActiveDocument = doc,
            Format = InferFormat(doc, mergedContent),
            Content = mergedContent,
            Revision = nextRev,
            Elements = elements,
            LastMutationSummary = mutationSummary,
            Status = $"{mutationSummary} · Saved to {doc} (rev {nextRev})",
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
        var elements = MarkdrawSceneEngine.ParseSceneElements(generated);
        var nextRev = State.Revision + 1;
        var summary = $"Generated data-flow diagram '{title}' ({elements.Length} elements) in {doc}";
        var next = State with
        {
            ActiveDocument = doc,
            Format = "markdraw",
            Content = generated,
            Revision = nextRev,
            Elements = elements,
            LastMutationSummary = summary,
            Status = $"{summary} (rev {nextRev})",
        };
        await Show(next);
        await SyncCanvasChildAsync(next);
    }

    [On]
    public async Task Save(MarkdrawSave request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var doc = ResolveTargetDoc(request.Document);
        var content = request.Content is null ? State.Content : UnescapeIncomingScene(request.Content);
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
        if (decision.IsRefused) { await ApplyDecisionAsync(decision); return; }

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

    protected override Node Render(MarkdrawAppState state)
    {
        var docName = Path.GetFileName(state.ActiveDocument);
        Node? canvasChild = string.Equals(state.ViewLens, "dsl", StringComparison.OrdinalIgnoreCase)
            ? null
            : Child<IMarkdrawCanvas, CanvasProps>(
                CanvasChildKey,
                new CanvasProps(Title: $"Markdraw · {docName}", Document: state.ActiveDocument, ShowGrid: true, IsEnabled: true, AutomationName: $"Markdraw Canvas {docName}", SelectedElementId: state.SelectedElementId));
        return MarkdrawView.Render(state, canvasChild, LastRejection, this.Controls());
    }
}
