using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Signals;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Theme;

namespace IntoChat.Software.Files.Internal;

internal sealed record FilesRenderContext(
    FilesEntryRecord[] Entries,
    FilesLocalRoot[] LocalRoots,
    IReadOnlyDictionary<string, string> ShaCache,
    bool CanGoBack,
    bool CreatingFolder,
    string NewFolderName,
    string? PickerKind,
    string? PickerCallerAppId,
    string PickerFileName,
    string[]? PickerExtensions,
    bool PickerShowAllFiles,
    string PickerSaveTarget);

internal static class FilesViewBuilder
{
    internal static View Build(FilesScreenState s, FilesRenderContext ctx)
    {
        var isPicker = ctx.PickerKind is "select" or "save";
        var activeExtFilter = isPicker && !ctx.PickerShowAllFiles ? ctx.PickerExtensions : null;
        var visible = FilesCatalogBuilder.FilterEntries(ctx.Entries, s.ActiveMountId, s.SourceFilter, s.TypeFilter, s.SearchQuery, activeExtFilter);
        var selected = visible.FirstOrDefault(e => string.Equals(e.Id, s.SelectedFileId, StringComparison.OrdinalIgnoreCase))
            ?? visible.FirstOrDefault(static e => !e.IsFolder)
            ?? visible.FirstOrDefault();

        return isPicker
            ? RenderPickerView(s, ctx, visible, selected)
            : RenderExplorerView(s, ctx, visible, selected);
    }

    private static View RenderExplorerView(FilesScreenState s, FilesRenderContext ctx, IReadOnlyList<FilesEntryRecord> visible, FilesEntryRecord? selected)
    {
        var topChildren = new List<Node>
        {
            RenderExplorerTopBar(s, ctx),
            RenderFilterStrip(s),
        };

        if (ctx.CreatingFolder)
        {
            topChildren.Add(new Row([
                new TextBox("textbox:new-folder-name", "New Folder", Value: ctx.NewFolderName, Placeholder: "Folder name…", LiveChange: true).Sends(new FilesNewFolderNameChanged()),
                new Button("btn:create-folder-confirm", "Create", Variant: ButtonVariant.Primary, Enabled: !string.IsNullOrWhiteSpace(ctx.NewFolderName)).Sends(new FilesCreateFolderSubmit()).WithSize(ControlSize.Sm),
                new Button("btn:create-folder-cancel", "Cancel", Variant: ButtonVariant.Ghost).Sends(new FilesToggleNewFolder()).WithSize(ControlSize.Sm),
            ])
            { Extents = [1, 0, 0], Gap = 8, Padding = 8 });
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
            Leading: RenderMountTree(s, ctx.LocalRoots),
            Trailing: new SplitPane(
                Ratio: 0.69,
                LeadingExtent: 560,
                Gap: 12,
                Leading: new ScrollViewer("scroll:files-list", listNode, Padding: 10),
                Trailing: new ScrollViewer("scroll:files-inspector", RenderRichInspector(selected, ctx.ShaCache), Padding: 10)),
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
            && ctx.Entries.FirstOrDefault(e => string.Equals(e.Id, ctxId, StringComparison.OrdinalIgnoreCase)) is { } ctxFile)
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
                ])
                { Gap = 0 });
        }

        return new View("Files", root);
    }

    private static View RenderPickerView(FilesScreenState s, FilesRenderContext ctx, IReadOnlyList<FilesEntryRecord> visible, FilesEntryRecord? selected)
    {
        var isSave = string.Equals(ctx.PickerKind, "save", StringComparison.OrdinalIgnoreCase);
        var callerLabel = string.IsNullOrWhiteSpace(ctx.PickerCallerAppId)
            ? "Studio"
            : char.ToUpperInvariant(ctx.PickerCallerAppId[0]) + ctx.PickerCallerAppId[1..];
        var nativeLabel = isSave
            ? (OperatingSystem.IsMacOS() ? "Save on This Mac…" : OperatingSystem.IsLinux() ? "Save on This Computer…" : "Save to This PC (Windows Dialog)…")
            : (OperatingSystem.IsMacOS() ? "Browse This Mac…" : OperatingSystem.IsLinux() ? "Browse This Computer…" : "Browse This PC (Windows Dialog)…");

        var headerRow = new Row([
            new Heading(isSave ? $"Save {callerLabel} Document" : $"Open in {callerLabel}", 3),
            new Row([
                new Button("btn:picker-native", nativeLabel, Variant: ButtonVariant.Secondary, Icon: "folder-open").Sends(new FilesTriggerNativeDialog()).WithSize(ControlSize.Sm),
                new IconButton("btn:picker-close", "x", "Cancel").Sends(new FilesCancelPicker()).SkipTabStop(),
            ]) { Gap = 8 },
        ])
        { Justify = "between", Padding = 4 };

        var navItems = new List<Node>
        {
            new IconButton("btn:nav-back", "arrow-left", "Back", Enabled: ctx.CanGoBack).Sends(new FilesNavigateBack()),
            new IconButton("btn:nav-up", "arrow-up", "Up", Enabled: !string.IsNullOrEmpty(s.CurrentPath)).Sends(new FilesNavigateUp()),
            RenderBreadcrumbs(s, ctx.LocalRoots),
            new TextBox("textbox:files-search", "Search", Kind: TextBoxKind.Search, Value: s.SearchQuery, Placeholder: "Filter files…", LiveChange: true).Sends(new FilesSearch()),
        };
        var navExtents = new List<double> { 0, 0, 1, 0.45 };
        if (ctx.PickerExtensions is { Length: > 0 })
        {
            navItems.Add(new Button(
                "btn:picker-toggle-all",
                ctx.PickerShowAllFiles ? "Studio Filter" : "All Files",
                Variant: ButtonVariant.Ghost).Sends(new FilesPickerToggleAllFiles()).WithSize(ControlSize.Sm));
            navExtents.Add(0);
        }

        var topBar = new Column([
            headerRow,
            new Row([.. navItems]) { Extents = [.. navExtents], Gap = 8 },
        ])
        { Gap = 8, Padding = 12 };

        var center = new SplitPane(
            Ratio: 0.24,
            LeadingExtent: 210,
            Gap: 10,
            Leading: RenderMountTree(s, ctx.LocalRoots),
            Trailing: new ScrollViewer("scroll:picker-list", RenderFileList(visible, selected, isPicker: true), Padding: 10),
            ShellFrame: true);

        Node footer;
        if (isSave)
        {
            footer = new Row([
                new TextBox("textbox:picker-filename", "File Name", Value: ctx.PickerFileName, Placeholder: "Untitled.figcraft")
                    .WithOnChange(new FilesPickerFileNameChanged())
                    .WithOnSubmit(new FilesConfirmPicker())
                    .WithAutoFocus()
                    .WithTabIndex(0),
                new Text(ctx.PickerSaveTarget) { Tone = "muted", Role = "user-data" },
                new Button("btn:picker-cancel", "Cancel", Variant: ButtonVariant.Ghost).Sends(new FilesCancelPicker()).WithSize(ControlSize.Sm),
                new Button("btn:picker-confirm-save", "Save Here", Variant: ButtonVariant.Primary, Icon: "save", Enabled: !string.IsNullOrWhiteSpace(ctx.PickerFileName)).Sends(new FilesConfirmPicker()).WithSize(ControlSize.Sm),
            ])
            { Extents = [0.6, 1, 0, 0], Gap = 10, Padding = 12 };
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
            ])
            { Extents = [1, 0, 0], Gap = 10, Padding = 12 };
        }

        return new View(
            isSave ? "Save As" : "Open File",
            new DockPanel(
                Key: "dock:files-picker",
                Top: topBar,
                Center: center,
                Bottom: footer));
    }

    private static Node RenderExplorerTopBar(FilesScreenState s, FilesRenderContext ctx)
    {
        var isGrid = string.Equals(s.ViewMode, "grid", StringComparison.OrdinalIgnoreCase);
        return new Row([
            new IconButton("btn:nav-back", "arrow-left", "Back", Enabled: ctx.CanGoBack).Sends(new FilesNavigateBack()),
            new IconButton("btn:nav-up", "arrow-up", "Up", Enabled: !string.IsNullOrEmpty(s.CurrentPath)).Sends(new FilesNavigateUp()),
            RenderBreadcrumbs(s, ctx.LocalRoots),
            new TextBox(
                "textbox:files-search",
                "Search",
                Kind: TextBoxKind.Search,
                Value: s.SearchQuery,
                Placeholder: $"Search {FilesCatalogBuilder.MachineDisplayName()}, Workspace, Drive & Mesh...",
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
        ])
        { Extents = [0, 0, 1, 0.55, 0, 0, 0, 0], Gap = 8 };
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

    private static Node RenderBreadcrumbs(FilesScreenState s, FilesLocalRoot[] localRoots)
    {
        var segments = new List<BreadcrumbItem>
        {
            new($"mount:{s.ActiveMountId}", MountDisplayName(s.ActiveMountId), Icon: "hard-drive"),
        };

        if (!string.IsNullOrWhiteSpace(s.CurrentPath))
        {
            var matchedRoot = localRoots.FirstOrDefault(r =>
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

    private static Node RenderMountTree(FilesScreenState s, FilesLocalRoot[] localRoots)
    {
        var localChildren = localRoots.Length > 0
            ? localRoots.Select(static r => new TreeItemNode($"local-root:{r.FullPath}", r.Name, Icon: "folder")).ToArray()
            : null;
        var machineName = FilesCatalogBuilder.MachineDisplayName();
        var localLabel = localRoots.Length == 1 ? $"{machineName} · {localRoots[0].Name}" : machineName;
        var selectedTreeId = s.ActiveMountId == "local" && !string.IsNullOrWhiteSpace(s.CurrentPath)
            && localRoots.FirstOrDefault(r => string.Equals(r.FullPath, s.CurrentPath, StringComparison.OrdinalIgnoreCase)) is { } activeRoot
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

    private static Node RenderRichInspector(FilesEntryRecord? selected, IReadOnlyDictionary<string, string> shaCache)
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

        var shaDisplay = shaCache.TryGetValue(selected.Id, out var cachedSha) && cachedSha.Length >= 10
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

    private static string MountDisplayName(string mountId) => mountId.ToLowerInvariant() switch
    {
        "local" => FilesCatalogBuilder.MachineDisplayName(),
        "workspace" => "IntoChat Workspace",
        "gdrive" => "Google Drive",
        "cloud" => "IntoChat Cloud",
        "mesh" => "Shared via Mesh",
        _ => "All Sources",
    };

    private static string SourceLabel(string sourceFilter) => sourceFilter.ToLowerInvariant() switch
    {
        "local" => FilesCatalogBuilder.MachineDisplayName(),
        "workspace" => "Workspace",
        "gdrive" => "Drive",
        "cloud" => "Cloud",
        "mesh" => "Mesh",
        _ => "All",
    };
}
