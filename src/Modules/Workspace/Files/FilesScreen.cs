using System.Globalization;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Modules.Apps;

// Finder-style Files screen built on IntoChat.OS.UI.Kit:
// HeaderBar, clickable path breadcrumb bar, SearchField, list/grid view-mode toggle,
// ITreeControl directory sidebar, IQueryTableControl file list, ResponsiveSplit + rich QuickView inspector.
internal static class FilesScreen
{
    internal sealed record Model(Node Side, Node Main, CollectionDefinition Files, string? ImageUrl);

    public static Model Compose(
        FilesState state,
        int width,
        bool previewOpen,
        string appKey = "owner/apps/files",
        int pageOffset = 0,
        string viewMode = "list",
        Node? treeNode = null,
        Node? tableNode = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        var narrow = width <= 390;
        var isGridView = string.Equals(viewMode, "grid", StringComparison.OrdinalIgnoreCase);

        if (state.Storages.Length == 0 && state.Connection is null && !state.Loading && !state.Searching)
        {
            var emptyMain = VStack(Space.Md)[
                HeaderBar("Files", "Connected storages & hybrid local mounts"),
                Empty(FilesCopy.NoStorageHeading, FilesCopy.NoStorageBody),
                HStack(Space.Sm)[
                    FilesUi.Button("open-settings", FilesCopy.OpenSettings, FilesUi.Send(new FilesOpenSettings()), style: FilesUi.Primary, icon: "plug")
                ]
            ].ToNode();
            var emptySide = VStack(Space.Sm)[
                Heading(FilesCopy.StorageHeading, 3),
                MutedText("No connected locations")
            ].ToNode();
            return new(emptySide, emptyMain, new([], Error: null), null);
        }

        var sideRows = state.Storages.Select((storage, index) =>
        {
            var quota = storage.Error is null ? QuotaText.For(storage.Space ?? Quota.Unknown, storage.Kind) : FilesCopy.Unavailable;
            var isCurrentStorage = string.Equals(state.Connection, storage.Connection, StringComparison.Ordinal);
            var displayLabel = FormatStorageLabel(storage);
            var kindBadge = FormatStorageKindLabel(storage.Kind);
            return Card(displayLabel, quota)[
                HStack(Space.Xs)[
                    StatusPill(
                        storage.Error is not null ? StatusKind.Error : (isCurrentStorage ? StatusKind.Done : StatusKind.Idle),
                        storage.Error is not null ? FilesCopy.Unavailable : (isCurrentStorage ? "Active" : kindBadge)),
                    FilesUi.Button(
                        "storage-open-" + index,
                        storage.Error is null ? "Browse" : FilesCopy.TryAgain,
                        storage.Error is null ? FilesUi.Send(new FilesOpenStorage(storage.Connection, index)) : FilesUi.Send(new FilesRetry()),
                        style: isCurrentStorage ? FilesUi.Primary : FilesUi.Secondary,
                        icon: storage.Kind == "google-drive" ? "cloud" : "hard-drive")
                ]
            ].ToNode();
        }).ToArray();

        List<Node?> sideItems =
        [
            Heading(FilesCopy.StorageHeading, 3, $"{state.Storages.Length} location(s)"),
            .. sideRows,
        ];
        if (treeNode is not null)
        {
            sideItems.Add(Divider("Directory tree"));
            sideItems.Add(treeNode);
        }
        sideItems.Add(Divider());
        sideItems.Add(FilesUi.Button("side-open-settings", FilesCopy.OpenSettings, FilesUi.Send(new FilesOpenSettings()), style: FilesUi.Ghost, icon: "plug"));

        var side = VStack(Space.Sm, [.. sideItems]).ToNode();

        var selected = state.Selected;
        var folder = state.Breadcrumbs.LastOrDefault()?.Item.Flags ?? ItemFlags.None;
        var writable = folder.HasFlag(ItemFlags.Write);
        var create = folder.HasFlag(ItemFlags.CreateFolder);
        var one = selected is not null;
        var file = selected?.Item.Kind == ItemKind.File;

        Node Button<TSignal>(
            string key,
            string text,
            TSignal signal,
            bool enabled,
            string style = FilesUi.Secondary,
            string? icon = null,
            Rule? guard = null) where TSignal : Signal
            => FilesUi.Button(key, text, FilesUi.Send(signal), enabled, style, icon, guard);

        Node CopyOrDisabled(string key, string label, string? value)
            => value is { Length: > 0 }
                ? FilesUi.CopyButton(key, label, value)
                : Button(key, label, new FilesAskIno(), false, FilesUi.Ghost);

        var headerTitle = ActiveFolderDisplayPath(state) ?? "Files";
        var headerSubtitle = state.Searching
            ? $"Search results for \"{state.Search}\""
            : $"{state.Items.Length} item(s)";

        var finderHeader = HeaderBar(
            headerTitle,
            headerSubtitle,
            Button("up", FilesCopy.Up, new FilesNavigateUp(), state.Connection is not null, icon: "arrow-up"),
            Button("view-list", "List", new FilesSetViewMode("list"), true, !isGridView ? FilesUi.Primary : FilesUi.Ghost, icon: "list"),
            Button("view-grid", "Grid", new FilesSetViewMode("grid"), true, isGridView ? FilesUi.Primary : FilesUi.Ghost, icon: "layout-grid"),
            Button("search-all", "Search All Storages", new FilesSearchQuery(state.Search, Everywhere: true), true, icon: Icons.Search),
            Button("apply-filter", "Filter", new FilesFilterQuery(state.Filter), true, FilesUi.Ghost, icon: "filter"));

        var toolbar = Toolbar(
            Button("upload", FilesCopy.Upload, new FilesUploadFile(), writable, FilesUi.Primary, icon: "upload", guard: FilesPathRules.CanWriteFolder(folder)),
            Button("mkdir", FilesCopy.NewFolder, new FilesCreateFolder(), create, icon: "folder-plus", guard: FilesPathRules.CanCreateSubfolder(folder)),
            Button("rename", FilesCopy.Rename, new FilesRenameItem(), one && selected!.Item.Flags.HasFlag(ItemFlags.Rename), icon: "pencil"),
            Button("move", FilesCopy.Move, new FilesClipboardSet(Move: true), one && selected!.Item.Flags.HasFlag(ItemFlags.Move)),
            Button("copy", FilesCopy.Copy, new FilesClipboardSet(Move: false), one && selected!.Item.Flags.HasFlag(ItemFlags.Copy), icon: "copy"),
            CopyOrDisabled("copy-neuron-id", FilesCopy.CopyNeuronId, state.SelectedNeuronUri),
            CopyOrDisabled("copy-display-path", FilesCopy.CopyDisplayPath, selected is not null ? DisplayPath(state, selected) : null),
            Button("ask-ino-toolbar", FilesCopy.AskInoAboutFile, new FilesAskIno(), one || state.Connection is not null || state.Items.Length > 0, FilesUi.Primary, icon: Icons.Sparkles),
            Button("download", FilesCopy.Download, new FilesDownloadFile(), file && selected!.Item.Flags.HasFlag(ItemFlags.Read), FilesUi.Link, icon: "download"),
            Button("delete", FilesCopy.Delete, new FilesDeleteItem(), one && selected!.Item.Flags.HasFlag(ItemFlags.Trash), FilesUi.Danger, icon: Icons.Trash2));

        var files = state.Searching ? SearchCollection(state) : FolderCollection(state);
        var headers = HStack(Space.Sm)[
            Button("sort-name", FilesCopy.NameHeader, new FilesSortBy("name"), true, state.Sort == "name" ? FilesUi.Primary : FilesUi.Ghost),
            Button("sort-size", FilesCopy.SizeHeader, new FilesSortBy("size"), true, state.Sort == "size" ? FilesUi.Primary : FilesUi.Ghost),
            Button("sort-modified", FilesCopy.ModifiedHeader, new FilesSortBy("modified"), true, state.Sort == "modified" ? FilesUi.Primary : FilesUi.Ghost),
            StatusPill(StatusKind.Idle, isGridView ? "Grid view" : "List view")
        ].ToNode();

        var notices = new List<Node>();
        if (state.Loading)
        {
            notices.Add(HStack(Space.Sm)[
                StatusPill(StatusKind.Working, FilesCopy.Loading),
                Text(FilesCopy.Loading)
            ]);
        }

        if (state.StatusTitle is { } title)
        {
            notices.Add(Banner(
                title,
                state.StatusBody ?? FilesCopy.NothingChanged,
                tone: state.StatusSeverity == "warning" ? "warning" : "error"));
            notices.Add(Text(title));
            if (state.StatusBody is { } body)
            {
                notices.Add(MutedText(body));
            }

            if (state.StatusSeverity == "warning")
            {
                notices.Add(HStack(Space.Sm)[
                    FilesUi.Button("try-again", FilesCopy.TryAgain, FilesUi.Send(new FilesRetry()), style: FilesUi.Primary, icon: Icons.RefreshCw)
                ]);
            }
        }

        if (!state.Searching && state.Filter.Length > 0 && files.Items.Length == 0 && !state.Loading && state.StatusTitle is null)
        {
            notices.Add(Empty(FilesCopy.NoMatchHeading, FilesCopy.NoMatchBody(state.Filter)));
            notices.Add(HStack(Space.Sm)[
                FilesUi.Button("clear-filter", FilesCopy.ClearFilter, FilesUi.Send(new FilesFilterQuery("")), style: FilesUi.Primary, icon: "x")
            ]);
        }

        if (!state.Searching && state.Items.Length == 0 && state.Filter.Length == 0 && !state.Loading && state.StatusTitle is null && state.Connection is not null)
        {
            notices.Add(Empty(FilesCopy.EmptyHeading, FilesCopy.EmptyBody));
        }

        foreach (var group in state.Searching ? state.Groups.Where(group => group.Bounded && !group.Failed) : [])
        {
            notices.Add(MutedText(FilesCopy.Bounded(group.Items.Length)));
        }

        if (!state.Searching && state.PreviousConnection is not null)
        {
            notices.Add(FilesUi.Button("back-folder", FilesCopy.BackToFolder, FilesUi.Send(new FilesBackToFolder()), icon: "arrow-left"));
        }

        if (state.Pages.Any(page => !page.Complete))
        {
            notices.Add(FilesUi.Button("more", FilesCopy.LoadMore, FilesUi.Send(new FilesLoadMore()), icon: "chevrons-down"));
        }

        if (state.DownloadUrl is { } download)
        {
            notices.Add(MutedText(download).Tabular());
        }

        if (state.SelectedNeuronUri is { } neuronUri)
        {
            notices.Add(HStack(Space.Sm)[
                Text(neuronUri).Tabular(),
                FilesUi.CopyButton("copy-selected-neuron-uri", FilesCopy.CopyNeuronId + " (" + neuronUri + ")", neuronUri),
                selected is not null
                    ? FilesUi.CopyButton("copy-selected-display-path", FilesCopy.CopyDisplayPath, DisplayPath(state, selected))
                    : null
            ]);
        }

        var preview = Preview(state);
        var itemsNode = BuildItemList(state, pageOffset, isGridView);
        var listChildren = new List<Node?> { headers, Divider() };
        listChildren.AddRange(notices);
        if (tableNode is not null && !isGridView)
        {
            listChildren.Add(tableNode);
        }
        listChildren.Add(itemsNode);

        var list = Surface(SurfaceKind.Elevated)[
            VStack(Space.Sm, [.. listChildren])
        ].ToNode();

        var searchBarRow = Grid(2, Space.Sm)[
            FilesUi.Field("filter", appKey + "/filter", FieldKind.Search, FilesCopy.FilterLabel, label: "", value: state.Filter, typed: FilesWorkspaceScreen.FilterField),
            FilesUi.Field("search", appKey + "/search", FieldKind.Search, FilesCopy.SearchLabel, label: "", value: state.Search, typed: FilesWorkspaceScreen.SearchField)
        ].ToNode();

        var chrome = new Node[]
        {
            finderHeader,
            Crumbs(state, BrainOf(appKey)),
            toolbar,
            searchBarRow,
        };

        var main = narrow && previewOpen && preview is not null
            ? VStack(Space.Md)[
                FilesUi.Button("back-files", FilesCopy.BackToFiles, FilesUi.Send(new FilesBackToFiles()), icon: "arrow-left"),
                preview
            ].ToNode()
            : VStack(
                Space.Md,
                [
                    .. chrome,
                    preview is null
                        ? list
                        : ResponsiveSplit(leading: list, trailing: preview, leadingExtent: 560, gap: Space.Md),
                ]).ToNode();

        return new(
            side,
            main,
            files,
            state.PreviewUrl is { } previewUrl && FilesApp.IsImage(state.Selected?.Item.Name ?? "") ? previewUrl : null);
    }

    private static Node BuildItemList(FilesState state, int pageOffset, bool isGridView)
    {
        var rows = new List<Node>();
        if (state.Searching)
        {
            var itemIdx = 0;
            foreach (var group in state.Groups)
            {
                rows.Add(SectionHeader(group.Label));
                foreach (var entry in group.Items.Take(40))
                {
                    if (itemIdx >= 40) { break; }
                    var rawIndex = Array.IndexOf(state.Items, entry);
                    if (rawIndex < 0) { continue; }
                    var isFolder = entry.Item.Kind == ItemKind.Folder;
                    var isSelected = state.Selected is { } sel && sel.Connection == entry.Connection && sel.Item.Id == entry.Item.Id;
                    rows.Add(HStack(Space.Sm)[
                        FilesUi.Button(
                            "search-item-" + itemIdx,
                            entry.Item.Name,
                            isFolder
                                ? FilesUi.Send(new FilesBrowseFolder(entry.Connection, entry.Item.Id, rawIndex))
                                : FilesUi.Send(new FilesSelectItem(entry.Connection, entry.Item.Id, rawIndex)),
                            style: isSelected ? FilesUi.Primary : FilesUi.Ghost,
                            icon: isFolder ? Icons.Folder : "file"),
                        FlexSpacer(),
                        MutedText(FormatItemMeta(state, entry)).Tabular()
                    ]);
                    itemIdx++;
                }
            }

            return FilesUi.List([.. rows]);
        }

        var ordered = Ordered(state);
        if (ordered.Count == 0)
        {
            return FilesUi.List([]);
        }

        var start = Math.Clamp(pageOffset, 0, Math.Max(0, ordered.Count - 1));
        var slice = ordered.Skip(start).Take(40).ToArray();

        if (isGridView)
        {
            var tiles = new List<Node>(slice.Length);
            for (var i = 0; i < slice.Length; i++)
            {
                var entry = slice[i];
                var rawIndex = Array.IndexOf(state.Items, entry);
                if (rawIndex < 0) { continue; }
                var isFolder = entry.Item.Kind == ItemKind.Folder;
                var isSelected = state.Selected is { } sel && sel.Connection == entry.Connection && sel.Item.Id == entry.Item.Id;
                tiles.Add(Card(entry.Item.Name, FormatItemSize(entry.Item))[
                    VStack(Space.Xs)[
                        StatusPill(isFolder ? StatusKind.Idle : StatusKind.Done, isFolder ? "Folder" : FileExtensionBadge(entry.Item.Name)),
                        HStack(Space.Xs)[
                            FilesUi.Button(
                                "item-open-" + i,
                                entry.Item.Name,
                                isFolder
                                    ? FilesUi.Send(new FilesBrowseFolder(entry.Connection, entry.Item.Id, rawIndex))
                                    : FilesUi.Send(new FilesSelectItem(entry.Connection, entry.Item.Id, rawIndex)),
                                style: isSelected ? FilesUi.Primary : FilesUi.Ghost,
                                icon: isFolder ? Icons.Folder : "file"),
                            FilesUi.Button(
                                "item-select-" + i,
                                isFolder ? "Select" : (isSelected ? "Selected" : "Inspect"),
                                FilesUi.Send(new FilesSelectItem(entry.Connection, entry.Item.Id, rawIndex)),
                                style: isSelected ? FilesUi.Primary : FilesUi.Secondary)
                        ]
                    ]
                ]);
            }

            rows.Add(Grid(3, Space.Sm, tiles.ToArray()));
        }
        else
        {
            for (var i = 0; i < slice.Length; i++)
            {
                var entry = slice[i];
                var rawIndex = Array.IndexOf(state.Items, entry);
                if (rawIndex < 0) { continue; }
                var isFolder = entry.Item.Kind == ItemKind.Folder;
                var isSelected = state.Selected is { } sel && sel.Connection == entry.Connection && sel.Item.Id == entry.Item.Id;
                rows.Add(FilesUi.Row(
                [
                    FilesUi.Button(
                        "item-open-" + i,
                        entry.Item.Name,
                        isFolder
                            ? FilesUi.Send(new FilesBrowseFolder(entry.Connection, entry.Item.Id, rawIndex))
                            : FilesUi.Send(new FilesSelectItem(entry.Connection, entry.Item.Id, rawIndex)),
                        style: isSelected ? FilesUi.Primary : FilesUi.Ghost,
                        icon: isFolder ? Icons.Folder : "file"),
                    FlexSpacer(),
                    MutedText(FormatItemMeta(state, entry)).Tabular().ToNode(),
                    FilesUi.Button(
                        "item-select-" + i,
                        isFolder ? "Select" : (isSelected ? "Selected" : "Inspect"),
                        FilesUi.Send(new FilesSelectItem(entry.Connection, entry.Item.Id, rawIndex)),
                        style: isSelected ? FilesUi.Primary : FilesUi.Secondary),
                ], gap: Space.Sm));
            }
        }

        if (ordered.Count > 40)
        {
            rows.Add(HStack(Space.Sm)[
                FilesUi.Button("page-prev", "Previous 40", FilesUi.Send(new FilesPageMove(-40)), enabled: start > 0, style: FilesUi.Secondary),
                FilesUi.Badge($"{start + 1}-{Math.Min(ordered.Count, start + slice.Length)} of {ordered.Count}", FilesUi.Neutral),
                FilesUi.Button("page-next", "Next 40", FilesUi.Send(new FilesPageMove(40)), enabled: start + 40 < ordered.Count, style: FilesUi.Secondary)
            ]);
        }

        return FilesUi.List([.. rows]);
    }

    internal static string FileExtensionBadge(string name)
    {
        var ext = Path.GetExtension(name).TrimStart('.').ToUpperInvariant();
        return ext.Length > 0 ? ext : "FILE";
    }

    internal static string FormatItemSize(Item item)
    {
        if (item.Kind == ItemKind.Folder) { return "--"; }
        return item.Size is { } bytes
            ? bytes < 1024 ? $"{bytes} B"
            : bytes < 1048576 ? $"{bytes / 1024.0:F1} KB"
            : bytes < 1073741824 ? $"{bytes / 1048576.0:F1} MB"
            : $"{bytes / 1073741824.0:F2} GB"
            : "--";
    }

    internal static string FormatItemModified(Item item)
        => item.Modified is { } mod
            ? mod.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : "—";

    private static string FormatItemMeta(FilesState state, FilesItem entry)
    {
        var item = entry.Item;
        var modPart = FormatItemModified(item);
        var whereSuffix = state.Connection is null && !state.Searching
            ? " · " + (state.Storages.FirstOrDefault(s => string.Equals(s.Connection, entry.Connection, StringComparison.Ordinal)) is { } st
                ? FormatStorageLabel(st)
                : HumanizeOpaqueIdentifier(entry.Connection, "Storage"))
            : "";
        if (item.Kind == ItemKind.Folder) { return $"Folder · -- · {modPart}{whereSuffix}"; }
        return $"{FileExtensionBadge(item.Name)} · {FormatItemSize(item)} · {modPart}{whereSuffix}";
    }

    internal static string FormatStorageLabel(FilesStorage storage)
    {
        if (string.IsNullOrWhiteSpace(storage.Label))
        {
            return FormatStorageKindLabel(storage.Kind);
        }

        var trimmed = storage.Label.Trim();
        if (IsOpaqueHexOrGuid(trimmed))
        {
            return FormatStorageKindLabel(storage.Kind);
        }

        return trimmed;
    }

    private static string FormatStorageKindLabel(string? kind) => (kind ?? "").Trim().ToLowerInvariant() switch
    {
        "windows" => "Windows Storage",
        "local" or "local-disk" => "Local Disk",
        "google-drive" => "Google Drive",
        "onedrive" => "OneDrive",
        "dropbox" => "Dropbox",
        "s3" => "Cloud Storage",
        _ => "Connected Storage",
    };

    private static string HumanizeOpaqueIdentifier(string raw, string fallback)
        => string.IsNullOrWhiteSpace(raw) || IsOpaqueHexOrGuid(raw.Trim()) ? fallback : raw.Trim();

    private static bool IsOpaqueHexOrGuid(string value)
    {
        if (value.Length == 32 && value.All(Uri.IsHexDigit)) { return true; }
        if (value.Length == 36 && Guid.TryParse(value, out _)) { return true; }
        return false;
    }

    public static IReadOnlyList<FilesItem> Ordered(FilesState state)
    {
        var source = state.Items.Where(item => state.Filter.Length == 0 || item.Item.Name.Contains(state.Filter, StringComparison.OrdinalIgnoreCase));
        return [.. Order(source, state.Sort, state.SortDescending)];
    }

    private static CollectionDefinition FolderCollection(FilesState state)
    {
        if (state.Loading || state.StatusTitle is not null)
        {
            return new([], Error: state.Loading ? null : state.StatusTitle, EmptyLabel: null);
        }

        var rows = Ordered(state).Select(Row).ToArray();
        var empty = state.Filter.Length > 0 ? FilesCopy.NoMatchHeading : state.Items.Length == 0 ? FilesCopy.EmptyHeading : null;
        var selection = state.Selected is { } selected ? RowId(selected) : null;
        return new(
            rows,
            Selection: selection,
            Error: null,
            FileMode: true,
            EmptyLabel: rows.Length == 0 ? empty : null,
            Breadcrumbs: [.. state.Breadcrumbs.Select(item => new CollectionBreadcrumb(item.Item.Id.Value, item.Item.Name))]);
    }

    private static CollectionDefinition SearchCollection(FilesState state)
    {
        var items = new List<CollectionItem>();
        foreach (var group in state.Groups)
        {
            items.Add(new("group:" + group.Connection, group.Label, "group", CanActivate: false));
            if (group.Failed) { items.Add(new("notice:" + group.Connection, FilesCopy.GroupSilent(group.Label), "group", CanActivate: false)); }
            else if (group.Items.Length == 0) { items.Add(new("empty:" + group.Connection, FilesCopy.NoMatchesIn(group.Label), "group", CanActivate: false)); }
            else { items.AddRange(group.Items.Select(Row)); }
        }

        return new([.. items], Error: null, FileMode: true, EmptyLabel: null);
    }

    private static CollectionItem Row(FilesItem entry)
    {
        var folder = entry.Item.Kind == ItemKind.Folder;
        var kind = folder ? "folder" : Path.GetExtension(entry.Item.Name).TrimStart('.').ToLowerInvariant();
        if (kind.Length == 0) { kind = "file"; }
        return new(
            RowId(entry),
            entry.Item.Name,
            kind,
            SizeBytes: folder ? null : entry.Item.Size,
            ModifiedAt: entry.Item.Modified,
            TrailingText: folder ? "" : null);
    }

    private static string RowId(FilesItem entry) => entry.Connection + "/" + entry.Item.Id.Value;

    private static string DisplayPath(FilesState state, FilesItem selected)
    {
        var joined = string.Join("/", state.Breadcrumbs.Where(c => c.Connection == selected.Connection).Select(c => c.Item.Name).Append(selected.Item.Name).Where(name => !string.IsNullOrWhiteSpace(name)));
        return string.IsNullOrWhiteSpace(joined) ? selected.Item.Name : joined;
    }

    private static string? ActiveFolderDisplayPath(FilesState state) => state.Breadcrumbs.Length > 0
        ? string.Join("/", state.Breadcrumbs.Select(c => c.Item.Name).Where(n => !string.IsNullOrWhiteSpace(n)))
        : state.Connection is { } conn
            ? (state.Storages.FirstOrDefault(s => s.Connection == conn) is { } st ? FormatStorageLabel(st) : HumanizeOpaqueIdentifier(conn, "Storage"))
            : null;

    private static string? ActiveFolderNeuronUri(FilesState state, string brain)
    {
        if (state.SelectedNeuronUri is { } selectedUri) { return selectedUri; }
        var connection = state.Connection ?? state.Breadcrumbs.LastOrDefault()?.Connection;
        if (string.IsNullOrWhiteSpace(connection)) { return null; }
        var segments = state.Breadcrumbs.Skip(1).Select(folder => SlugSegment(folder.Item.Name)).Where(s => s.Length > 0).ToArray();
        var suffix = segments.Length == 0 ? "" : "/" + string.Join("/", segments);
        return $"neuron://{brain}/{SlugSegment(connection)}.files{suffix}";
    }

    // The brain of an app key "{brain}/apps/{name}".
    private static string BrainOf(string appKey) => appKey.IndexOf('/', StringComparison.Ordinal) is > 0 and var slash ? appKey[..slash] : appKey;

    private static string SlugSegment(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var ch in value.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_') { builder.Append(ch); }
            else if (char.IsWhiteSpace(ch) || ch is '/' or '\\') { builder.Append('-'); }
        }

        return builder.ToString().Trim('-');
    }

    private static Node Crumbs(FilesState state, string brain)
    {
        var pathSegments = new List<Node>
        {
            FilesUi.Button(
                "crumb-root",
                FilesCopy.StorageHeading,
                FilesUi.Send(new FilesOpenRoot()),
                style: state.Connection is null ? FilesUi.Primary : FilesUi.Ghost,
                icon: "hard-drive"),
        };

        if (state.Connection is { } activeConn)
        {
            var storageIdx = Array.FindIndex(state.Storages, s => string.Equals(s.Connection, activeConn, StringComparison.Ordinal));
            var storageLabel = storageIdx >= 0 ? FormatStorageLabel(state.Storages[storageIdx]) : HumanizeOpaqueIdentifier(activeConn, "Storage");
            var storageAction = storageIdx >= 0
                ? FilesUi.Send(new FilesOpenStorage(activeConn, storageIdx))
                : FilesUi.Send(new FilesOpenRoot());
            pathSegments.Add(FilesUi.Button(
                "crumb-storage",
                storageLabel,
                storageAction,
                style: state.Breadcrumbs.Length == 0 ? FilesUi.Primary : FilesUi.Ghost,
                icon: Icons.Folder));
        }

        for (var index = 0; index < state.Breadcrumbs.Length; index++)
        {
            var item = state.Breadcrumbs[index];
            pathSegments.Add(FilesUi.Button(
                "crumb-" + index,
                item.Item.Name,
                FilesUi.Send(new FilesNavigateBreadcrumb(index)),
                style: index == state.Breadcrumbs.Length - 1 ? FilesUi.Primary : FilesUi.Ghost,
                icon: Icons.Folder));
        }

        var trailing = new List<Node>();
        var activeUri = ActiveFolderNeuronUri(state, brain);
        var activeDisplayPath = state.Selected is { } sel ? DisplayPath(state, sel) : ActiveFolderDisplayPath(state);

        if (activeUri is { Length: > 0 })
        {
            trailing.Add(StatusPill(StatusKind.Idle, activeUri));
            trailing.Add(FilesUi.CopyButton("crumb-copy-neuron-uri", FilesCopy.CopyNeuronUri + " (" + FilesCopy.CopyNeuronUriShortcut + ")", activeUri));
        }
        else
        {
            trailing.Add(FilesUi.Button("crumb-copy-neuron-uri", FilesCopy.CopyNeuronUri + " (" + FilesCopy.CopyNeuronUriShortcut + ")", FilesUi.Send(new FilesAskIno()), enabled: false, style: FilesUi.Ghost));
        }

        trailing.Add(activeDisplayPath is { Length: > 0 }
            ? FilesUi.CopyButton("crumb-copy-display-path", FilesCopy.CopyDisplayPath, activeDisplayPath)
            : FilesUi.Button("crumb-copy-display-path", FilesCopy.CopyDisplayPath, FilesUi.Send(new FilesAskIno()), enabled: false, style: FilesUi.Ghost));

        return Surface(SurfaceKind.Recessed, padding: Space.Sm)[
            HStack(Space.Xs, [Breadcrumb([.. pathSegments]), FlexSpacer(), .. trailing])
        ];
    }

    private static Node? Preview(FilesState state)
    {
        var selected = state.Selected;
        if (selected is null && state.PreviewApp is null && state.PreviewUrl is null && state.Preview is null)
        {
            return null;
        }

        var children = new List<Node>
        {
            StatusPill(StatusKind.Done, FilesCopy.QuickViewHeading),
        };

        if (selected is not null)
        {
            var isFolder = selected.Item.Kind == ItemKind.Folder;
            var kindText = isFolder
                ? "Folder"
                : (Path.GetExtension(selected.Item.Name).TrimStart('.').ToUpperInvariant() is { Length: > 0 } ext ? ext + " file" : "File");
            var sizeText = selected.Item.Size is { } bytes ? $" · {bytes} B" : "";
            children.Add(Text($"{kindText}{sizeText} · {DisplayPath(state, selected)}").Tabular());
            children.Add(Table(
                "Metadata",
                ["Field", "Value"],
                [
                    ["Name", selected.Item.Name],
                    ["Type", kindText],
                    ["Size", FormatItemSize(selected.Item)],
                    ["Modified", FormatItemModified(selected.Item)],
                    ["Storage", selected.Connection],
                ]));

            var caps = FormatCapabilities(selected.Item.Flags);
            if (caps.Length > 0)
            {
                children.Add(HStack(Space.Xs, [.. caps.Select(c => (Node)StatusPill(StatusKind.Idle, c))]));
            }
        }

        if (state.SelectedNeuronUri is { } qvUri)
        {
            children.Add(MutedText(qvUri).Tabular());
        }

        var actionButtons = new List<Node?>
        {
            FilesUi.Button("ask-ino", FilesCopy.AskInoAboutFile, FilesUi.Send(new FilesAskIno()), enabled: selected is not null, style: FilesUi.Primary, icon: Icons.Sparkles),
            state.SelectedNeuronUri is { } copyUri
                ? FilesUi.CopyButton("quick-view-copy-neuron-uri", FilesCopy.CopyNeuronUri, copyUri)
                : FilesUi.Button("quick-view-copy-neuron-uri", FilesCopy.CopyNeuronUri, FilesUi.Send(new FilesAskIno()), enabled: false, style: FilesUi.Ghost),
            selected is not null
                ? FilesUi.CopyButton("quick-view-copy-display-path", FilesCopy.CopyDisplayPath, DisplayPath(state, selected))
                : FilesUi.Button("quick-view-copy-display-path", FilesCopy.CopyDisplayPath, FilesUi.Send(new FilesAskIno()), enabled: false, style: FilesUi.Ghost),
        };

        if (selected is { Item.Kind: ItemKind.Folder })
        {
            actionButtons.Add(FilesUi.Button("quick-view-open-folder", "Open folder", FilesUi.Send(new FilesBrowseFolder(selected.Connection, selected.Item.Id)), style: FilesUi.Secondary, icon: Icons.Folder));
        }
        else if (selected is { Item.Kind: ItemKind.File } && selected.Item.Flags.HasFlag(ItemFlags.Read))
        {
            actionButtons.Add(FilesUi.Button("quick-view-download", FilesCopy.Download, FilesUi.Send(new FilesDownloadFile(selected.Connection, selected.Item.Id)), style: FilesUi.Secondary, icon: "download"));
            if (state.DownloadUrl is { Length: > 0 } dlUrl)
            {
                actionButtons.Add(Button("Open file URL", "external-link")
                    .Key("quick-view-open-url")
                    .Small()
                    .WithIntent(IntentKind.OpenWindow, dlUrl)
                    .ToNode());
            }
        }

        if (selected is not null && selected.Item.Flags.HasFlag(ItemFlags.Rename))
        {
            actionButtons.Add(FilesUi.Button("quick-view-rename", FilesCopy.Rename, FilesUi.Send(new FilesRenameItem()), style: FilesUi.Ghost, icon: "pencil"));
        }
        if (selected is not null && selected.Item.Flags.HasFlag(ItemFlags.Trash))
        {
            actionButtons.Add(FilesUi.Button("quick-view-delete", FilesCopy.Delete, FilesUi.Send(new FilesDeleteItem(selected.Connection, selected.Item.Id)), style: FilesUi.Danger, icon: Icons.Trash2));
        }

        children.Add(HStack(Space.Xs, [.. actionButtons]));

        if (state.InoHandoffPrompt is { } handoff)
        {
            children.Add(MutedText(handoff));
        }

        if (state.PreviewApp is { } app)
        {
            children.Add(Card(app, "Smart App source folder")[
                FilesUi.Button("open-app", FilesCopy.OpenApp, FilesUi.Send(new FilesOpenApp()), style: FilesUi.Primary)
            ]);
        }
        else if (state.PreviewUrl is { } url)
        {
            var fileName = selected?.Item.Name ?? "";
            var mediaKind = FilesApp.IsAudio(fileName) ? "audio"
                : FilesApp.IsVideo(fileName) ? "video"
                : FilesApp.IsPdf(fileName) ? "pdf"
                : "image";
            var cardTitle = mediaKind == "image" ? (selected?.Item.Name ?? "Preview") : fileName;
            if (mediaKind == "image")
            {
                children.Add(VStack(Space.Xs)[
                    Image(url, cardTitle),
                    MutedText($"image · {cardTitle}")
                ]);
            }
            else
            {
                children.Add(VStack(Space.Xs)[
                    Card(cardTitle, $"{mediaKind.ToUpperInvariant()} preview"),
                    MutedText(url).Tabular()
                ]);
            }
        }
        else if (state.Preview is { } text)
        {
            var fileName = selected?.Item.Name ?? "";
            var kind = FilesApp.IsMarkdown(fileName) ? "markdown" : (FilesApp.IsCode(fileName) ? "code" : "text");
            var lineCount = text.Length == 0 ? 0 : text.Count(static c => c == '\n') + 1;
            var renderedPreview = fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && IsValidJson(text)
                ? JsonTree(fileName, text)
                : kind switch
                {
                    "markdown" => new Markdown(text),
                    "code" => CodeBlock(text, CodeLanguageFor(fileName)),
                    _ => (Node)Surface(SurfaceKind.Recessed, padding: Space.Sm)[Text(text).Tabular()],
                };

            var previewNodes = new List<Node>
            {
                HStack(Space.Xs)[
                    StatusPill(StatusKind.Idle, kind),
                    StatusPill(StatusKind.Idle, $"{lineCount.ToString(CultureInfo.InvariantCulture)} lines · {text.Length.ToString(CultureInfo.InvariantCulture)} chars")
                ],
                renderedPreview,
            };
            if (state.PreviewNote is { } note)
            {
                previewNodes.Add(MutedText(note));
            }

            children.Add(VStack(Space.Xs, previewNodes.ToArray()));
        }

        return Card(
            selected?.Item.Name ?? FilesCopy.QuickViewHeading,
            state.SelectedNeuronUri ?? FilesCopy.QuickViewHeading,
            [.. children]);
    }

    private static bool IsValidJson(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) { return false; }
        try
        {
            using var _ = JsonDocument.Parse(text);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string[] FormatCapabilities(ItemFlags flags)
    {
        var caps = new List<string>(5);
        if (flags.HasFlag(ItemFlags.Read)) { caps.Add("Read"); }
        if (flags.HasFlag(ItemFlags.Write)) { caps.Add("Write"); }
        if (flags.HasFlag(ItemFlags.CreateFolder)) { caps.Add("New Folder"); }
        if (flags.HasFlag(ItemFlags.Rename)) { caps.Add("Rename"); }
        if (flags.HasFlag(ItemFlags.Trash)) { caps.Add("Trash"); }
        return [.. caps];
    }

    private static string CodeLanguageFor(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".cs" => "csharp",
        ".dart" => "dart",
        ".json" => "json",
        ".ts" or ".tsx" => "typescript",
        ".js" or ".jsx" => "javascript",
        ".py" => "python",
        ".sql" => "sql",
        ".yaml" or ".yml" => "yaml",
        ".xml" or ".csproj" => "xml",
        ".sh" or ".ps1" => "bash",
        _ => "text",
    };

    private static IEnumerable<FilesItem> Order(IEnumerable<FilesItem> items, string sort, bool descending)
    {
        var list = items.ToArray();
        return Sort(list.Where(item => item.Item.Kind == ItemKind.Folder), sort, descending)
            .Concat(Sort(list.Where(item => item.Item.Kind != ItemKind.Folder), sort, descending));
    }

    private static IEnumerable<FilesItem> Sort(IEnumerable<FilesItem> items, string sort, bool descending) => sort switch
    {
        "size" => descending ? items.OrderByDescending(item => item.Item.Size ?? -1) : items.OrderBy(item => item.Item.Size ?? -1),
        "modified" => descending
            ? items.OrderByDescending(item => item.Item.Modified ?? DateTimeOffset.MinValue)
            : items.OrderBy(item => item.Item.Modified ?? DateTimeOffset.MinValue),
        _ => descending
            ? items.OrderByDescending(item => item.Item.Name, StringComparer.OrdinalIgnoreCase)
            : items.OrderBy(item => item.Item.Name, StringComparer.OrdinalIgnoreCase),
    };
}

// The listing the screen derives from the state: the rows, selection and breadcrumbs it draws.
internal sealed record CollectionDefinition(
    CollectionItem[] Items,
    string? Selection = null,
    string? Cursor = null,
    string? Error = null,
    bool FileMode = true,
    bool SelectionEnabled = true,
    string? EmptyLabel = null,
    CollectionBreadcrumb[]? Breadcrumbs = null);

internal sealed record CollectionBreadcrumb(string Id, string Label);

internal sealed record CollectionItem(
    string Id,
    string Label,
    string Kind,
    string? SecondaryText = null,
    long? SizeBytes = null,
    DateTimeOffset? ModifiedAt = null,
    bool CanActivate = true,
    string? TrailingText = null);
