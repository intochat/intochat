using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Confinement;
using IntoChat.Sdk.Storage.Signals;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Software.Files.Contracts;
using IntoChat.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Files.Internal;

[GenerateSerializer, Alias("files.screen-state")]
internal sealed record FilesScreenState(
    [property: Id(0)] string ActiveMountId = "all",
    [property: Id(1)] string CurrentPath = "",
    [property: Id(2)] string SearchQuery = "",
    [property: Id(3)] string TypeFilter = "all",
    [property: Id(4)] string SourceFilter = "all",
    [property: Id(5)] string ViewMode = "list",
    [property: Id(6)] string? SelectedFileId = null,
    [property: Id(7)] string? ContextMenuFileId = null,
    [property: Id(8)] FilesEntryRecord[]? Entries = null,
    [property: Id(9)] string? StatusBanner = null,
    [property: Id(10)] string[]? LeasedFolders = null)
{
    public FilesScreenState() : this("all", "", "", "all", "all", "list", null, null, null, null, null) { }
}

[Signal("files.explorer.open")]
public sealed record FilesOpen(string? Mount = null, string? Query = null, string? ViewMode = null) : Signal;

[Signal("files.refresh")]
public sealed record FilesRefresh : Signal;

[Signal("files.search")]
public sealed record FilesSearch(string? Value = null) : Signal;

[Signal("files.filter")]
public sealed record FilesToggleFilter(string? Value = null) : Signal;

[Signal("files.select-mount")]
public sealed record FilesSelectMount(string? Value = null) : Signal;

[Signal("files.toggle-view")]
public sealed record FilesToggleViewMode(string? Mode = null) : Signal;

[Signal("files.select-file")]
public sealed record FilesSelectFile(string Id) : Signal;

[Signal("files.context-menu")]
public sealed record FilesOpenContextMenu(string Id) : Signal;

[Signal("files.close-context-menu")]
public sealed record FilesCloseContextMenu : Signal;

[Signal("files.open-in-app")]
public sealed record FilesOpenInApp(string Id) : Signal;

[Signal("files.reset-filters")]
public sealed record FilesResetFilters : Signal;

[Signal("files.dismiss-banner")]
public sealed record FilesDismissBanner : Signal;

[Signal("files.navigate-up")]
public sealed record FilesNavigateUp : Signal;

[Signal("files.navigate-back")]
public sealed record FilesNavigateBack : Signal;

[Signal("files.breadcrumb-select")]
public sealed record FilesBreadcrumbSelect(string? Value = null) : Signal;

[Signal("files.toggle-new-folder")]
public sealed record FilesToggleNewFolder : Signal;

[Signal("files.new-folder-name")]
public sealed record FilesNewFolderNameChanged(string? Value = null) : Signal;

[Signal("files.create-folder-submit")]
public sealed record FilesCreateFolderSubmit : Signal;

[Signal("files.picker-filename")]
public sealed record FilesPickerFileNameChanged(string? Value = null) : Signal;

[Signal("files.picker-toggle-all")]
public sealed record FilesPickerToggleAllFiles : Signal;

[Signal("files.create-new")]
public sealed record FilesCreateNew(string? Value = null) : Signal;

[Signal("files.picker.confirm")]
public sealed record FilesConfirmPicker : Signal;

[Signal("files.picker.cancel")]
public sealed record FilesCancelPicker : Signal;

[Signal("files.picker.native-dialog")]
public sealed record FilesTriggerNativeDialog : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(FilesScreenState))]
[JsonSerializable(typeof(FilesEntryRecord))]
[JsonSerializable(typeof(FilesOpen))]
[JsonSerializable(typeof(FilesNavigateUp))]
[JsonSerializable(typeof(FilesNavigateBack))]
[JsonSerializable(typeof(FilesBreadcrumbSelect))]
[JsonSerializable(typeof(FilesToggleNewFolder))]
[JsonSerializable(typeof(FilesNewFolderNameChanged))]
[JsonSerializable(typeof(FilesCreateFolderSubmit))]
[JsonSerializable(typeof(FilesPickerFileNameChanged))]
[JsonSerializable(typeof(FilesPickerToggleAllFiles))]
[JsonSerializable(typeof(FilesCreateNew))]
[JsonSerializable(typeof(FilesConfirmPicker))]
[JsonSerializable(typeof(FilesCancelPicker))]
[JsonSerializable(typeof(FilesTriggerNativeDialog))]
internal sealed partial class FilesScreenJsonContext : JsonSerializerContext;

[GrainType("app.files")]
[OwnerSurface]
[Screen("app.files", Title = "Files", Icon = "folder", Category = "Workspace", Dock = 4)]
internal sealed class FilesScreen(
    [PersistentState("files-screen", "brain-state")] IPersistentState<FilesScreenState> state,
    IStorageMounts? mounts = null,
    IGrainSignalSink? signalSink = null,
    ILocalFolderLeaseBroker? leaseBroker = null)
    : Screen<FilesScreenState>(state), IFilesScreen
{
    private FilesEntryRecord[] _entries = [];
    private FilesLocalRoot[] _localRoots = [];
    private readonly Dictionary<string, string> _shaCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Stack<(string MountId, string Path)> _history = new();
    private bool _creatingFolder;
    private string _newFolderName = string.Empty;

    // Active DigitalBrain SelectFiles / SaveFile request state (ephemeral activation state)
    private string? _pickerKind; // "select" | "save"
    private string _pickerRequestId = string.Empty;
    private string? _pickerCallerAppId;
    private string _pickerFileName = string.Empty;
    private string[]? _pickerExtensions;
    private bool _pickerShowAllFiles;
    private bool _pickerAllowMultiple;

    internal IReadOnlyList<FilesEntryRecord> Entries => _entries;

    static FilesScreen()
    {
        RuntimeProtocol.Register(FilesScreenJsonContext.Default);
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<FilesScreen>(
        "files",
        "2.0.0",
        description: "Multi-source hierarchical Files Explorer and DigitalBrain SelectFiles/SaveFile picker with associated ArtCraft icons, breadcrumbs, and custody leases.",
        operations:
        [
            new("open", "Open Files Explorer on the requested mount or view mode."),
            new("refresh", "Refresh mounted storage providers."),
        ]);

    public View Render() => Preview(State);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        try
        {
            await BrowseCurrentAsync(State.ActiveMountId, State.CurrentPath, persistNavigation: false, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await ShowEphemeral(State with { StatusBanner = $"Could not load mounts: {ex.Message}" });
        }
    }

    protected override View Render(FilesScreenState s)
    {
        var isPicker = _pickerKind is "select" or "save";
        var activeExtFilter = isPicker && !_pickerShowAllFiles ? _pickerExtensions : null;
        var visible = FilesCatalogBuilder.FilterEntries(_entries, s.ActiveMountId, s.SourceFilter, s.TypeFilter, s.SearchQuery, activeExtFilter);
        var selected = visible.FirstOrDefault(e => string.Equals(e.Id, s.SelectedFileId, StringComparison.OrdinalIgnoreCase))
            ?? visible.FirstOrDefault(static e => !e.IsFolder)
            ?? visible.FirstOrDefault();

        if (isPicker)
        {
            return RenderPickerView(s, visible, selected);
        }

        return RenderExplorerView(s, visible, selected);
    }

    private View RenderExplorerView(FilesScreenState s, IReadOnlyList<FilesEntryRecord> visible, FilesEntryRecord? selected)
    {
        var topChildren = new List<Node>
        {
            RenderExplorerTopBar(s),
            RenderFilterStrip(s),
        };

        if (_creatingFolder)
        {
            topChildren.Add(new Row([
                new TextBox("textbox:new-folder-name", "New Folder", Value: _newFolderName, Placeholder: "Folder name…", LiveChange: true).Sends(new FilesNewFolderNameChanged()),
                new Button("btn:create-folder-confirm", "Create", Variant: ButtonVariant.Primary, Enabled: !string.IsNullOrWhiteSpace(_newFolderName)).Sends(new FilesCreateFolderSubmit()).WithSize(ControlSize.Sm),
                new Button("btn:create-folder-cancel", "Cancel", Variant: ButtonVariant.Ghost).Sends(new FilesToggleNewFolder()).WithSize(ControlSize.Sm),
            ]) { Extents = [1, 0, 0], Gap = 8, Padding = 8 });
        }

        if (s.StatusBanner is { Length: > 0 } banner)
        {
            topChildren.Add(new Banner(
                "banner:files-status",
                banner,
                Tone: "info",
                Action: new Button("btn:dismiss-status", "Dismiss", Variant: ButtonVariant.Ghost).Sends(new FilesDismissBanner()).WithSize(ControlSize.Sm)));
        }

        var listNode = string.Equals(s.ViewMode, "grid", StringComparison.OrdinalIgnoreCase)
            ? RenderThumbnailGrid(visible, selected)
            : RenderFileList(visible, selected, isPicker: false);

        var center = new SplitPane(
            Ratio: 0.19,
            LeadingExtent: 225,
            Gap: 12,
            Leading: RenderMountTree(s),
            Trailing: new SplitPane(
                Ratio: 0.69,
                LeadingExtent: 560,
                Gap: 12,
                Leading: new ScrollViewer("scroll:files-list", listNode, Padding: 10),
                Trailing: new ScrollViewer("scroll:files-inspector", RenderRichInspector(selected), Padding: 10)),
            ShellFrame: true);

        var folderCount = visible.Count(static e => e.IsFolder);
        var fileCount = visible.Count - folderCount;
        var statusBar = new StatusBar(
            Key: "status:files",
            Leading: [new Text($"{folderCount} folders · {fileCount} files") { Tone = "muted" }],
            Trailing: [new Badge("HardDenyList Active", Tone: "done")],
            Framed: true);

        var root = new DockPanel(
            Key: "dock:files-explorer",
            Top: new Column([.. topChildren]) { Gap = 6, Padding = 10 },
            Center: center,
            Bottom: statusBar);

        if (s.ContextMenuFileId is { Length: > 0 } ctxId
            && _entries.FirstOrDefault(e => string.Equals(e.Id, ctxId, StringComparison.OrdinalIgnoreCase)) is { } ctxFile)
        {
            return new View(
                "Files",
                new Column([
                    root,
                    new ModalOverlay(
                        Key: "modal:file-context-menu",
                        Title: ctxFile.Name,
                        Content: RenderContextMenu(ctxFile),
                        Width: 320,
                        OnClose: ScreenCommands.Sends(new FilesCloseContextMenu())),
                ]) { Gap = 0 });
        }

        return new View("Files", root);
    }

    private View RenderPickerView(FilesScreenState s, IReadOnlyList<FilesEntryRecord> visible, FilesEntryRecord? selected)
    {
        var isSave = string.Equals(_pickerKind, "save", StringComparison.OrdinalIgnoreCase);
        var callerLabel = string.IsNullOrWhiteSpace(_pickerCallerAppId)
            ? "Studio"
            : char.ToUpperInvariant(_pickerCallerAppId[0]) + _pickerCallerAppId[1..];
        var nativeLabel = isSave ? "Save to This PC (Windows Dialog)…" : "Browse This PC (Windows Dialog)…";

        var headerRow = new Row([
            new Heading(isSave ? $"Save {callerLabel} Document" : $"Open in {callerLabel}", 3),
            new Row([
                new Button("btn:picker-native", nativeLabel, Variant: ButtonVariant.Secondary, Icon: "folder-open").Sends(new FilesTriggerNativeDialog()).WithSize(ControlSize.Sm),
                new IconButton("btn:picker-close", "x", "Cancel").Sends(new FilesCancelPicker()).SkipTabStop(),
            ]) { Gap = 8 },
        ]) { Justify = "between", Padding = 4 };

        var navItems = new List<Node>
        {
            new IconButton("btn:nav-back", "arrow-left", "Back", Enabled: _history.Count > 0).Sends(new FilesNavigateBack()),
            new IconButton("btn:nav-up", "arrow-up", "Up", Enabled: !string.IsNullOrEmpty(s.CurrentPath)).Sends(new FilesNavigateUp()),
            RenderBreadcrumbs(s),
            new TextBox("textbox:files-search", "Search", Kind: TextBoxKind.Search, Value: s.SearchQuery, Placeholder: "Filter files…", LiveChange: true).Sends(new FilesSearch()),
        };
        var navExtents = new List<double> { 0, 0, 1, 0.45 };
        if (_pickerExtensions is { Length: > 0 })
        {
            navItems.Add(new Button(
                "btn:picker-toggle-all",
                _pickerShowAllFiles ? "Studio Filter" : "All Files",
                Variant: ButtonVariant.Ghost).Sends(new FilesPickerToggleAllFiles()).WithSize(ControlSize.Sm));
            navExtents.Add(0);
        }

        var topBar = new Column([
            headerRow,
            new Row([.. navItems]) { Extents = [.. navExtents], Gap = 8 },
        ]) { Gap = 8, Padding = 12 };

        var center = new SplitPane(
            Ratio: 0.24,
            LeadingExtent: 210,
            Gap: 10,
            Leading: RenderMountTree(s),
            Trailing: new ScrollViewer("scroll:picker-list", RenderFileList(visible, selected, isPicker: true), Padding: 10),
            ShellFrame: true);

        Node footer;
        if (isSave)
        {
            var resolvedTarget = BuildPickerSaveTarget(s);
            footer = new Row([
                new TextBox("textbox:picker-filename", "File Name", Value: _pickerFileName, Placeholder: "Untitled.figcraft")
                    .WithOnChange(new FilesPickerFileNameChanged())
                    .WithOnSubmit(new FilesConfirmPicker())
                    .WithAutoFocus()
                    .WithTabIndex(0),
                new Text(resolvedTarget) { Tone = "muted", Role = "user-data" },
                new Button("btn:picker-cancel", "Cancel", Variant: ButtonVariant.Ghost).Sends(new FilesCancelPicker()).WithSize(ControlSize.Sm),
                new Button("btn:picker-confirm-save", "Save Here", Variant: ButtonVariant.Primary, Icon: "save", Enabled: !string.IsNullOrWhiteSpace(_pickerFileName)).Sends(new FilesConfirmPicker()).WithSize(ControlSize.Sm),
            ]) { Extents = [0.6, 1, 0, 0], Gap = 10, Padding = 12 };
        }
        else
        {
            var chosenFile = selected is { IsFolder: false } ? selected : null;
            footer = new Row([
                new Text(chosenFile?.FullDisplayPath ?? "Select a file to open") { Tone = "muted", Role = "user-data" },
                new Button("btn:picker-cancel", "Cancel", Variant: ButtonVariant.Ghost).Sends(new FilesCancelPicker()).WithSize(ControlSize.Sm),
                new Button(
                    "btn:picker-confirm-open",
                    "Open",
                    Variant: ButtonVariant.Primary,
                    Enabled: chosenFile is not null).Sends(new FilesConfirmPicker()).WithSize(ControlSize.Sm),
            ]) { Extents = [1, 0, 0], Gap = 10, Padding = 12 };
        }

        return new View(
            isSave ? "Save As" : "Open File",
            new DockPanel(
                Key: "dock:files-picker",
                Top: topBar,
                Center: center,
                Bottom: footer));
    }

    private Node RenderExplorerTopBar(FilesScreenState s)
    {
        var isGrid = string.Equals(s.ViewMode, "grid", StringComparison.OrdinalIgnoreCase);
        return new Row([
            new IconButton("btn:nav-back", "arrow-left", "Back", Enabled: _history.Count > 0).Sends(new FilesNavigateBack()),
            new IconButton("btn:nav-up", "arrow-up", "Up", Enabled: !string.IsNullOrEmpty(s.CurrentPath)).Sends(new FilesNavigateUp()),
            RenderBreadcrumbs(s),
            new TextBox(
                "textbox:files-search",
                "Search",
                Kind: TextBoxKind.Search,
                Value: s.SearchQuery,
                Placeholder: "Search PC, Workspace, Drive & Mesh...",
                LiveChange: true).Sends(new FilesSearch()),
            new DropDownButton(
                Key: "btn:files-new",
                Label: "New",
                Items:
                [
                    new MenuItemNode("figcraft", "FigCraft Design (.figcraft)", Icon: "layers"),
                    new MenuItemNode("gridcraft", "GridCraft Sheet (.xlsx)", Icon: "table"),
                    new MenuItemNode("effectcraft", "EffectCraft Motion (.ecproj)", Icon: "sparkles"),
                    new MenuItemNode("wordcraft", "WordCraft Document (.wordcraft)", Icon: "file-text"),
                    new MenuItemNode("markdraw", "Markdraw Diagram (.markdraw)", Icon: "pen-tool"),
                    new MenuItemNode("notes", "Note (.md)", Icon: "notebook"),
                ],
                Variant: ButtonVariant.Primary,
                Icon: "plus",
                OnSelectItem: ScreenCommands.Sends(new FilesCreateNew()),
                Size: ControlSize.Sm),
            new IconButton("btn:new-folder", "folder-plus", "New folder").Sends(new FilesToggleNewFolder()),
            new Button(
                "btn:toggle-view-mode",
                isGrid ? "List" : "Grid",
                Variant: ButtonVariant.Secondary,
                Icon: isGrid ? "list" : "layout-grid").Sends(new FilesToggleViewMode()).WithSize(ControlSize.Sm),
            new IconButton("btn:files-refresh", Icons.RefreshCw, "Refresh mounts").Sends(new FilesRefresh()),
        ]) { Extents = [0, 0, 1, 0.55, 0, 0, 0, 0], Gap = 8 };
    }

    private static Node RenderFilterStrip(FilesScreenState s)
        => new FilterChipBar(
            "chips:files-filter",
            [
                new("all", "All Types", string.Equals(s.TypeFilter, "all", StringComparison.OrdinalIgnoreCase)),
                new("spreadsheets", "Spreadsheets", string.Equals(s.TypeFilter, "spreadsheets", StringComparison.OrdinalIgnoreCase)),
                new("designs", "Designs", string.Equals(s.TypeFilter, "designs", StringComparison.OrdinalIgnoreCase)),
                new("pdfs", "PDFs", string.Equals(s.TypeFilter, "pdfs", StringComparison.OrdinalIgnoreCase)),
                new("source-cycle", $"Source: {SourceLabel(s.SourceFilter)}", !string.Equals(s.SourceFilter, "all", StringComparison.OrdinalIgnoreCase)),
            ],
            ScreenCommands.Sends(new FilesToggleFilter()));

    private Node RenderBreadcrumbs(FilesScreenState s)
    {
        var segments = new List<BreadcrumbItem>
        {
            new($"mount:{s.ActiveMountId}", MountDisplayName(s.ActiveMountId), Icon: "hard-drive"),
        };

        if (!string.IsNullOrWhiteSpace(s.CurrentPath))
        {
            var matchedRoot = _localRoots.FirstOrDefault(r =>
                s.CurrentPath.StartsWith(r.FullPath, StringComparison.OrdinalIgnoreCase));
            if (matchedRoot is not null)
            {
                segments.Add(new BreadcrumbItem($"path:{matchedRoot.FullPath}", matchedRoot.Name, Icon: "folder"));
                var rel = s.CurrentPath[matchedRoot.FullPath.Length..].TrimStart('/', '\\');
                if (!string.IsNullOrEmpty(rel))
                {
                    var acc = matchedRoot.FullPath;
                    foreach (var part in rel.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
                    {
                        acc = Path.Combine(acc, part);
                        segments.Add(new BreadcrumbItem($"path:{acc}", part));
                    }
                }
            }
            else
            {
                var acc = string.Empty;
                foreach (var part in s.CurrentPath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
                {
                    acc = string.IsNullOrEmpty(acc) ? part : $"{acc}/{part}";
                    segments.Add(new BreadcrumbItem($"path:{acc}", part));
                }
            }
        }

        return new BreadcrumbBar("breadcrumbs:files", segments, ScreenCommands.Sends(new FilesBreadcrumbSelect()));
    }

    private Node RenderMountTree(FilesScreenState s)
    {
        var localChildren = _localRoots.Length > 0
            ? _localRoots.Select(static r => new TreeItemNode($"local-root:{r.FullPath}", r.Name, Icon: "folder")).ToArray()
            : null;
        var localLabel = _localRoots.Length == 1 ? $"This PC · {_localRoots[0].Name}" : "This PC";
        var selectedTreeId = s.ActiveMountId == "local" && !string.IsNullOrWhiteSpace(s.CurrentPath)
            && _localRoots.FirstOrDefault(r => string.Equals(r.FullPath, s.CurrentPath, StringComparison.OrdinalIgnoreCase)) is { } activeRoot
            ? $"local-root:{activeRoot.FullPath}"
            : s.ActiveMountId;

        return new TreeView(
            "tree:mounts",
            [
                new("all", "All Sources", Icon: "layers"),
                new("local", localLabel, Icon: "monitor", Expanded: true, Children: localChildren),
                new("workspace", "IntoChat Workspace", BrandAsset: "assets/icons/apps/files.png"),
                new("gdrive", "Google Drive", BrandAsset: "assets/icons/brands/gdrive.png"),
                new("cloud", "IntoChat Cloud", Icon: "cloud"),
                new("mesh", "Shared via Mesh", BrandAsset: "assets/icons/apps/mesh_devices.png"),
            ],
            SelectedId: selectedTreeId,
            OnSelect: ScreenCommands.Sends(new FilesSelectMount()),
            Framed: false);
    }

    private static Intent BuildOpenIntent(FilesEntryRecord file)
        => new(IntentKind.OpenWindow, $"{file.AppId}?doc={Uri.EscapeDataString(file.FullDisplayPath)}");

    private static Node RenderFileList(IReadOnlyList<FilesEntryRecord> visible, FilesEntryRecord? selected, bool isPicker)
    {
        if (visible.Count == 0)
        {
            return RenderNoMatchesPanel();
        }

        var rows = new List<Node>(visible.Count);
        foreach (var entry in visible)
        {
            var isSel = selected is not null && string.Equals(entry.Id, selected.Id, StringComparison.OrdinalIgnoreCase);
            var onSelect = entry.IsFolder
                ? ScreenCommands.Sends(new BrowseFolder(new StorageUri(entry.FullDisplayPath), entry.MountId))
                : ScreenCommands.Sends(new FilesSelectFile(entry.Id));

            rows.Add(new FileEntryRow(
                Key: $"row:{entry.Id}",
                Name: entry.Name,
                IsFolder: entry.IsFolder,
                IconAsset: entry.IconAsset,
                IsAppTile: entry.IsAppTile,
                SourceBadge: isPicker ? null : entry.SourceBadge,
                SizeLabel: entry.IsFolder ? null : FilesCatalogBuilder.FormatBytes(entry.SizeBytes),
                ModifiedLabel: isPicker ? entry.ModifiedLabel : null,
                ActionLabel: (!isPicker && !entry.IsFolder) ? entry.AppDisplayName : null,
                Selected: isSel,
                OnSelect: onSelect,
                ActionIntent: (!isPicker && !entry.IsFolder) ? BuildOpenIntent(entry) : null,
                OnMenu: isPicker ? null : ScreenCommands.Sends(new FilesOpenContextMenu(entry.Id))));
        }

        return Layout.VStack(6, [.. rows]);
    }

    private static Node RenderThumbnailGrid(IReadOnlyList<FilesEntryRecord> visible, FilesEntryRecord? selected)
    {
        if (visible.Count == 0)
        {
            return RenderNoMatchesPanel();
        }

        var cards = new List<Node>(visible.Count);
        foreach (var entry in visible)
        {
            var isSel = selected is not null && string.Equals(entry.Id, selected.Id, StringComparison.OrdinalIgnoreCase);
            var onSelect = entry.IsFolder
                ? ScreenCommands.Sends(new BrowseFolder(new StorageUri(entry.FullDisplayPath), entry.MountId))
                : ScreenCommands.Sends(new FilesSelectFile(entry.Id));

            cards.Add(new FileGridCard(
                Key: $"grid-card:{entry.Id}",
                Name: entry.Name,
                IsFolder: entry.IsFolder,
                IconAsset: entry.IconAsset,
                IsAppTile: entry.IsAppTile,
                SourceBadge: entry.SourceBadge,
                MetaLabel: entry.IsFolder ? "Folder" : FilesCatalogBuilder.FormatBytes(entry.SizeBytes),
                Selected: isSel,
                OnSelect: onSelect,
                OnMenu: ScreenCommands.Sends(new FilesOpenContextMenu(entry.Id))));
        }

        return Layout.Grid(columns: 2, gap: 12, children: [.. cards]);
    }

    private Node RenderRichInspector(FilesEntryRecord? selected)
    {
        if (selected is null)
        {
            return Layout.Panel(
                "panel:inspector-none",
                title: "Metadata Inspector",
                subtitle: "Select a file to inspect its Source, Custody lease, and SHA-256 digest.",
                surface: SurfaceKind.Recessed,
                children: [new Text("All mounted folders enforce HardDenyList confinement.") { Tone = "muted" }]);
        }

        var shaDisplay = _shaCache.TryGetValue(selected.Id, out var cachedSha) && cachedSha.Length >= 10
            ? $"{cachedSha[..4]}...{cachedSha[^4..]}"
            : selected.Sha256Short;

        return Layout.Panel(
            "panel:inspector",
            surface: SurfaceKind.Elevated,
            padding: 14,
            children:
            [
                new Row([
                    new BrandIcon("inspector:icon", selected.IconAsset, Size: 36, IsAppTile: selected.IsAppTile),
                    new Column([
                        new Text(selected.Name) { Role = "user-data", Size = 15 },
                        new Text(selected.IsFolder ? "Folder" : $"{selected.Category} · {FilesCatalogBuilder.FormatBytes(selected.SizeBytes)}") { Tone = "muted", Size = 12 },
                    ]) { Gap = 2 },
                ]) { Extents = [0, 1], Gap = 10 },
                selected.IsFolder
                    ? new Button("btn:inspector-open-folder", "Open Folder", Variant: ButtonVariant.Primary, Icon: "folder-open").Sends(new BrowseFolder(new StorageUri(selected.FullDisplayPath), selected.MountId)).WithSize(ControlSize.Sm)
                    : Layout.HStack(
                        Space.Xs,
                        new Button("btn:inspector-open", $"Open in {selected.AppDisplayName}", Intent: BuildOpenIntent(selected), Variant: ButtonVariant.Primary, Icon: "external-link").WithSize(ControlSize.Sm),
                        new Button("btn:inspector-ask", "Ask Assistant", Intent: new Intent(IntentKind.OpenWindow, $"ask:Inspect {selected.FullDisplayPath}"), Variant: ButtonVariant.Secondary, Icon: "sparkles").WithSize(ControlSize.Sm)),
                new PropertyGrid(
                    "inspector:metadata",
                    [
                        new("Source", selected.SourceDetail),
                        new("Custody", selected.CustodyLabel),
                        new("Modified", selected.ModifiedLabel),
                        new("Used In", selected.UsedInLabel),
                        new("SHA-256", shaDisplay, Copyable: !selected.IsFolder),
                    ]),
            ]);
    }

    private static Node RenderContextMenu(FilesEntryRecord file)
        => Layout.VStack(
            Space.Xs,
            file.IsFolder
                ? new Button("ctx:open-folder", "Open Folder", Variant: ButtonVariant.Primary, Icon: "folder-open").Sends(new BrowseFolder(new StorageUri(file.FullDisplayPath), file.MountId)).WithSize(ControlSize.Sm)
                : new Button("ctx:open-in-app", $"Open in {file.AppDisplayName}", Intent: BuildOpenIntent(file), Variant: ButtonVariant.Primary, Icon: "external-link").WithSize(ControlSize.Sm),
            new Button("ctx:ask-assistant", "Ask Assistant", Intent: new Intent(IntentKind.OpenWindow, $"ask:Inspect {file.FullDisplayPath}"), Variant: ButtonVariant.Secondary, Icon: "sparkles").WithSize(ControlSize.Sm),
            new Button("ctx:manage-custody", "Manage Custody", Intent: new Intent(IntentKind.OpenSettings, "local-access"), Variant: ButtonVariant.Secondary, Icon: "shield-check").WithSize(ControlSize.Sm),
            new Button("ctx:copy-path", "Copy Path", Intent: new Intent(IntentKind.Copy, file.FullDisplayPath), Variant: ButtonVariant.Ghost, Icon: "copy").WithSize(ControlSize.Sm));

    private static Node RenderNoMatchesPanel()
        => Layout.Panel(
            "panel:no-files",
            title: "No matching files",
            subtitle: "Clear your search or navigate to another mounted folder.",
            surface: SurfaceKind.Recessed,
            children: [new Button("btn:clear-filters", "Reset Filters", Variant: ButtonVariant.Secondary).Sends(new FilesResetFilters()).WithSize(ControlSize.Sm)]);

    private string BuildPickerSaveTarget(FilesScreenState s)
    {
        var name = string.IsNullOrWhiteSpace(_pickerFileName) ? "Untitled.figcraft" : _pickerFileName.Trim();
        var mount = string.IsNullOrWhiteSpace(s.ActiveMountId) || s.ActiveMountId == "all"
            ? "workspace"
            : s.ActiveMountId.Trim().ToLowerInvariant();
        if (mount == "local")
        {
            var baseDir = !string.IsNullOrWhiteSpace(s.CurrentPath)
                ? s.CurrentPath
                : _localRoots.FirstOrDefault()?.FullPath;
            if (!string.IsNullOrWhiteSpace(baseDir))
            {
                return Path.Combine(baseDir, name);
            }
        }

        var relFolder = (s.CurrentPath ?? string.Empty).Trim('/');
        return string.IsNullOrEmpty(relFolder)
            ? $"storage://{mount}/{name}"
            : $"storage://{mount}/{relFolder}/{name}";
    }

    private async Task BrowseCurrentAsync(string mountId, string folderPath, bool persistNavigation, CancellationToken ct)
    {
        var storageMounts = mounts ?? Services?.GetService<IStorageMounts>();
        ILocalDiskStorage? localDisk = null;
        try
        {
            if (Services?.GetService<INeuronProxies>() is { } proxies)
            {
                localDisk = proxies.Get<ILocalDiskStorage>(new NeuronId(Id.Brain, ILocalDiskStorage.TypeName, ILocalDiskStorage.DefaultKey));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }

        var result = await FilesCatalogBuilder.BrowseDirectoryAsync(Id.Brain, storageMounts, localDisk, mountId, folderPath, ct);
        _entries = result.Entries;
        _localRoots = result.LocalRoots;

        var selected = State.SelectedFileId;
        if (string.IsNullOrWhiteSpace(selected) || !_entries.Any(e => string.Equals(e.Id, selected, StringComparison.OrdinalIgnoreCase)))
        {
            selected = _entries.FirstOrDefault(static e => !e.IsFolder)?.Id ?? _entries.FirstOrDefault()?.Id;
        }

        var navigationChanged = !string.Equals(result.ResolvedMountId, State.ActiveMountId, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(result.ResolvedFolderPath, State.CurrentPath, StringComparison.Ordinal);
        var next = State with
        {
            ActiveMountId = result.ResolvedMountId,
            CurrentPath = result.ResolvedFolderPath,
            Entries = null,
            SelectedFileId = selected,
            LeasedFolders = null,
        };

        if (persistNavigation && navigationChanged)
        {
            await Show(next);
        }
        else
        {
            await ShowEphemeral(next);
        }
    }

    [On]
    public async Task On(FilesOpen msg)
    {
        _pickerKind = null;
        _pickerCallerAppId = null;
        _pickerExtensions = null;
        _pickerShowAllFiles = false;
        _pickerFileName = string.Empty;

        var mount = string.IsNullOrWhiteSpace(msg.Mount) ? State.ActiveMountId : msg.Mount.Trim().ToLowerInvariant();
        var mode = msg.ViewMode is "grid" or "list" ? msg.ViewMode : State.ViewMode;
        await BrowseCurrentAsync(mount, string.Empty, persistNavigation: false, CancellationToken.None);
        await Show(State with { SearchQuery = msg.Query?.Trim() ?? State.SearchQuery, ViewMode = mode });
    }

    [On]
    public async Task On(SelectFiles msg)
    {
        _pickerKind = "select";
        _pickerRequestId = string.IsNullOrWhiteSpace(msg.RequestId) ? $"select-{Guid.NewGuid():N}" : msg.RequestId.Trim();
        _pickerCallerAppId = msg.CallerAppId?.Trim();
        _pickerFileName = string.Empty;
        _pickerExtensions = NormalizeExtensions(msg.Extensions);
        _pickerShowAllFiles = false;
        _pickerAllowMultiple = msg.AllowMultiple;
        await BrowseCurrentAsync(State.ActiveMountId, State.CurrentPath, persistNavigation: false, CancellationToken.None);
    }

    [On]
    public async Task On(SaveFile msg)
    {
        _pickerKind = "save";
        _pickerRequestId = string.IsNullOrWhiteSpace(msg.RequestId) ? $"save-{Guid.NewGuid():N}" : msg.RequestId.Trim();
        _pickerCallerAppId = msg.CallerAppId?.Trim();
        _pickerFileName = msg.SuggestedName?.Trim() ?? string.Empty;
        _pickerExtensions = NormalizeExtensions(msg.Extensions);
        _pickerShowAllFiles = false;
        _pickerAllowMultiple = false;
        await BrowseCurrentAsync(State.ActiveMountId, State.CurrentPath, persistNavigation: false, CancellationToken.None);
    }

    [On]
    public async Task On(FilesConfirmPicker _)
    {
        var kind = _pickerKind;
        var reqId = _pickerRequestId;
        if (string.IsNullOrWhiteSpace(kind))
        {
            return;
        }

        var sink = signalSink ?? Services?.GetService<IGrainSignalSink>();
        var broker = leaseBroker ?? Services?.GetService<ILocalFolderLeaseBroker>();
        var sourceId = new NeuronId(Id.Brain, "app.files", "default");

        if (string.Equals(kind, "save", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(_pickerFileName))
            {
                return;
            }

            var target = BuildPickerSaveTarget(State);
            await EnsureLocalFolderLeaseAsync(broker, target, CancellationToken.None);
            ClearPickerState();
            await ShowEphemeral(State);
            if (sink is not null)
            {
                await sink.PublishAsync(sourceId, new SaveTargetSelected(reqId, new StorageUri(target)), ephemeral: true, CancellationToken.None);
            }

            return;
        }

        var activeExtFilter = !_pickerShowAllFiles ? _pickerExtensions : null;
        var visible = FilesCatalogBuilder.FilterEntries(_entries, State.ActiveMountId, State.SourceFilter, State.TypeFilter, State.SearchQuery, activeExtFilter);
        var chosenFile = visible.FirstOrDefault(e => !e.IsFolder && string.Equals(e.Id, State.SelectedFileId, StringComparison.OrdinalIgnoreCase))
            ?? visible.FirstOrDefault(static e => !e.IsFolder);
        if (chosenFile is null)
        {
            return;
        }

        await EnsureLocalFolderLeaseAsync(broker, chosenFile.FullDisplayPath, CancellationToken.None);
        ClearPickerState();
        await ShowEphemeral(State);
        if (sink is not null)
        {
            await sink.PublishAsync(sourceId, new FilesSelected(reqId, [new StorageUri(chosenFile.FullDisplayPath)]), ephemeral: true, CancellationToken.None);
        }
    }

    [On]
    public async Task On(FilesCancelPicker _)
    {
        var reqId = _pickerRequestId;
        ClearPickerState();
        await ShowEphemeral(State);
        var sink = signalSink ?? Services?.GetService<IGrainSignalSink>();
        if (sink is not null && !string.IsNullOrWhiteSpace(reqId))
        {
            await sink.PublishAsync(
                new NeuronId(Id.Brain, "app.files", "default"),
                new FileSelectionCancelled(reqId),
                ephemeral: true,
                CancellationToken.None);
        }
    }

    [On]
    public async Task On(FilesTriggerNativeDialog _)
    {
        var isSave = string.Equals(_pickerKind, "save", StringComparison.OrdinalIgnoreCase);
        var reqId = _pickerRequestId;
        var sink = signalSink ?? Services?.GetService<IGrainSignalSink>();
        if (sink is not null)
        {
            await sink.PublishAsync(
                new NeuronId(Id.Brain, "app.files", "default"),
                new RequestNativeFileDialog(
                    reqId,
                    isSave ? NativeFileDialogKind.Save : NativeFileDialogKind.Open,
                    SuggestedName: isSave ? _pickerFileName : null,
                    Extensions: _pickerExtensions,
                    AllowMultiple: _pickerAllowMultiple),
                ephemeral: true,
                CancellationToken.None);
        }
    }

    [On]
    public Task On(FileSelectionCancelled _)
    {
        ClearPickerState();
        return ShowEphemeral(State);
    }

    private void ClearPickerState()
    {
        _pickerKind = null;
        _pickerRequestId = string.Empty;
        _pickerCallerAppId = null;
        _pickerExtensions = null;
        _pickerShowAllFiles = false;
        _pickerAllowMultiple = false;
        _pickerFileName = string.Empty;
    }

    private async Task EnsureLocalFolderLeaseAsync(ILocalFolderLeaseBroker? broker, string targetPath, CancellationToken ct)
    {
        if (broker is null || string.IsNullOrWhiteSpace(targetPath) || targetPath.StartsWith("storage://", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            if (Path.IsPathRooted(targetPath))
            {
                var dir = Path.GetDirectoryName(Path.GetFullPath(targetPath));
                if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                {
                    await broker.AllowRootAsync(Id.Brain, dir, ct);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }
    }

    [On]
    public async Task On(BrowseFolder msg)
    {
        _history.Push((State.ActiveMountId, State.CurrentPath));
        var mount = string.IsNullOrWhiteSpace(msg.MountId) ? State.ActiveMountId : msg.MountId.Trim().ToLowerInvariant();
        var raw = msg.Folder.Value ?? string.Empty;
        if (raw.StartsWith("storage://", StringComparison.OrdinalIgnoreCase))
        {
            var rest = raw["storage://".Length..];
            var slash = rest.IndexOf('/');
            if (slash >= 0)
            {
                mount = rest[..slash].Trim().ToLowerInvariant();
                raw = rest[(slash + 1)..];
            }
        }

        await BrowseCurrentAsync(mount, raw, persistNavigation: true, CancellationToken.None);
    }

    [On]
    public async Task On(FilesNavigateUp _)
    {
        if (string.IsNullOrWhiteSpace(State.CurrentPath)) { return; }
        _history.Push((State.ActiveMountId, State.CurrentPath));
        var parent = Path.GetDirectoryName(State.CurrentPath.TrimEnd('/', '\\')) ?? string.Empty;
        if (State.ActiveMountId == "local"
            && !_localRoots.Any(r => parent.StartsWith(r.FullPath, StringComparison.OrdinalIgnoreCase)))
        {
            parent = string.Empty;
        }

        await BrowseCurrentAsync(State.ActiveMountId, parent, persistNavigation: true, CancellationToken.None);
    }

    [On]
    public async Task On(FilesNavigateBack _)
    {
        if (_history.Count == 0) { return; }
        var (prevMount, prevPath) = _history.Pop();
        await BrowseCurrentAsync(prevMount, prevPath, persistNavigation: true, CancellationToken.None);
    }

    [On]
    public async Task On(FilesBreadcrumbSelect msg)
    {
        var raw = (msg.Value ?? string.Empty).Trim();
        if (raw.StartsWith("mount:", StringComparison.Ordinal))
        {
            _history.Push((State.ActiveMountId, State.CurrentPath));
            await BrowseCurrentAsync(raw["mount:".Length..], string.Empty, persistNavigation: true, CancellationToken.None);
        }
        else if (raw.StartsWith("path:", StringComparison.Ordinal))
        {
            _history.Push((State.ActiveMountId, State.CurrentPath));
            await BrowseCurrentAsync(State.ActiveMountId, raw["path:".Length..], persistNavigation: true, CancellationToken.None);
        }
    }

    [On]
    public Task On(FilesRefresh _) => BrowseCurrentAsync(State.ActiveMountId, State.CurrentPath, persistNavigation: false, CancellationToken.None);

    [On]
    public Task On(FilesSearch msg)
    {
        IntoChatTelemetry.FilesSearches.Add(1);
        return ShowEphemeral(State with { SearchQuery = msg.Value?.Trim() ?? string.Empty });
    }

    [On]
    public Task On(FilesToggleFilter msg)
    {
        var raw = (msg.Value ?? "all").Trim().ToLowerInvariant();
        if (raw == "source-cycle")
        {
            var nextSource = State.SourceFilter switch
            {
                "all" => "local",
                "local" => "workspace",
                "workspace" => "gdrive",
                "gdrive" => "cloud",
                "cloud" => "mesh",
                _ => "all",
            };
            return ShowEphemeral(State with { SourceFilter = nextSource });
        }

        if (raw.StartsWith("source:", StringComparison.Ordinal))
        {
            return ShowEphemeral(State with { SourceFilter = raw["source:".Length..] });
        }

        var normalizedType = raw switch
        {
            "spreadsheets" => "spreadsheets",
            "designs" => "designs",
            "pdfs" => "pdfs",
            _ => "all",
        };
        return ShowEphemeral(State with { TypeFilter = normalizedType });
    }

    [On]
    public async Task On(FilesSelectMount msg)
    {
        var raw = (msg.Value ?? "all").Trim();
        _history.Push((State.ActiveMountId, State.CurrentPath));
        if (raw.StartsWith("local-root:", StringComparison.Ordinal))
        {
            var folder = raw["local-root:".Length..];
            await BrowseCurrentAsync("local", folder, persistNavigation: true, CancellationToken.None);
            await ShowEphemeral(State with { SourceFilter = "local" });
            return;
        }

        var mountId = raw.ToLowerInvariant();
        await BrowseCurrentAsync(mountId, string.Empty, persistNavigation: true, CancellationToken.None);
        await ShowEphemeral(State with { SourceFilter = mountId == "all" ? "all" : mountId });
    }

    [On]
    public Task On(FilesToggleViewMode msg)
    {
        var next = msg.Mode is "grid" or "list"
            ? msg.Mode
            : string.Equals(State.ViewMode, "grid", StringComparison.OrdinalIgnoreCase) ? "list" : "grid";
        return Show(State with { ViewMode = next });
    }

    [On]
    public async Task On(FilesSelectFile msg)
    {
        var entry = FindEntry(msg.Id);
        if (entry is not null && _pickerKind == "save" && !entry.IsFolder)
        {
            _pickerFileName = entry.Name;
        }

        if (entry is not null && !entry.IsFolder && !_shaCache.ContainsKey(entry.Id))
        {
            var storageMounts = mounts ?? Services?.GetService<IStorageMounts>();
            ILocalDiskStorage? localDisk = null;
            try
            {
                if (Services?.GetService<INeuronProxies>() is { } proxies)
                {
                    localDisk = proxies.Get<ILocalDiskStorage>(new NeuronId(Id.Brain, ILocalDiskStorage.TypeName, ILocalDiskStorage.DefaultKey));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }

            var sha = await FilesCatalogBuilder.ComputeSha256Async(Id.Brain, storageMounts, localDisk, entry, CancellationToken.None);
            if (!string.IsNullOrWhiteSpace(sha))
            {
                _shaCache[entry.Id] = sha;
            }
        }

        await ShowEphemeral(State with { SelectedFileId = msg.Id, ContextMenuFileId = null });
    }

    [On]
    public Task On(FilesOpenContextMenu msg)
        => ShowEphemeral(State with { SelectedFileId = msg.Id, ContextMenuFileId = msg.Id });

    [On]
    public Task On(FilesCloseContextMenu _)
        => ShowEphemeral(State with { ContextMenuFileId = null });

    [On]
    public async Task On(OpenFile msg)
    {
        var assoc = FileAssociationCatalog.Resolve(msg.File.Value);
        var appId = string.IsNullOrWhiteSpace(msg.TargetAppId) ? assoc.AppId : msg.TargetAppId.Trim();
        IntoChatTelemetry.FilesOpens.Add(1, new KeyValuePair<string, object?>("app_id", appId));
        var sink = signalSink ?? Services?.GetService<IGrainSignalSink>();
        if (sink is not null)
        {
            await sink.PublishAsync(
                new NeuronId(Id.Brain, "app.files", "default"),
                new WindowOpenRequested(appId, msg.File.Value, PopOut: true),
                ephemeral: true,
                CancellationToken.None);
        }
    }

    [On]
    public async Task On(FilesOpenInApp msg)
    {
        var entry = FindEntry(msg.Id);
        var appId = entry?.AppId ?? "files";
        IntoChatTelemetry.FilesOpens.Add(1, new KeyValuePair<string, object?>("app_id", appId));
        var sink = signalSink ?? Services?.GetService<IGrainSignalSink>();
        if (entry is not null && sink is not null)
        {
            await sink.PublishAsync(
                new NeuronId(Id.Brain, "app.files", "default"),
                new WindowOpenRequested(entry.AppId, entry.FullDisplayPath, PopOut: true),
                ephemeral: true,
                CancellationToken.None);
        }

        await Show(State with { SelectedFileId = msg.Id, ContextMenuFileId = null });
    }

    [On]
    public Task On(FilesToggleNewFolder _)
    {
        _creatingFolder = !_creatingFolder;
        if (!_creatingFolder) { _newFolderName = string.Empty; }
        return ShowEphemeral(State);
    }

    [On]
    public Task On(FilesNewFolderNameChanged msg)
    {
        _newFolderName = msg.Value?.Trim() ?? string.Empty;
        return ShowEphemeral(State);
    }

    [On]
    public async Task On(FilesCreateFolderSubmit _)
    {
        if (string.IsNullOrWhiteSpace(_newFolderName)) { return; }
        var parentUri = State.ActiveMountId == "local" && !string.IsNullOrWhiteSpace(State.CurrentPath)
            ? new StorageUri(State.CurrentPath)
            : StorageUri.For(State.ActiveMountId == "all" ? "workspace" : State.ActiveMountId, State.CurrentPath);
        await On(new CreateFolder(parentUri, _newFolderName));
        _creatingFolder = false;
        _newFolderName = string.Empty;
        await BrowseCurrentAsync(State.ActiveMountId, State.CurrentPath, persistNavigation: false, CancellationToken.None);
    }

    [On]
    public async Task On(CreateFolder msg)
    {
        if (string.IsNullOrWhiteSpace(msg.Name)) { return; }
        var storageMounts = mounts ?? Services?.GetService<IStorageMounts>();
        if (storageMounts is null) { return; }
        var list = await storageMounts.ListAsync(Id.Brain, CancellationToken.None);
        var targetMountId = State.ActiveMountId == "all" ? "workspace" : State.ActiveMountId;
        var mount = list.FirstOrDefault(m => string.Equals(FilesCatalogBuilder.ResolveMountId(m), targetMountId, StringComparison.OrdinalIgnoreCase));
        if (mount is null) { return; }
        await mount.Storage.Write(WritePlan.CreateFolder(new ItemId(State.CurrentPath), msg.Name.Trim()), CancellationToken.None);
    }

    [On]
    public Task On(FilesPickerFileNameChanged msg)
    {
        _pickerFileName = msg.Value?.Trim() ?? string.Empty;
        return ShowEphemeral(State);
    }

    [On]
    public Task On(FilesPickerToggleAllFiles _)
    {
        _pickerShowAllFiles = !_pickerShowAllFiles;
        return ShowEphemeral(State);
    }

    [On]
    public async Task On(FilesCreateNew msg)
    {
        var appId = msg.Value?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(appId)) { return; }
        await On(new CreateNewDocument(appId));
        await ShowEphemeral(State);
    }

    [On]
    public async Task On(CreateNewDocument msg)
    {
        if (string.IsNullOrWhiteSpace(msg.AppId)) { return; }
        IntoChatTelemetry.FilesOpens.Add(1, new KeyValuePair<string, object?>("app_id", msg.AppId));
        var sink = signalSink ?? Services?.GetService<IGrainSignalSink>();
        if (sink is not null)
        {
            await sink.PublishAsync(
                new NeuronId(Id.Brain, "app.files", "default"),
                new WindowOpenRequested(msg.AppId.Trim(), null, PopOut: true),
                ephemeral: true,
                CancellationToken.None);
        }
    }

    [On]
    public Task On(FilesResetFilters _)
        => ShowEphemeral(State with { ActiveMountId = "all", CurrentPath = string.Empty, SourceFilter = "all", TypeFilter = "all", SearchQuery = string.Empty });

    [On]
    public Task On(FilesDismissBanner _)
        => ShowEphemeral(State with { StatusBanner = null });

    private FilesEntryRecord? FindEntry(string id)
        => _entries.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));

    private static string[]? NormalizeExtensions(string[]? raw)
    {
        if (raw is null || raw.Length == 0) { return null; }
        var exts = raw
            .SelectMany(static r => (r ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(static t => t.StartsWith('.'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return exts.Length > 0 ? exts : null;
    }

    private static string MountDisplayName(string mountId) => mountId.ToLowerInvariant() switch
    {
        "local" => "This PC",
        "workspace" => "IntoChat Workspace",
        "gdrive" => "Google Drive",
        "cloud" => "IntoChat Cloud",
        "mesh" => "Shared via Mesh",
        _ => "All Sources",
    };

    private static string SourceLabel(string sourceFilter) => sourceFilter.ToLowerInvariant() switch
    {
        "local" => "Local PC",
        "workspace" => "Workspace",
        "gdrive" => "Google Drive",
        "cloud" => "Cloud",
        "mesh" => "Mesh",
        _ => "All",
    };
}
