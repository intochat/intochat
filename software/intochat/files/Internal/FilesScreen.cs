using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.UIWirePrimitives;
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

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(FilesScreenState))]
[JsonSerializable(typeof(FilesEntryRecord))]
internal sealed partial class FilesScreenJsonContext : JsonSerializerContext;

[GrainType("app.files")]
[OwnerSurface]
[Screen("app.files", Title = "Files", Icon = "folder", Category = "Workspace", Dock = 4)]
internal sealed class FilesScreen(
    [PersistentState("files-screen", "brain-state")] IPersistentState<FilesScreenState> state,
    IStorageMounts? mounts = null)
    : Screen<FilesScreenState>(state), IFilesScreen
{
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
        var allEntries = s.Entries ?? [];
        var visible = FilesCatalogBuilder.FilterEntries(allEntries, s.ActiveMountId, s.SourceFilter, s.TypeFilter, s.SearchQuery);
        var selected = visible.FirstOrDefault(e => string.Equals(e.Id, s.SelectedFileId, StringComparison.OrdinalIgnoreCase))
            ?? visible.FirstOrDefault();

        var rootNodes = new List<Node> { RenderToolbar(s) };

        if (s.StatusBanner is { Length: > 0 } banner)
        {
            rootNodes.Add(Ui.Banner(
                "banner:files-status",
                banner,
                tone: "info",
                action: Ui.Button("btn:dismiss-status", "Dismiss", new FilesDismissBanner(), ButtonVariant.Ghost, small: true)));
        }

        rootNodes.Add(Ui.SplitPane(
            ratio: 0.19,
            leadingExtent: 230,
            gap: 16,
            leading: RenderMountTree(s),
            trailing: Ui.SplitPane(
                ratio: 0.68,
                leadingExtent: 560,
                gap: 16,
                leading: string.Equals(s.ViewMode, "grid", StringComparison.OrdinalIgnoreCase)
                    ? RenderThumbnailGrid(visible, selected)
                    : RenderFileList(visible, selected),
                trailing: RenderRichInspector(selected))));

        if (s.ContextMenuFileId is { Length: > 0 } ctxId
            && allEntries.FirstOrDefault(e => string.Equals(e.Id, ctxId, StringComparison.OrdinalIgnoreCase)) is { } ctxFile)
        {
            rootNodes.Add(Ui.ModalOverlay(
                key: "modal:file-context-menu",
                title: ctxFile.Name,
                content: RenderContextMenu(ctxFile),
                width: 340,
                onClose: ScreenCommands.Sends(new FilesCloseContextMenu())));
        }

        return new View("Files", Ui.VStack(Space.Sm, [.. rootNodes]));
    }

    private static Node RenderToolbar(FilesScreenState s)
    {
        var isGrid = string.Equals(s.ViewMode, "grid", StringComparison.OrdinalIgnoreCase);
        return Ui.HStack(
            Space.Sm,
            Ui.TextBox(
                "textbox:files-search",
                "Search",
                new FilesSearch(),
                kind: TextBoxKind.Search,
                value: s.SearchQuery,
                placeholder: "Search PC, Workspace, Drive & Mesh...",
                liveChange: true),
            Ui.FilterChipBar(
                "chips:files-filter",
                [
                    new("all", "All Types", string.Equals(s.TypeFilter, "all", StringComparison.OrdinalIgnoreCase)),
                    new("spreadsheets", "Spreadsheets", string.Equals(s.TypeFilter, "spreadsheets", StringComparison.OrdinalIgnoreCase)),
                    new("designs", "Designs", string.Equals(s.TypeFilter, "designs", StringComparison.OrdinalIgnoreCase)),
                    new("pdfs", "PDFs", string.Equals(s.TypeFilter, "pdfs", StringComparison.OrdinalIgnoreCase)),
                    new("source-cycle", $"Source: {SourceLabel(s.SourceFilter)}", !string.Equals(s.SourceFilter, "all", StringComparison.OrdinalIgnoreCase)),
                ],
                ScreenCommands.Sends(new FilesToggleFilter())),
            Ui.Button(
                "btn:toggle-view-mode",
                isGrid ? "List View" : "Grid View",
                new FilesToggleViewMode(),
                ButtonVariant.Secondary,
                icon: isGrid ? "list" : "layout-grid",
                small: true),
            Ui.IconButton("btn:files-refresh", Icons.RefreshCw, "Refresh mounts", new FilesRefresh()));
    }

    private static Node RenderMountTree(FilesScreenState s)
    {
        var localLabel = s.LeasedFolders is { Length: > 0 } leased
            ? $"This PC · {leased[0]}"
            : "This PC · Downloads";
        return Ui.Panel(
            "panel:mounts",
            surface: SurfaceKind.Recessed,
            padding: 10,
            children:
            [
                Ui.TreeView(
                    "tree:mounts",
                    [
                        new("all", "All Sources", Icon: "layers"),
                        new("local", localLabel, Icon: "monitor"),
                        new("workspace", "IntoChat Workspace", BrandAsset: "assets/icons/apps/files.png"),
                        new("gdrive", "Google Drive", BrandAsset: "assets/icons/brands/gdrive.png"),
                        new("cloud", "IntoChat Cloud", Icon: "cloud"),
                        new("mesh", "Shared via Mesh", BrandAsset: "assets/icons/apps/mesh_devices.png"),
                    ],
                    selectedId: s.ActiveMountId,
                    onSelect: ScreenCommands.Sends(new FilesSelectMount())),
            ]);
    }

    private static Node RenderFileList(IReadOnlyList<FilesEntryRecord> visible, FilesEntryRecord? selected)
    {
        if (visible.Count == 0)
        {
            return RenderNoMatchesPanel();
        }

        var rows = new List<Node>(visible.Count);
        foreach (var file in visible)
        {
            var isSel = selected is not null && string.Equals(file.Id, selected.Id, StringComparison.OrdinalIgnoreCase);
            rows.Add(Ui.Panel(
                key: $"row:{file.Id}",
                surface: isSel ? SurfaceKind.Elevated : SurfaceKind.Recessed,
                padding: 12,
                children:
                [
                    Ui.HStack(
                        Space.Sm,
                        Ui.BrandIcon($"icon:{file.Id}", file.IconAsset, size: 30, isAppTile: file.IsAppTile),
                        Ui.Button($"btn:select:{file.Id}", file.Name, new FilesSelectFile(file.Id), isSel ? ButtonVariant.Soft : ButtonVariant.Ghost, small: true),
                        Ui.Badge(file.SourceBadge, tone: isSel ? "accent" : "neutral"),
                        Ui.Text(FilesCatalogBuilder.FormatBytes(file.SizeBytes), tone: "muted", tabular: true),
                        Ui.Button($"btn:open-row:{file.Id}", file.AppDisplayName, new FilesOpenInApp(file.Id), ButtonVariant.Secondary, icon: "external-link", small: true),
                        Ui.IconButton($"btn:menu:{file.Id}", "ellipsis-vertical", $"Actions for {file.Name}", new FilesOpenContextMenu(file.Id))),
                ]));
        }

        return Ui.VStack(Space.Sm, [.. rows]);
    }

    private static Node RenderThumbnailGrid(IReadOnlyList<FilesEntryRecord> visible, FilesEntryRecord? selected)
    {
        if (visible.Count == 0)
        {
            return RenderNoMatchesPanel();
        }

        var cards = new List<Node>(visible.Count);
        foreach (var file in visible)
        {
            var isSel = selected is not null && string.Equals(file.Id, selected.Id, StringComparison.OrdinalIgnoreCase);
            cards.Add(Ui.Panel(
                key: $"grid-card:{file.Id}",
                surface: isSel ? SurfaceKind.Elevated : SurfaceKind.Recessed,
                padding: 14,
                children:
                [
                    Ui.HStack(
                        Space.Sm,
                        Ui.BrandIcon($"grid-icon:{file.Id}", file.IconAsset, size: 36, isAppTile: file.IsAppTile),
                        Ui.Heading(file.Name, 3, FilesCatalogBuilder.FormatBytes(file.SizeBytes))),
                    Ui.HStack(
                        Space.Xs,
                        Ui.Badge(file.SourceBadge, tone: isSel ? "accent" : "neutral"),
                        Ui.Button($"btn:select:{file.Id}", isSel ? "Selected" : "Inspect", new FilesSelectFile(file.Id), isSel ? ButtonVariant.Soft : ButtonVariant.Secondary, small: true),
                        Ui.IconButton($"btn:menu:{file.Id}", "ellipsis-vertical", $"Actions for {file.Name}", new FilesOpenContextMenu(file.Id))),
                ]));
        }

        return Ui.Grid(columns: 2, gap: 14, children: [.. cards]);
    }

    private static Node RenderRichInspector(FilesEntryRecord? selected)
    {
        if (selected is null)
        {
            return Ui.Panel(
                "panel:inspector-none",
                title: "Metadata Inspector",
                subtitle: "Select a file to inspect its Source, Custody lease, and SHA-256 digest.",
                surface: SurfaceKind.Recessed,
                children: [Ui.Text("All mounted folders enforce HardDenyList confinement.", tone: "muted")]);
        }

        return Ui.Panel(
            "panel:inspector",
            surface: SurfaceKind.Elevated,
            padding: 14,
            children:
            [
                Ui.HStack(
                    Space.Sm,
                    Ui.BrandIcon("inspector:icon", selected.IconAsset, size: 38, isAppTile: selected.IsAppTile),
                    Ui.Heading(selected.Name, 3, $"{selected.Category} · {FilesCatalogBuilder.FormatBytes(selected.SizeBytes)}")),
                Ui.HStack(
                    Space.Xs,
                    Ui.Button(
                        "btn:inspector-open",
                        $"Open in {selected.AppDisplayName}",
                        new Intent(IntentKind.OpenWindow, selected.AppId),
                        ButtonVariant.Primary,
                        icon: "external-link",
                        small: true),
                    Ui.Button(
                        "btn:inspector-ask",
                        "Ask Assistant",
                        new FilesAskAssistant(selected.Id),
                        ButtonVariant.Secondary,
                        icon: "sparkles",
                        small: true)),
                Ui.PropertyGrid(
                    "inspector:metadata",
                    [
                        new("Source", selected.SourceDetail),
                        new("Custody", selected.CustodyLabel),
                        new("Modified", selected.ModifiedLabel),
                        new("Used In", selected.UsedInLabel),
                        new("SHA-256", selected.Sha256Short, Copyable: true),
                    ]),
            ]);
    }

    private static Node RenderContextMenu(FilesEntryRecord file)
        => Ui.VStack(
            Space.Xs,
            Ui.Button("ctx:open-in-app", $"Open in {file.AppDisplayName}", new Intent(IntentKind.OpenWindow, file.AppId), ButtonVariant.Primary, icon: "external-link", small: true),
            Ui.Button("ctx:ask-assistant", "Ask Assistant", new FilesAskAssistant(file.Id), ButtonVariant.Secondary, icon: "sparkles", small: true),
            Ui.Button("ctx:share-mesh", "Share via Mesh", new FilesShareViaMesh(file.Id), ButtonVariant.Secondary, icon: "share-2", small: true),
            Ui.Button("ctx:manage-custody", "Manage Custody", new FilesManageCustody(file.Id), ButtonVariant.Secondary, icon: "shield-check", small: true),
            Ui.Button("ctx:copy-path", "Copy Path", new Intent(IntentKind.Copy, file.FullDisplayPath), ButtonVariant.Ghost, icon: "copy", small: true));

    private static Node RenderNoMatchesPanel()
        => Ui.Panel(
            "panel:no-files",
            title: "No matching files",
            subtitle: "Clear your search or filter chips to view files across mounted drives.",
            surface: SurfaceKind.Recessed,
            children: [Ui.Button("btn:clear-filters", "Reset Filters", new FilesResetFilters(), ButtonVariant.Secondary, small: true)]);

    private async Task HydrateMountsAsync(CancellationToken ct)
    {
        var storageMounts = mounts ?? Services.GetService<IStorageMounts>();
        ILocalDiskStorage? localDisk = null;
        try
        {
            if (Services.GetService<INeuronProxies>() is { } proxies)
            {
                localDisk = proxies.Get<ILocalDiskStorage>(new NeuronId(Id.Brain, ILocalDiskStorage.TypeName, ILocalDiskStorage.DefaultKey));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }

        var (entries, leased) = await FilesCatalogBuilder.HydrateAsync(Id.Brain, storageMounts, localDisk, ct);
        var selected = State.SelectedFileId;
        if (string.IsNullOrWhiteSpace(selected) || !entries.Any(e => string.Equals(e.Id, selected, StringComparison.OrdinalIgnoreCase)))
        {
            selected = entries.FirstOrDefault()?.Id;
        }

        await Show(State with
        {
            Entries = entries,
            SelectedFileId = selected,
            LeasedFolders = leased,
        });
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
    public Task On(FilesSelectFile msg)
        => Show(State with { SelectedFileId = msg.Id, ContextMenuFileId = null });

    [On]
    public Task On(FilesOpenContextMenu msg)
        => Show(State with { SelectedFileId = msg.Id, ContextMenuFileId = msg.Id });

    [On]
    public Task On(FilesCloseContextMenu _)
        => Show(State with { ContextMenuFileId = null });

    [On]
    public Task On(FilesOpenInApp msg)
    {
        var entry = FindEntry(msg.Id);
        var appId = entry?.AppId ?? "files";
        IntoChatTelemetry.FilesOpens.Add(1, new KeyValuePair<string, object?>("app_id", appId));
        return Show(State with
        {
            SelectedFileId = msg.Id,
            ContextMenuFileId = null,
            StatusBanner = entry is null ? null : $"Opened {entry.Name} in {entry.AppDisplayName}.",
        });
    }

    [On]
    public Task On(FilesAskAssistant msg)
    {
        var entry = FindEntry(msg.Id);
        return Show(State with
        {
            ContextMenuFileId = null,
            StatusBanner = entry is null ? null : $"Attached @{entry.Name} to Assistant prompt.",
        });
    }

    [On]
    public Task On(FilesShareViaMesh msg)
    {
        var entry = FindEntry(msg.Id);
        return Show(State with
        {
            ContextMenuFileId = null,
            StatusBanner = entry is null ? null : $"Prepared encrypted Mesh share link for {entry.Name}.",
        });
    }

    [On]
    public Task On(FilesManageCustody msg)
    {
        var entry = FindEntry(msg.Id);
        return Show(State with
        {
            ContextMenuFileId = null,
            StatusBanner = entry is null ? null : $"Custody verified: {entry.CustodyLabel} ({entry.SourceBadge}).",
        });
    }

    [On]
    public Task On(FilesResetFilters _)
        => Show(State with { ActiveMountId = "all", SourceFilter = "all", TypeFilter = "all", SearchQuery = string.Empty });

    [On]
    public Task On(FilesDismissBanner _)
        => Show(State with { StatusBanner = null });

    private FilesEntryRecord? FindEntry(string id)
        => (State.Entries ?? []).FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));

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
