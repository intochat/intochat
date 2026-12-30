using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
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
    public FilesScreenState() : this("all", "", "", "all", "all", "list", null, null, [], null, []) { }
}

[Signal("files.open")]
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

[Signal("files.ask-assistant")]
public sealed record FilesAskAssistant(string Id) : Signal;

[Signal("files.share-mesh")]
public sealed record FilesShareViaMesh(string Id) : Signal;

[Signal("files.manage-custody")]
public sealed record FilesManageCustody(string Id) : Signal;

[Signal("files.reset-filters")]
public sealed record FilesResetFilters : Signal;

[Signal("files.dismiss-banner")]
public sealed record FilesDismissBanner : Signal;

[Signal("files.open-picker")]
public sealed record FilesOpenPicker(
    string Mode = "save",
    string? StudioId = null,
    string? SuggestedName = null,
    string? CurrentPath = null,
    string? Accept = null) : Signal;

[Signal("files.picker-filename")]
public sealed record FilesPickerFileNameChanged(string? Value = null) : Signal;

[Signal("files.picker-toggle-all")]
public sealed record FilesPickerToggleAllFiles : Signal;

[Signal("files.picker-cancel")]
public sealed record FilesPickerCancel : Signal;

[Signal("files.create-new")]
public sealed record FilesCreateNew(string? Value = null) : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(FilesScreenState))]
[JsonSerializable(typeof(FilesEntryRecord))]
[JsonSerializable(typeof(FilesOpenPicker))]
[JsonSerializable(typeof(FilesPickerFileNameChanged))]
[JsonSerializable(typeof(FilesPickerToggleAllFiles))]
[JsonSerializable(typeof(FilesPickerCancel))]
[JsonSerializable(typeof(FilesCreateNew))]
internal sealed partial class FilesScreenJsonContext : JsonSerializerContext;

[GrainType("app.files")]
[OwnerSurface]
[Screen("app.files", Title = "Files", Icon = "folder", Category = "Workspace", Dock = 4)]
internal sealed class FilesScreen(
    [PersistentState("files-screen", "brain-state")] IPersistentState<FilesScreenState> state,
    IStorageMounts? mounts = null,
    IGrainSignalSink? signalSink = null)
    : Screen<FilesScreenState>(state), IFilesScreen
{
    private FilesEntryRecord[] _entries = [];
    private string[] _leasedFolders = [];
    private string[] _leasedFolderPaths = [];
    private readonly Dictionary<string, string> _shaCache = new(StringComparer.OrdinalIgnoreCase);
    private string? _pickerMode;
    private string? _pickerStudioId;
    private string _pickerFileName = string.Empty;
    private string[]? _pickerAcceptExtensions;
    private bool _pickerShowAllFiles;

    internal IReadOnlyList<FilesEntryRecord> Entries => _entries;
    static FilesScreen()
    {
        RuntimeProtocol.Register(FilesScreenJsonContext.Default);
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<FilesScreen>(
        "files",
        "1.6.0",
        description: "Multi-source Files Explorer with associated ArtCraft app icons, custody leases, and rich metadata inspector.",
        operations:
        [
            new("open", "Open Files Explorer on the requested mount or view mode."),
            new("refresh", "Refresh mounted storage providers."),
        ]);

    public View Render() => Preview(State);

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        await HydrateMountsAsync(cancellationToken);
    }

    protected override View Render(FilesScreenState s)
    {
        var allEntries = _entries;
        var isPicker = _pickerMode is "open" or "save";
        var activeExtFilter = isPicker && !_pickerShowAllFiles ? _pickerAcceptExtensions : null;
        var visible = FilesCatalogBuilder.FilterEntries(allEntries, s.ActiveMountId, s.SourceFilter, s.TypeFilter, s.SearchQuery, activeExtFilter);
        var selected = visible.FirstOrDefault(e => string.Equals(e.Id, s.SelectedFileId, StringComparison.OrdinalIgnoreCase))
            ?? visible.FirstOrDefault();

        var rootNodes = new List<Node>();
        if (isPicker)
        {
            rootNodes.Add(RenderPickerHeader(s));
        }

        rootNodes.Add(RenderToolbar(s, isPicker));

        if (s.StatusBanner is { Length: > 0 } banner)
        {
            rootNodes.Add(new Banner(
                "banner:files-status",
                banner,
                Tone: "info",
                Action: new Button("btn:dismiss-status", "Dismiss", Variant: ButtonVariant.Ghost).Sends(new FilesDismissBanner()).WithSize(ControlSize.Sm)));
        }

        rootNodes.Add(new SplitPane(
            Ratio: 0.19,
            LeadingExtent: 230,
            Gap: 16,
            Leading: RenderMountTree(s),
            Trailing: new SplitPane(
                Ratio: 0.68,
                LeadingExtent: 560,
                Gap: 16,
                Leading: string.Equals(s.ViewMode, "grid", StringComparison.OrdinalIgnoreCase)
                    ? RenderThumbnailGrid(visible, selected, isPicker)
                    : RenderFileList(visible, selected, isPicker),
                Trailing: RenderRichInspector(selected)), ShellFrame: true));

        if (!isPicker
            && s.ContextMenuFileId is { Length: > 0 } ctxId
            && allEntries.FirstOrDefault(e => string.Equals(e.Id, ctxId, StringComparison.OrdinalIgnoreCase)) is { } ctxFile)
        {
            rootNodes.Add(new ModalOverlay(
                Key: "modal:file-context-menu",
                Title: ctxFile.Name,
                Content: RenderContextMenu(ctxFile),
                Width: 340,
                OnClose: ScreenCommands.Sends(new FilesCloseContextMenu())));
        }

        return new View(isPicker ? (_pickerMode == "save" ? "Save As" : "Open File") : "Files", Layout.VStack(Space.Sm, [.. rootNodes]));
    }

    private Node RenderPickerHeader(FilesScreenState s)
    {
        var isSave = string.Equals(_pickerMode, "save", StringComparison.OrdinalIgnoreCase);
        var studioLabel = string.IsNullOrWhiteSpace(_pickerStudioId)
            ? "Studio"
            : char.ToUpperInvariant(_pickerStudioId[0]) + _pickerStudioId[1..];
        var resolvedTarget = BuildPickerSaveTarget(s);
        var nativeLabel = isSave ? "Save to This PC (Windows Dialog)…" : "Browse This PC (Windows Dialog)…";
        var nativeIntentArg = isSave
            ? $"picker:native-save:{Uri.EscapeDataString(_pickerFileName)}"
            : "picker:native-open";

        var children = new List<Node>
        {
            Layout.HStack(
                Space.Sm,
                new Heading(isSave ? $"Save {studioLabel} Document" : $"Open in {studioLabel}", 3,
                    isSave ? $"Destination: {resolvedTarget}" : "Choose a file from Workspace, Leased PC folders, Drive, Cloud, or Mesh."),
                new Button("btn:picker-native", nativeLabel, Intent: new Intent(IntentKind.OpenWindow, nativeIntentArg), Variant: ButtonVariant.Secondary, Icon: "folder-open").WithSize(ControlSize.Sm),
                new Button("btn:picker-cancel", "Cancel", Intent: new Intent(IntentKind.OpenWindow, "picker:cancel"), Variant: ButtonVariant.Ghost).WithSize(ControlSize.Sm)),
        };

        if (isSave)
        {
            children.Add(Layout.HStack(
                Space.Sm,
                new TextBox(
                    "textbox:picker-filename",
                    "File Name",
                    Value: _pickerFileName,
                    Placeholder: "Untitled.figcraft",
                    LiveChange: true).Sends(new FilesPickerFileNameChanged()),
                new Button(
                    "btn:picker-confirm-save",
                    "Save Here",
                    Intent: new Intent(IntentKind.OpenWindow, $"picker:confirm:{Uri.EscapeDataString(resolvedTarget)}"),
                    Variant: ButtonVariant.Primary,
                    Icon: "save",
                    Enabled: !string.IsNullOrWhiteSpace(_pickerFileName)).WithSize(ControlSize.Sm)));
        }

        return Layout.Panel(
            "panel:files-picker",
            surface: SurfaceKind.Elevated,
            padding: 12,
            children: [.. children]);
    }

    private string BuildPickerSaveTarget(FilesScreenState s)
    {
        var name = string.IsNullOrWhiteSpace(_pickerFileName) ? "Untitled.figcraft" : _pickerFileName.Trim();
        var mount = string.IsNullOrWhiteSpace(s.ActiveMountId) || s.ActiveMountId == "all"
            ? "workspace"
            : s.ActiveMountId.Trim().ToLowerInvariant();
        if (mount == "local" && _leasedFolderPaths.Length > 0)
        {
            return Path.Combine(_leasedFolderPaths[0], name);
        }

        return $"storage://{mount}/{name}";
    }

    private Node RenderToolbar(FilesScreenState s, bool isPicker)
    {
        var isGrid = string.Equals(s.ViewMode, "grid", StringComparison.OrdinalIgnoreCase);
        var items = new List<Node>
        {
            new TextBox(
                "textbox:files-search",
                "Search",
                Kind: TextBoxKind.Search,
                Value: s.SearchQuery,
                Placeholder: "Search PC, Workspace, Drive & Mesh...",
                LiveChange: true).Sends(new FilesSearch()),
            new FilterChipBar(
                "chips:files-filter",
                [
                    new("all", "All Types", string.Equals(s.TypeFilter, "all", StringComparison.OrdinalIgnoreCase)),
                    new("spreadsheets", "Spreadsheets", string.Equals(s.TypeFilter, "spreadsheets", StringComparison.OrdinalIgnoreCase)),
                    new("designs", "Designs", string.Equals(s.TypeFilter, "designs", StringComparison.OrdinalIgnoreCase)),
                    new("pdfs", "PDFs", string.Equals(s.TypeFilter, "pdfs", StringComparison.OrdinalIgnoreCase)),
                    new("source-cycle", $"Source: {SourceLabel(s.SourceFilter)}", !string.Equals(s.SourceFilter, "all", StringComparison.OrdinalIgnoreCase)),
                ],
                ScreenCommands.Sends(new FilesToggleFilter())),
        };

        if (isPicker && _pickerAcceptExtensions is { Length: > 0 })
        {
            items.Add(new Button(
                "btn:picker-toggle-all",
                _pickerShowAllFiles ? "Filter by Studio" : "Show All Files",
                Variant: ButtonVariant.Secondary).Sends(new FilesPickerToggleAllFiles()).WithSize(ControlSize.Sm));
        }
        else if (!isPicker)
        {
            items.Add(new DropDownButton(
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
                Size: ControlSize.Sm));
        }

        items.Add(new Button(
            "btn:toggle-view-mode",
            isGrid ? "List View" : "Grid View",
            Variant: ButtonVariant.Secondary,
            Icon: isGrid ? "list" : "layout-grid").Sends(new FilesToggleViewMode()).WithSize(ControlSize.Sm));
        items.Add(new IconButton("btn:files-refresh", Icons.RefreshCw, "Refresh mounts").Sends(new FilesRefresh()));

        return Layout.HStack(Space.Sm, [.. items]);
    }

    private Node RenderMountTree(FilesScreenState s)
    {
        var localLabel = _leasedFolders is { Length: > 0 } leased
            ? $"This PC · {leased[0]}"
            : "This PC · Downloads";
        return Layout.Panel(
            "panel:mounts",
            surface: SurfaceKind.Recessed,
            padding: 10,
            children:
            [
                new TreeView(
                    "tree:mounts",
                    [
                        new("all", "All Sources", Icon: "layers"),
                        new("local", localLabel, Icon: "monitor"),
                        new("workspace", "IntoChat Workspace", BrandAsset: "assets/icons/apps/files.png"),
                        new("gdrive", "Google Drive", BrandAsset: "assets/icons/brands/gdrive.png"),
                        new("cloud", "IntoChat Cloud", Icon: "cloud"),
                        new("mesh", "Shared via Mesh", BrandAsset: "assets/icons/apps/mesh_devices.png"),
                    ],
                    SelectedId: s.ActiveMountId,
                    OnSelect: ScreenCommands.Sends(new FilesSelectMount())),
            ]);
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
        foreach (var file in visible)
        {
            var isSel = selected is not null && string.Equals(file.Id, selected.Id, StringComparison.OrdinalIgnoreCase);
            var openButton = isPicker
                ? new Button($"btn:pick-row:{file.Id}", "Select", Intent: new Intent(IntentKind.OpenWindow, $"picker:confirm:{Uri.EscapeDataString(file.FullDisplayPath)}"), Variant: ButtonVariant.Primary, Icon: "check").WithSize(ControlSize.Sm)
                : new Button($"btn:open-row:{file.Id}", file.AppDisplayName, Intent: BuildOpenIntent(file), Variant: ButtonVariant.Secondary, Icon: "external-link").WithSize(ControlSize.Sm);
            rows.Add(Layout.Panel(
                key: $"row:{file.Id}",
                surface: isSel ? SurfaceKind.Elevated : SurfaceKind.Recessed,
                padding: 12,
                children:
                [
                    Layout.HStack(
                        Space.Sm,
                        new BrandIcon($"icon:{file.Id}", file.IconAsset, Size: 30, IsAppTile: file.IsAppTile),
                        new Button($"btn:select:{file.Id}", file.Name, Variant: isSel ? ButtonVariant.Soft : ButtonVariant.Ghost).Sends(new FilesSelectFile(file.Id)).WithSize(ControlSize.Sm),
                        new Badge(file.SourceBadge, Tone: isSel ? "accent" : "neutral"),
                        new Text(FilesCatalogBuilder.FormatBytes(file.SizeBytes)) { Tone = "muted", Tabular = true },
                        openButton,
                        new IconButton($"btn:menu:{file.Id}", "ellipsis-vertical", $"Actions for {file.Name}").Sends(new FilesOpenContextMenu(file.Id))),
                ]));
        }

        return Layout.VStack(Space.Sm, [.. rows]);
    }

    private static Node RenderThumbnailGrid(IReadOnlyList<FilesEntryRecord> visible, FilesEntryRecord? selected, bool isPicker)
    {
        if (visible.Count == 0)
        {
            return RenderNoMatchesPanel();
        }

        var cards = new List<Node>(visible.Count);
        foreach (var file in visible)
        {
            var isSel = selected is not null && string.Equals(file.Id, selected.Id, StringComparison.OrdinalIgnoreCase);
            var actionButton = isPicker
                ? new Button($"btn:pick-grid:{file.Id}", "Select", Intent: new Intent(IntentKind.OpenWindow, $"picker:confirm:{Uri.EscapeDataString(file.FullDisplayPath)}"), Variant: ButtonVariant.Primary).WithSize(ControlSize.Sm)
                : new Button($"btn:select:{file.Id}", isSel ? "Selected" : "Inspect", Variant: isSel ? ButtonVariant.Soft : ButtonVariant.Secondary).Sends(new FilesSelectFile(file.Id)).WithSize(ControlSize.Sm);
            cards.Add(Layout.Panel(
                key: $"grid-card:{file.Id}",
                surface: isSel ? SurfaceKind.Elevated : SurfaceKind.Recessed,
                padding: 14,
                children:
                [
                    Layout.HStack(
                        Space.Sm,
                        new BrandIcon($"grid-icon:{file.Id}", file.IconAsset, Size: 36, IsAppTile: file.IsAppTile),
                        new Heading(file.Name, 3, FilesCatalogBuilder.FormatBytes(file.SizeBytes))),
                    Layout.HStack(
                        Space.Xs,
                        new Badge(file.SourceBadge, Tone: isSel ? "accent" : "neutral"),
                        actionButton,
                        new IconButton($"btn:menu:{file.Id}", "ellipsis-vertical", $"Actions for {file.Name}").Sends(new FilesOpenContextMenu(file.Id))),
                ]));
        }

        return Layout.Grid(columns: 2, gap: 14, children: [.. cards]);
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
                Layout.HStack(
                    Space.Sm,
                    new BrandIcon("inspector:icon", selected.IconAsset, Size: 38, IsAppTile: selected.IsAppTile),
                    new Heading(selected.Name, 3, $"{selected.Category} · {FilesCatalogBuilder.FormatBytes(selected.SizeBytes)}")),
                Layout.HStack(
                    Space.Xs,
                    new Button(
                        "btn:inspector-open",
                        $"Open in {selected.AppDisplayName}",
                        Intent: BuildOpenIntent(selected),
                        Variant: ButtonVariant.Primary,
                        Icon: "external-link").WithSize(ControlSize.Sm),
                    new Button(
                        "btn:inspector-ask",
                        "Ask Assistant",
                        Intent: new Intent(IntentKind.OpenWindow, $"ask:Inspect {selected.FullDisplayPath}"),
                        Variant: ButtonVariant.Secondary,
                        Icon: "sparkles").WithSize(ControlSize.Sm)),
                new PropertyGrid(
                    "inspector:metadata",
                    [
                        new("Source", selected.SourceDetail),
                        new("Custody", selected.CustodyLabel),
                        new("Modified", selected.ModifiedLabel),
                        new("Used In", selected.UsedInLabel),
                        new("SHA-256", shaDisplay, Copyable: true),
                    ]),
            ]);
    }

    private static Node RenderContextMenu(FilesEntryRecord file)
        => Layout.VStack(
            Space.Xs,
            new Button("ctx:open-in-app", $"Open in {file.AppDisplayName}", Intent: BuildOpenIntent(file), Variant: ButtonVariant.Primary, Icon: "external-link").WithSize(ControlSize.Sm),
            new Button("ctx:ask-assistant", "Ask Assistant", Intent: new Intent(IntentKind.OpenWindow, $"ask:Inspect {file.FullDisplayPath}"), Variant: ButtonVariant.Secondary, Icon: "sparkles").WithSize(ControlSize.Sm),
            new Button("ctx:manage-custody", "Manage Custody", Intent: new Intent(IntentKind.OpenSettings, "local-access"), Variant: ButtonVariant.Secondary, Icon: "shield-check").WithSize(ControlSize.Sm),
            new Button("ctx:copy-path", "Copy Path", Intent: new Intent(IntentKind.Copy, file.FullDisplayPath), Variant: ButtonVariant.Ghost, Icon: "copy").WithSize(ControlSize.Sm));

    private static Node RenderNoMatchesPanel()
        => Layout.Panel(
            "panel:no-files",
            title: "No matching files",
            subtitle: "Clear your search or filter chips to view files across mounted drives.",
            surface: SurfaceKind.Recessed,
            children: [new Button("btn:clear-filters", "Reset Filters", Variant: ButtonVariant.Secondary).Sends(new FilesResetFilters()).WithSize(ControlSize.Sm)]);

    private async Task HydrateMountsAsync(CancellationToken ct)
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

        var (entries, leased) = await FilesCatalogBuilder.HydrateAsync(Id.Brain, storageMounts, localDisk, ct);
        _entries = entries;
        _leasedFolders = leased;
        if (localDisk is not null)
        {
            try
            {
                var localRoots = await localDisk.Roots(ct);
                _leasedFolderPaths = localRoots.Select(static r => r.Id.Value).Where(static p => !string.IsNullOrWhiteSpace(p)).ToArray();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _leasedFolderPaths = [];
            }
        }

        var selected = State.SelectedFileId;
        if (string.IsNullOrWhiteSpace(selected) || !entries.Any(e => string.Equals(e.Id, selected, StringComparison.OrdinalIgnoreCase)))
        {
            selected = entries.FirstOrDefault()?.Id;
        }

        await Show(State with
        {
            Entries = null,
            SelectedFileId = selected,
            LeasedFolders = null,
        });
    }

    [On]
    public async Task On(FilesOpenPicker msg)
    {
        _pickerMode = msg.Mode is "open" or "save" ? msg.Mode : "save";
        _pickerStudioId = msg.StudioId?.Trim();
        _pickerFileName = msg.SuggestedName?.Trim() ?? string.Empty;
        _pickerAcceptExtensions = ParseAcceptExtensions(msg.Accept);
        _pickerShowAllFiles = false;
        await HydrateMountsAsync(CancellationToken.None);
    }

    [On]
    public Task On(FilesPickerFileNameChanged msg)
    {
        _pickerFileName = msg.Value?.Trim() ?? string.Empty;
        return Show(State);
    }

    [On]
    public Task On(FilesPickerToggleAllFiles _)
    {
        _pickerShowAllFiles = !_pickerShowAllFiles;
        return Show(State);
    }

    [On]
    public Task On(FilesPickerCancel _)
    {
        _pickerMode = null;
        _pickerStudioId = null;
        _pickerFileName = string.Empty;
        _pickerAcceptExtensions = null;
        _pickerShowAllFiles = false;
        return Show(State);
    }

    [On]
    public async Task On(FilesCreateNew msg)
    {
        var appId = msg.Value?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(appId)) { return; }
        IntoChatTelemetry.FilesOpens.Add(1, new KeyValuePair<string, object?>("app_id", appId));
        var sink = signalSink ?? Services?.GetService<IGrainSignalSink>();
        if (sink is not null)
        {
            await sink.PublishAsync(
                new NeuronId(Id.Brain, "app.files", "default"),
                new WindowOpenRequested(appId, null, PopOut: true),
                ephemeral: true,
                CancellationToken.None);
        }

        await Show(State);
    }

    private static string[]? ParseAcceptExtensions(string? accept)
    {
        if (string.IsNullOrWhiteSpace(accept)) { return null; }
        var exts = accept
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static token => token.StartsWith('.'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return exts.Length > 0 ? exts : null;
    }

    [On]
    public async Task On(FilesOpen msg)
    {
        await HydrateMountsAsync(CancellationToken.None);
        var mount = string.IsNullOrWhiteSpace(msg.Mount) ? State.ActiveMountId : msg.Mount.Trim().ToLowerInvariant();
        var mode = msg.ViewMode is "grid" or "list" ? msg.ViewMode : State.ViewMode;
        await Show(State with { ActiveMountId = mount, SearchQuery = msg.Query?.Trim() ?? State.SearchQuery, ViewMode = mode });
    }

    [On]
    public Task On(FilesRefresh _) => HydrateMountsAsync(CancellationToken.None);

    [On]
    public Task On(FilesSearch msg)
    {
        IntoChatTelemetry.FilesSearches.Add(1);
        return Show(State with { SearchQuery = msg.Value?.Trim() ?? string.Empty });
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
            return Show(State with { SourceFilter = nextSource });
        }

        if (raw.StartsWith("source:", StringComparison.Ordinal))
        {
            return Show(State with { SourceFilter = raw["source:".Length..] });
        }

        var normalizedType = raw switch
        {
            "spreadsheets" => "spreadsheets",
            "designs" => "designs",
            "pdfs" => "pdfs",
            _ => "all",
        };
        return Show(State with { TypeFilter = normalizedType });
    }

    [On]
    public Task On(FilesSelectMount msg)
    {
        var mountId = (msg.Value ?? "all").Trim().ToLowerInvariant();
        return Show(State with { ActiveMountId = mountId, SourceFilter = mountId == "all" ? "all" : mountId });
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
        if (entry is not null && !_shaCache.ContainsKey(entry.Id))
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

        await Show(State with { SelectedFileId = msg.Id, ContextMenuFileId = null });
    }

    [On]
    public Task On(FilesOpenContextMenu msg)
        => Show(State with { SelectedFileId = msg.Id, ContextMenuFileId = msg.Id });

    [On]
    public Task On(FilesCloseContextMenu _)
        => Show(State with { ContextMenuFileId = null });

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

        await Show(State with
        {
            SelectedFileId = msg.Id,
            ContextMenuFileId = null,
        });
    }

    [On]
    public Task On(FilesResetFilters _)
        => Show(State with { ActiveMountId = "all", SourceFilter = "all", TypeFilter = "all", SearchQuery = string.Empty });

    [On]
    public Task On(FilesDismissBanner _)
        => Show(State with { StatusBanner = null });

    private FilesEntryRecord? FindEntry(string id)
        => _entries.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));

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
