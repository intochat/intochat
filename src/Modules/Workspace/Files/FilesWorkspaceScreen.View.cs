using System.Globalization;
using DigitalBrain;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.UI;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Modules.Apps;

internal sealed partial class FilesWorkspaceScreen
{
    protected override Node Render(FilesWorkspaceState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var files = state.Files;
        var appKey = AppKey;

        var treeNode = Child<ITreeControl, TreeProps>(TreeKey, BuildTreeProps(state));
        var tableNode = Child<IQueryTableControl, QueryTableProps>(TableKey, BuildTableProps(state));
        var screen = FilesScreen.Compose(
            files,
            state.Width,
            state.PreviewOpen,
            appKey,
            state.PageOffset,
            state.ViewMode,
            treeNode: treeNode,
            tableNode: tableNode);

        static Node CancelButton(string key, string text, int index)
            => FilesUi.Button(key, text, FilesUi.Send(new FilesCancelOperation(index)), style: FilesUi.Secondary);

        var notice = state.Notice ?? files.Message;
        var folderWritable = files.Breadcrumbs.LastOrDefault()?.Item.Flags.HasFlag(ItemFlags.Write) == true;

        var extras = VStack(
            Space.Md,
            [
                Prompt(state, files, appKey),
                notice is not null ? (Node)Banner("Files notice", notice, tone: "info") : null,
                files.InoHandoffPrompt is { } handoffPrompt
                    ? Card("Ino Handoff", handoffPrompt)
                        .Style(Mix.Style()
                            .Tone(UiTone.AccentTint)
                            .Elevation(UiElevation.Subtle)
                            .Padding(16)
                            .Radius(14))[
                        VStack(Space.Xs)[
                            MutedText(files.SelectedNeuronUri ?? "").Tabular(),
                            FilesUi.CopyButton("copy-ino-prompt", FilesCopy.CopyNeuronUri, files.SelectedNeuronUri ?? handoffPrompt)
                        ]
                    ].ToNode()
                    : null,
                Editor(files, state.Typed, appKey),
                QuickWritePanel(state, files, appKey, folderWritable),
                .. OperationCards(state.Started, index => CancelButton("cancel-" + index, "Cancel", index)),
            ]).ToNode();

        var main = VStack(Space.Md, [screen.Main, extras]).ToNode();
        return AppShell(
            key: "files-shell",
            sidebar: screen.Side,
            body: main);
    }

    private static TreeProps BuildTreeProps(FilesWorkspaceState state)
    {
        var files = state.Files;
        var nodes = new List<TreeItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void AddUnique(TreeItem item)
        {
            if (seen.Add(item.Id))
            {
                nodes.Add(item);
            }
        }

        foreach (var storage in files.Storages)
        {
            AddUnique(new TreeItem(
                StorageNodeId(storage.Connection),
                FilesScreen.FormatStorageLabel(storage),
                ParentId: null,
                Icon: storage.Kind == "google-drive" ? "cloud" : "hard-drive",
                IsFolder: true));
        }

        for (var i = 0; i < files.Breadcrumbs.Length; i++)
        {
            var crumb = files.Breadcrumbs[i];
            var parentId = i == 0
                ? StorageNodeId(crumb.Connection)
                : ItemNodeId(files.Breadcrumbs[i - 1].Connection, files.Breadcrumbs[i - 1].Item.Id);
            if (!seen.Contains(parentId))
            {
                parentId = null;
            }

            AddUnique(new TreeItem(
                ItemNodeId(crumb.Connection, crumb.Item.Id),
                crumb.Item.Name,
                ParentId: parentId,
                Icon: Icons.Folder,
                IsFolder: true));
        }

        foreach (var entry in FilesScreen.Ordered(files).Take(100))
        {
            var isFolder = entry.Item.Kind == ItemKind.Folder;
            string? parentId = null;
            if (string.Equals(entry.Connection, files.Connection, StringComparison.Ordinal) && files.Breadcrumbs.Length > 0)
            {
                parentId = ItemNodeId(files.Breadcrumbs[^1].Connection, files.Breadcrumbs[^1].Item.Id);
            }
            else if (seen.Contains(StorageNodeId(entry.Connection)))
            {
                parentId = StorageNodeId(entry.Connection);
            }

            AddUnique(new TreeItem(
                ItemNodeId(entry.Connection, entry.Item.Id),
                entry.Item.Name,
                ParentId: parentId,
                Icon: isFolder ? Icons.Folder : Icons.FileText,
                IsFolder: isFolder));
        }

        string? selectedId = null;
        if (files.Selected is { } sel && seen.Contains(ItemNodeId(sel.Connection, sel.Item.Id)))
        {
            selectedId = ItemNodeId(sel.Connection, sel.Item.Id);
        }
        else if (files.Breadcrumbs.LastOrDefault() is { } current && seen.Contains(ItemNodeId(current.Connection, current.Item.Id)))
        {
            selectedId = ItemNodeId(current.Connection, current.Item.Id);
        }
        else if (files.Connection is { } conn && seen.Contains(StorageNodeId(conn)))
        {
            selectedId = StorageNodeId(conn);
        }

        var expanded = state.ExpandedTreeIds.Where(seen.Contains).ToArray();
        return new TreeProps(nodes, AutomationName: "Files directory tree", SelectedId: selectedId, ExpandedIds: expanded);
    }

    private static QueryTableProps BuildTableProps(FilesWorkspaceState state)
    {
        var files = state.Files;
        QueryTableColumn[] columns =
        [
            new("name", "Name"),
            new("kind", "Type"),
            new("size", "Size"),
            new("modified", "Modified"),
            new("storage", "Storage"),
        ];

        IReadOnlyList<FilesItem> source = files.Searching ? files.Items : FilesScreen.Ordered(files);
        var rows = new List<QueryTableRow>(source.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in source)
        {
            var id = ItemNodeId(entry.Connection, entry.Item.Id);
            if (!seen.Add(id))
            {
                continue;
            }

            var kind = entry.Item.Kind == ItemKind.Folder ? "Folder" : FilesScreen.FileExtensionBadge(entry.Item.Name);
            var size = FilesScreen.FormatItemSize(entry.Item);
            var modified = FilesScreen.FormatItemModified(entry.Item);
            var storageLabel = files.Storages.FirstOrDefault(s => string.Equals(s.Connection, entry.Connection, StringComparison.Ordinal)) is { } st
                ? FilesScreen.FormatStorageLabel(st)
                : entry.Connection;
            rows.Add(new QueryTableRow(id, [entry.Item.Name, kind, size, modified, storageLabel]));
        }

        var selectedRowId = files.Selected is { } sel && seen.Contains(ItemNodeId(sel.Connection, sel.Item.Id))
            ? ItemNodeId(sel.Connection, sel.Item.Id)
            : null;

        return new QueryTableProps(
            "Files",
            columns,
            IsEnabled: true,
            AutomationName: "Files list",
            Rows: rows,
            SelectedRowId: selectedRowId);
    }

    // The inline prompt for a new folder, rename, or upload that came without a name.
    private static Node? Prompt(FilesWorkspaceState state, FilesState files, string appKey)
    {
        if (state.Prompt is not { } operation) { return null; }
        var mkdir = operation == "mkdir";
        var upload = operation == "upload";
        var title = mkdir ? "New folder" : upload ? "Upload file" : "Rename item";
        var subtitle = mkdir
            ? "Enter a single-segment folder name to create in the current directory."
            : upload
                ? "Enter a single-segment filename to upload into the active folder."
                : $"Enter a new name for '{files.Selected?.Item.Name ?? "selected item"}'.";

        return Card(title, subtitle)
            .Style(Mix.Style()
                .Tone(UiTone.Elevated)
                .Elevation(UiElevation.Raised)
                .Padding(16)
                .Radius(14))[
            VStack(Space.Sm)[
                FilesUi.Field(
                    "prompt-input",
                    appKey + "/" + PromptField,
                    FieldKind.Text,
                    mkdir ? "e.g. reports" : upload ? "e.g. notes.txt" : files.Selected?.Item.Name ?? "",
                    label: "Name",
                    value: state.Typed.Prompt ?? "",
                    typed: PromptField),
                upload && !string.IsNullOrWhiteSpace(state.UploadTicketUrl)
                    ? MutedText($"Upload endpoint: {state.UploadTicketUrl}").Tabular().ToNode()
                    : null,
                HStack(Space.Sm)[
                    FilesUi.Button("prompt-confirm", mkdir ? "Create" : upload ? "Upload" : "Rename", FilesUi.Send(new FilesPromptConfirm()), style: FilesUi.Primary),
                    FilesUi.Button("prompt-cancel", "Cancel", FilesUi.Send(new FilesPromptCancel()), style: FilesUi.Ghost)
                ]
            ]
        ].ToNode();
    }

    // The selected text file in an editable field with Save, when the folder takes writes.
    private static Node? Editor(FilesState files, FilesTyped typed, string appKey)
    {
        if (Editable(files) is not { } text || files.Selected is not { } selected) { return null; }
        return Card("Edit " + selected.Item.Name, "Changes are saved as a new version of this file")
            .Style(OsMixStyles.Card(elevated: true))[
            VStack(Space.Sm)[
                FilesUi.Field("editor-content", appKey + "/" + EditorField, FieldKind.Multiline, "File contents…", label: "Contents", value: typed.Editor ?? text, typed: EditorField),
                HStack(Space.Sm)[
                    FilesUi.Button("save-edit", "Save", FilesUi.Send(new FilesSaveEdit()), style: FilesUi.Primary)
                ]
            ]
        ].ToNode();
    }

    // Quick Write & Clipboard disclosure panel owned by Files screen state (replaces legacy Kit.Expander).
    private static Node QuickWritePanel(FilesWorkspaceState state, FilesState files, string appKey, bool folderWritable)
    {
        var open = !state.QuickWriteCollapsed || files.Clipboard is not null;
        return Card(
            "Quick Write & Clipboard",
            "Create or upload a text file or paste clipboard selection into the active folder")
            .Style(OsMixStyles.Card())[
            VStack(Space.Sm)[
                HStack(Space.Sm)[
                    FilesUi.Button("toggle-quick-write", open ? "Hide" : "Show", FilesUi.Send(new FilesToggleQuickWrite()), style: FilesUi.Ghost)
                ],
                open
                    ? VStack(Space.Sm)[
                        FilesUi.Field("input-name", appKey + "/" + NameField, FieldKind.Text, "Single-segment file or folder name…", label: "File or folder name", value: state.Typed.Name ?? "", typed: NameField),
                        FilesUi.Field("input-content", appKey + "/" + ContentField, FieldKind.Multiline, "File contents (max 256 KiB)…", label: "Contents", value: state.Typed.Content ?? "", typed: ContentField),
                        HStack(Space.Sm)[
                            FilesUi.Button("write", "Save text file", FilesUi.Send(new FilesWriteFile()), folderWritable, style: FilesUi.Primary),
                            FilesUi.Button("quick-upload", "Upload to folder", FilesUi.Send(new FilesUploadFile()), folderWritable, style: FilesUi.Secondary, icon: "upload"),
                            FilesUi.Button("paste", files.Clipboard?.Move == true ? "Move here" : "Copy here", FilesUi.Send(new FilesPasteClipboard()), files.Clipboard is not null)
                        ]
                    ].ToNode()
                    : null
            ]
        ].ToNode();
    }

    // One card per started operation, from what its signals reported: the fraction while it runs, its status once done.
    internal static Node[] OperationCards(IReadOnlyList<FilesStartedOperation> started, Func<int, Node> cancel)
    {
        ArgumentNullException.ThrowIfNull(started);
        ArgumentNullException.ThrowIfNull(cancel);
        var cards = new Node[started.Count];
        for (var index = 0; index < cards.Length; index++)
        {
            var operation = started[index];
            if (!operation.Done)
            {
                cards[index] = Card(operation.Label, "Working", [
                    StatusPill(StatusKind.Working, "Working"),
                    Text(operation.Fraction.ToString("P0", CultureInfo.InvariantCulture)).Tabular(),
                    cancel(index),
                ]).Style(OsMixStyles.Card());
                continue;
            }
            var status = operation.Status ?? "Finished";
            cards[index] = Card(operation.Label, status, [
                StatusPill(operation.Failed ? StatusKind.Error : StatusKind.Done, status),
                Text(status),
            ]).Style(OsMixStyles.Card());
        }

        return cards;
    }
}
