/*
# Files
Role: Shell
Shipped: true
Operations: run

Browse, search, create and manage files across connected storages, with safe confirmations. One screen (`app.files`): storages
and directory tree (`ITreeControl`) in the sidebar, the folder or search results (`IQueryTableControl` + list/grid) with a rich
QuickView inspector, an inline prompt for a new name or upload, an editor for a selected text file, and the operations it started.
*/
using System.ComponentModel;
using System.Globalization;
using System.Text;
using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Contracts;
using DigitalBrain.Errors;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Operations;
using DigitalBrain.Runtime.Http.Storage;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.Flutter;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

// Backward-compatible legacy verb signal; typed signals below are preferred and safe under concurrent navigation.
[Signal(Alias)]
internal sealed record FilesRun(string Operation, long Revision, int? Index = null, bool Everywhere = false) : DigitalBrain.Signal
{
    internal const string Alias = "files.run";
}

// What a person typed into one Files field, sent after each pause in typing: the screen keeps it in its state until the request
// that uses it. Search and filter run as they change.
[Signal(Alias)]
internal sealed record FilesType(string Field, [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Value = null) : DigitalBrain.Signal
{
    internal const string Alias = "files.type";
}

[Signal("files.open-root")] internal sealed record FilesOpenRoot : DigitalBrain.Signal;
[Signal("files.open-storage")] internal sealed record FilesOpenStorage(string Connection = "", int? Index = null) : DigitalBrain.Signal;
[Signal("files.browse-folder")] internal sealed record FilesBrowseFolder(string Connection = "", ItemId? Folder = null, int? Index = null) : DigitalBrain.Signal;
[Signal("files.select-item")] internal sealed record FilesSelectItem(string Connection = "", ItemId? ItemId = null, int? Index = null) : DigitalBrain.Signal;
[Signal("files.up")] internal sealed record FilesNavigateUp : DigitalBrain.Signal;
[Signal("files.breadcrumb")] internal sealed record FilesNavigateBreadcrumb(int Index) : DigitalBrain.Signal;
[Signal("files.preview-selected")] internal sealed record FilesPreviewSelected : DigitalBrain.Signal;
[Signal("files.search-query")] internal sealed record FilesSearchQuery(string? Query = null, bool Everywhere = false) : DigitalBrain.Signal;
[Signal("files.filter-query")] internal sealed record FilesFilterQuery(string? Query = null) : DigitalBrain.Signal;
[Signal("files.sort-by")] internal sealed record FilesSortBy(string Column = "name") : DigitalBrain.Signal;
[Signal("files.view-mode")] internal sealed record FilesSetViewMode(string Mode = "list") : DigitalBrain.Signal;
[Signal("files.page-move")] internal sealed record FilesPageMove(int Delta = 40) : DigitalBrain.Signal;
[Signal("files.load-more")] internal sealed record FilesLoadMore : DigitalBrain.Signal;
[Signal("files.mkdir")] internal sealed record FilesCreateFolder(string? Name = null) : DigitalBrain.Signal;
[Signal("files.write")] internal sealed record FilesWriteFile(string? Name = null, string? Content = null) : DigitalBrain.Signal;
[Signal("files.upload")] internal sealed record FilesUploadFile(string? Name = null, string? Content = null, bool IsBase64 = false, bool Overwrite = false) : DigitalBrain.Signal;
[Signal("files.download")] internal sealed record FilesDownloadFile(string? Connection = null, ItemId? ItemId = null, int? Index = null) : DigitalBrain.Signal;
[Signal("files.rename")] internal sealed record FilesRenameItem(string? Name = null) : DigitalBrain.Signal;
[Signal("files.delete")] internal sealed record FilesDeleteItem(string? Connection = null, ItemId? ItemId = null, int? Index = null) : DigitalBrain.Signal;
[Signal("files.clipboard")] internal sealed record FilesClipboardSet(bool Move = false) : DigitalBrain.Signal;
[Signal("files.paste")] internal sealed record FilesPasteClipboard : DigitalBrain.Signal;
[Signal("files.prompt-confirm")] internal sealed record FilesPromptConfirm : DigitalBrain.Signal;
[Signal("files.prompt-cancel")] internal sealed record FilesPromptCancel : DigitalBrain.Signal;
[Signal("files.save-edit")] internal sealed record FilesSaveEdit : DigitalBrain.Signal;
[Signal("files.cancel-op")] internal sealed record FilesCancelOperation(int Index) : DigitalBrain.Signal;
[Signal("files.set-options")] internal sealed record FilesSetOptions(ConflictPolicy Conflict, bool DryRun) : DigitalBrain.Signal;
[Signal("files.toggle-quick-write")] internal sealed record FilesToggleQuickWrite : DigitalBrain.Signal;
[Signal("files.ask-ino")] internal sealed record FilesAskIno : DigitalBrain.Signal;
[Signal("files.back-folder")] internal sealed record FilesBackToFolder : DigitalBrain.Signal;
[Signal("files.back-files")] internal sealed record FilesBackToFiles : DigitalBrain.Signal;
[Signal("files.retry")] internal sealed record FilesRetry : DigitalBrain.Signal;
[Signal("files.open-settings")] internal sealed record FilesOpenSettings : DigitalBrain.Signal;
[Signal("files.open-app")] internal sealed record FilesOpenApp : DigitalBrain.Signal;

// The text of each Files field as the person last typed it; null when nothing was typed (a field then shows what the view decides).
internal sealed record FilesTyped(string? Name = null, string? Content = null, string? Prompt = null, string? Editor = null, string? Search = null, string? Filter = null);

// What a request carries besides its verb: an index, or the text a field or a prompt gave.
internal sealed record FilesWorkspaceInput(
    int? Index = null,
    string? Name = null,
    string? Text = null,
    string? Query = null,
    bool Everywhere = false,
    string? Connection = null,
    ItemId? ItemId = null,
    bool IsBase64 = false,
    bool Overwrite = false);

// An operation this workspace started: its id and label, and what its signals reported (the fraction while it runs, the status once
// done). Done records that its completion was applied (folder refreshed, wire removed).
internal sealed record FilesStartedOperation(string Id, string Label, bool Done = false, double Fraction = 0, string? Status = null, bool Failed = false);

internal sealed record FilesWorkspaceState
{
    public FilesState Files { get; init; } = new();
    public FilesStartedOperation[] Started { get; init; } = [];
    public int PageOffset { get; init; }
    public string? Notice { get; init; }
    // An operation between its plan and its start: on reactivation it is reported, never repeated.
    public string? PendingRequest { get; init; }
    // "mkdir", "rename", or "upload" while the inline prompt asks for input.
    public string? Prompt { get; init; }
    public bool Ready { get; init; }
    public int Width { get; init; } = 1440;
    public bool PreviewOpen { get; init; }
    public bool QuickWriteCollapsed { get; init; }
    public string ViewMode { get; init; } = "list";
    public FilesTyped Typed { get; init; } = new();
    public string[] ExpandedTreeIds { get; init; } = [];
    public string? UploadTicketUrl { get; init; }
}

// The Files app: one screen of the brain (app.files/default). Built on AggregateScreen<FilesWorkspaceState> with ITreeControl and
// IQueryTableControl children and typed [Signal] handlers so rapid navigation never throws StaleActionException.
[Neuron("app.files", State = "files-workspace")]
[DigitalBrain.Access.OwnerSurface]
[Screen("app.files", Title = "Files", Icon = "folder", Category = "Workspace", Dock = 2)]
[Description("Browse, search, create and manage files across connected storages, with safe confirmations.")]
internal sealed partial class FilesWorkspaceScreen : AggregateScreen<FilesWorkspaceState>
{
    private readonly ICapabilityBroker? _broker;
    private readonly IOperations? _operations;
    private readonly ISignalHistory? _history;
    private readonly ILogger<FilesWorkspaceScreen> _logger;
    private readonly IServiceProvider? _services;

    public FilesWorkspaceScreen()
        : this(null, null, null, global::Microsoft.Extensions.Logging.Abstractions.NullLogger<FilesWorkspaceScreen>.Instance, null)
    {
    }

    [ActivatorUtilitiesConstructor]
    public FilesWorkspaceScreen(
        ICapabilityBroker? broker,
        IOperations? operations,
        ISignalHistory? history,
        ILogger<FilesWorkspaceScreen> logger,
        IServiceProvider? services)
    {
        _broker = broker;
        _operations = operations;
        _history = history;
        _logger = logger ?? global::Microsoft.Extensions.Logging.Abstractions.NullLogger<FilesWorkspaceScreen>.Instance;
        _services = services;
    }

    public static AppBundle Bundle => AppBundle.FromScreen<FilesWorkspaceScreen>(
        FilesApp.AppName,
        "4.0.0",
        requires: new(Capabilities: ["storage@1"]));

    internal const string AppPath = "apps/" + FilesApp.AppName;
    internal const string TreeKey = "files-tree";
    internal const string TableKey = "files-table";
    internal const string NameField = "name";
    internal const string ContentField = "content";
    internal const string SearchField = "search";
    internal const string FilterField = "filter";
    internal const string PromptField = "prompt";
    internal const string EditorField = "editor";

    // A preview longer than this is not offered for editing: the view carries the editor's text.
    internal const int MaxEditableText = 32_000;

    // What one field may hold: the largest inline write (FilesPathRules.ValidateInlineTextSize) in characters.
    internal const int MaxTyped = 256 * 1024;

    protected override string Title => "Files";

    private string SafeBrainId => ResolveBrainId() is { } b ? b.Value : "preview";
    private string AppKey => SafeBrainId + "/" + AppPath;

    private FilesApp CreateApp(FilesState? snapshot = null)
    {
        var broker = _broker ?? throw new InvalidOperationException("Storage capability broker is unavailable.");
        var brain = ResolveBrainId() ?? new BrainId(SafeBrainId);
        return new(broker is CapabilityBroker runtime ? runtime.ForApp(AppKey) : broker, brain, snapshot ?? State.Files);
    }

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await FollowChild<ITreeControl, SelectionChanged>(TreeKey);
        await FollowChild<ITreeControl, NodeExpanded>(TreeKey);
        await FollowChild<IQueryTableControl, TableChanged>(TableKey);
        await FollowChild<IQueryTableControl, RowSelected>(TableKey);

        if (!State.Ready)
        {
            if (_broker is not null)
            {
                var app = CreateApp();
                await app.Open(new(), cancellationToken);
                await Show(WithSyncedTreeExpansion(State with { Files = app.Snapshot with { Revision = Math.Max(1, State.Files.Revision + 1) }, Ready = true }));
            }
            else
            {
                await Show(State with { Ready = true });
            }

            return;
        }

        if (State.PendingRequest is not null)
        {
            await Show(State with
            {
                PendingRequest = null,
                Files = State.Files with { Revision = checked(State.Files.Revision + 1) },
                Notice = "An interrupted request was not repeated. Check the folder before retrying.",
            });
        }

        foreach (var operation in State.Started.Where(item => !item.Done))
        {
            await FollowOperation(operation.Id, cancellationToken);
        }
    }

    // ── Legacy String-Verb Compatibility ────────────────────────────────────

    [On]
    [Description("Run a Files verb (open, storage, browse, select, search, preview, up, mkdir, write, rename, delete, copy, move, paste, ...) on the revision the person saw.")]
    public async Task Run(FilesRun request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequireSameBrain();
        await Request(request.Operation, new FilesWorkspaceInput(Index: request.Index, Everywhere: request.Everywhere), request.Revision, enforceRevision: true);
    }

    // ── Clean Typed Signal Handlers (Concurrency-Safe) ──────────────────────

    [On] public Task OpenRoot(FilesOpenRoot _) => ExecuteTypedAsync("open", new());
    [On] public Task OpenStorage(FilesOpenStorage req) => ExecuteTypedAsync("storage", new(Index: req.Index, Connection: req.Connection));
    [On] public Task BrowseFolder(FilesBrowseFolder req) => ExecuteTypedAsync("browse", new(Index: req.Index, Connection: req.Connection, ItemId: req.Folder));
    [On] public Task SelectItem(FilesSelectItem req) => ExecuteTypedAsync("select", new(Index: req.Index, Connection: req.Connection, ItemId: req.ItemId));
    [On] public Task NavigateUp(FilesNavigateUp _) => ExecuteTypedAsync("up", new());
    [On] public Task NavigateBreadcrumb(FilesNavigateBreadcrumb req) => ExecuteTypedAsync("breadcrumb", new(Index: req.Index));
    [On] public Task PreviewSelected(FilesPreviewSelected _) => ExecuteTypedAsync("preview", new());
    [On] public Task SearchQuery(FilesSearchQuery req) => ExecuteTypedAsync("search", new(Query: req.Query, Everywhere: req.Everywhere));
    [On] public Task FilterQuery(FilesFilterQuery req) => ExecuteTypedAsync("filter", new(Query: req.Query));
    [On] public Task SortBy(FilesSortBy req) => ExecuteTypedAsync(SortVerb(req.Column), new());
    [On] public Task SetViewMode(FilesSetViewMode req) => ExecuteTypedAsync(string.Equals(req.Mode, "grid", StringComparison.OrdinalIgnoreCase) ? "view-grid" : "view-list", new());
    [On] public Task PageMove(FilesPageMove req) => ExecuteTypedAsync(req.Delta < 0 ? "previous" : "next", new());
    [On] public Task LoadMore(FilesLoadMore _) => ExecuteTypedAsync("more", new());
    [On] public Task CreateFolder(FilesCreateFolder req) => ExecuteTypedAsync("mkdir", new(Name: req.Name));
    [On] public Task WriteFile(FilesWriteFile req) => ExecuteTypedAsync("write", new(Name: req.Name, Text: req.Content));
    [On] public Task UploadFile(FilesUploadFile req) => ExecuteTypedAsync("upload", new(Name: req.Name, Text: req.Content, IsBase64: req.IsBase64, Overwrite: req.Overwrite));
    [On] public Task DownloadFile(FilesDownloadFile req) => ExecuteTypedAsync("download", new(Index: req.Index, Connection: req.Connection, ItemId: req.ItemId));
    [On] public Task RenameItem(FilesRenameItem req) => ExecuteTypedAsync("rename", new(Name: req.Name));
    [On] public Task DeleteItem(FilesDeleteItem req) => ExecuteTypedAsync("delete", new(Index: req.Index, Connection: req.Connection, ItemId: req.ItemId));
    [On] public Task ClipboardSet(FilesClipboardSet req) => ExecuteTypedAsync(req.Move ? "move" : "copy", new());
    [On] public Task PasteClipboard(FilesPasteClipboard _) => ExecuteTypedAsync("paste", new());
    [On] public Task PromptConfirm(FilesPromptConfirm _) => ExecuteTypedAsync("prompt-confirm", new());
    [On] public Task PromptCancel(FilesPromptCancel _) => ExecuteTypedAsync("prompt-cancel", new());
    [On] public Task SaveEdit(FilesSaveEdit _) => ExecuteTypedAsync("save-edit", new());
    [On] public Task CancelOperation(FilesCancelOperation req) => ExecuteTypedAsync("cancel", new(Index: req.Index));
    [On] public Task SetOptions(FilesSetOptions req) => ExecuteOptionsAsync(req.Conflict, req.DryRun);
    [On] public Task ToggleQuickWrite(FilesToggleQuickWrite _) => ExecuteTypedAsync("toggle-quick-write", new());
    [On] public Task AskIno(FilesAskIno _) => ExecuteTypedAsync("ask-ino", new());
    [On] public Task BackToFolder(FilesBackToFolder _) => ExecuteTypedAsync("back-folder", new());
    [On] public Task BackToFiles(FilesBackToFiles _) => ExecuteTypedAsync("back-files", new());
    [On] public Task Retry(FilesRetry _) => ExecuteTypedAsync("retry", new());
    [On] public Task OpenSettings(FilesOpenSettings _) => ExecuteTypedAsync("open-settings", new());
    [On] public Task OpenApp(FilesOpenApp _) => ExecuteTypedAsync("open-app", new());

    // ── Child Control Reactions (ITreeControl + IQueryTableControl) ──────────

    [On]
    public async Task OnTreeSelectionChanged(SelectionChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        if (SignalChild != TreeKey) { return; }
        RequireSameBrain();

        if (TryParseStorageNodeId(changed.Id, out var storageConnection))
        {
            await ExecuteTypedAsync("storage", new(Connection: storageConnection));
            return;
        }

        if (TryParseItemNodeId(changed.Id, out var connection, out var itemId))
        {
            var match = State.Files.Items.FirstOrDefault(e => e.Connection == connection && e.Item.Id == itemId)
                ?? State.Files.Breadcrumbs.FirstOrDefault(e => e.Connection == connection && e.Item.Id == itemId);
            if (match is { Item.Kind: ItemKind.Folder } || State.Files.Breadcrumbs.Any(b => b.Connection == connection && b.Item.Id == itemId))
            {
                await ExecuteTypedAsync("browse", new(Connection: connection, ItemId: itemId));
            }
            else
            {
                await ExecuteTypedAsync("select", new(Connection: connection, ItemId: itemId));
            }
        }
    }

    [On]
    public Task OnTreeNodeExpanded(NodeExpanded expanded)
    {
        ArgumentNullException.ThrowIfNull(expanded);
        if (SignalChild != TreeKey) { return Task.CompletedTask; }
        var current = State.ExpandedTreeIds;
        var next = expanded.IsExpanded
            ? (current.Contains(expanded.Id, StringComparer.Ordinal) ? current : [.. current, expanded.Id])
            : [.. current.Where(id => !string.Equals(id, expanded.Id, StringComparison.Ordinal))];
        return Show(State with { ExpandedTreeIds = next });
    }

    [On]
    public async Task OnTableRowSelected(RowSelected selected)
    {
        ArgumentNullException.ThrowIfNull(selected);
        if (SignalChild != TableKey) { return; }
        RequireSameBrain();

        if (!TryParseItemNodeId(selected.RowId, out var connection, out var itemId))
        {
            return;
        }

        var match = State.Files.Items.FirstOrDefault(e => e.Connection == connection && e.Item.Id == itemId);
        if (match is { Item.Kind: ItemKind.Folder })
        {
            await ExecuteTypedAsync("browse", new(Connection: connection, ItemId: itemId));
        }
        else
        {
            await ExecuteTypedAsync("select", new(Connection: connection, ItemId: itemId));
        }
    }

    [On]
    public Task OnTableChanged(TableChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        if (SignalChild != TableKey) { return Task.CompletedTask; }
        RequireSameBrain();

        var app = CreateApp();
        app.Filter(changed.Filter);
        if (!string.IsNullOrWhiteSpace(changed.SortBy))
        {
            var col = changed.SortBy is "size" or "modified" or "name" ? changed.SortBy : "name";
            var files = app.Snapshot with { Sort = col, SortDescending = changed.Descending };
            return Show(State with { Files = files with { Revision = checked(State.Files.Revision + 1) } });
        }

        return Show(State with { Files = app.Snapshot with { Revision = checked(State.Files.Revision + 1) } });
    }

    private Task ExecuteTypedAsync(string operation, FilesWorkspaceInput input)
    {
        RequireSameBrain();
        return Request(operation, input, State.Files.Revision, enforceRevision: false);
    }

    private Task ExecuteOptionsAsync(ConflictPolicy conflict, bool dryRun)
    {
        RequireSameBrain();
        var app = CreateApp();
        app.Options(conflict, dryRun);
        return Show(State with { Files = app.Snapshot with { Revision = checked(State.Files.Revision + 1) }, Notice = null });
    }

    private static string SortVerb(string? column) => (column ?? "name").Trim().ToLowerInvariant() switch
    {
        "size" => "sort-size",
        "modified" => "sort-modified",
        _ => "sort-name",
    };

    private async Task Request(string operation, FilesWorkspaceInput input, long expectedRevision, bool enforceRevision, CancellationToken ct = default)
    {
        if (enforceRevision && expectedRevision != State.Files.Revision && operation is not "ask-ino")
        {
            throw new StaleActionException("Files changed. Read the current view before acting.");
        }

        ct.ThrowIfCancellationRequested();
        var app = CreateApp();
        // A drawn revision advances atomically on every state transition.
        var next = State with { Files = State.Files with { Revision = checked(State.Files.Revision + 1) }, Notice = null };
        try
        {
            next = await Apply(operation, input, next, app, ct);
        }
        // A refused request ends what it started: nothing is pending and no prompt stays open.
        catch (StorageException error) { next = next with { PendingRequest = null, Prompt = null, Notice = "Storage: " + error.Code }; }
        catch (ArgumentException error) { next = next with { PendingRequest = null, Prompt = null, Notice = error.Message }; }
        catch (InvalidOperationException error) { next = next with { PendingRequest = null, Prompt = null, Notice = error.Message }; }

        await Show(WithSyncedTreeExpansion(next));
    }

    private async Task<FilesWorkspaceState> Apply(string operation, FilesWorkspaceInput input, FilesWorkspaceState next, FilesApp app, CancellationToken ct)
    {
        var revision = next.Files.Revision;
        FilesWorkspaceState Stored(bool resetPage = false) => next with
        {
            Files = app.Snapshot with { Revision = revision },
            PageOffset = resetPage ? 0 : next.PageOffset,
            UploadTicketUrl = ComputeUploadTicketUrl(app.Snapshot, next.Typed.Name),
        };

        switch (operation)
        {
            case "open": await app.Open(new(), ct); return Stored(resetPage: true);
            case "storage":
                var storage = ResolveStorage(next.Files.Storages, input);
                if (storage.Error is not null) { app.ShowUnavailable(storage.Connection); }
                else { await app.Browse(new(storage.Connection), ct); }
                return Stored(resetPage: true);
            case "browse":
                var browseTarget = ResolveBrowseTarget(next.Files, input);
                await app.Browse(browseTarget, ct);
                return Stored(resetPage: true);
            case "breadcrumb":
                var parent = At(next.Files.Breadcrumbs, input.Index);
                await app.Browse(new(parent.Connection, parent.Item.Id), ct);
                return Stored(resetPage: true);
            case "select":
                var selectTarget = ResolveItem(next.Files, input);
                await app.Select(new(selectTarget), ct);
                var selected = Stored() with { PreviewOpen = next.PreviewOpen || next.Width <= 390 };
                // A newly selected file opens in the editor as it is stored.
                return selected with { Typed = selected.Typed with { Editor = null } };
            case "preview": await app.Preview(new(), ct); return Stored(resetPage: true);
            case "up":
                if (next.Files.Breadcrumbs.Length > 1)
                {
                    var up = next.Files.Breadcrumbs[^2]; await app.Browse(new(up.Connection, up.Item.Id), ct);
                }
                else if (next.Files.Connection is { } connection) { await app.Browse(new(connection), ct); }
                else { await app.Open(new(), ct); }
                return Stored(resetPage: true);
            case "search":
                await app.Search(new(input.Query ?? next.Typed.Search ?? "", input.Everywhere), ct);
                return Stored(resetPage: true);
            case "more":
                var offset = next.Files.Items.Length;
                await app.More(new(), ct);
                return Stored() with { PageOffset = app.Snapshot.Items.Length > offset ? offset : next.PageOffset };
            case "previous": return next with { PageOffset = Math.Max(0, next.PageOffset - 40) };
            case "next": return next with { PageOffset = Math.Min(Math.Max(0, next.Files.Items.Length - 1) / 40 * 40, next.PageOffset + 40) };
            case "copy": app.Copy(move: false); return Stored() with { QuickWriteCollapsed = false };
            case "move": app.Copy(move: true); return Stored() with { QuickWriteCollapsed = false };
            case "toggle-quick-write": return next with { QuickWriteCollapsed = !next.QuickWriteCollapsed };
            case "ask-ino":
                var prompt = app.AskIno();
                await HandToIno(app.Snapshot, prompt);
                return Stored();
            case "fail": app.Options(ConflictPolicy.Fail, next.Files.DryRun); return Stored();
            case "keep-both": app.Options(ConflictPolicy.Rename, next.Files.DryRun); return Stored();
            case "replace": app.Options(ConflictPolicy.Overwrite, next.Files.DryRun); return Stored();
            case "dry-run": app.Options(next.Files.Conflict, !next.Files.DryRun); return Stored();
            case "prompt-confirm":
                var pending = next.Prompt ?? throw new InvalidOperationException("Nothing is waiting for a name.");
                var given = (next.Typed.Prompt ?? "").Trim();
                next = next with { Prompt = null };
                if (given.Length == 0) { return next with { Notice = "A name is required." }; }
                return pending == "upload"
                    ? await UploadToVfsAsync(input with { Name = given, Text = next.Typed.Content ?? "" }, next, ct)
                    : await Start(pending, input with { Name = given }, next, app, ct);
            case "prompt-cancel": return next with { Prompt = null };
            case "save-edit":
                var edited = next.Files.Selected ?? throw new InvalidOperationException("Select a file to save.");
                var content = next.Typed.Editor;
                if (content is null || string.Equals(content, next.Files.Preview, StringComparison.Ordinal)) { return next with { Notice = "Nothing changed." }; }
                return await Start("write", input with { Name = edited.Item.Name, Text = content }, next, app, ct, replace: true);
            case "delete":
                if (input.ItemId is not null || input.Index is not null)
                {
                    var target = ResolveItem(next.Files, input);
                    await app.Select(new(target), ct);
                    next = Stored();
                }
                return await Start("delete", input, next, app, ct);
            case "mkdir" or "write" or "rename" or "paste":
                return await Start(operation, input, next, app, ct);
            case "cancel":
                var cancelling = At(next.Started, input.Index);
                if (!cancelling.Done && _operations is not null) { await _operations.Cancel(new(cancelling.Id), ct); }
                return next;
            case "filter": app.Filter(input.Query ?? next.Typed.Filter ?? ""); return Stored();
            case "clear-filter": app.Filter(""); return Stored();
            case "sort-name": app.SortBy("name"); return Stored();
            case "sort-size": app.SortBy("size"); return Stored();
            case "sort-modified": app.SortBy("modified"); return Stored();
            case "view-list": return next with { ViewMode = "list" };
            case "view-grid": return next with { ViewMode = "grid" };
            case "back-folder": await app.BackToFolder(ct); return Stored(resetPage: true);
            case "back-files": return next with { PreviewOpen = false };
            case "retry":
                if (next.Files.Searching && next.Files.Search is { } again) { await app.Search(new(again, Everywhere: true), ct); }
                else if (next.Files.Connection is { } current) { await app.Browse(new(current, next.Files.Folder), ct); }
                else { await app.Open(new(), ct); }
                return Stored(resetPage: true);
            case "open-settings":
                if (_services is not null)
                {
                    await FilesHost.EnsureDefaultLocalRootsAsync(_services, SafeBrainId);
                }
                await app.Open(new(), ct);
                if (app.Snapshot.Storages.FirstOrDefault(s => s.Error is null) is { } healthyStorage)
                {
                    await app.Browse(new(healthyStorage.Connection), ct);
                }
                return Stored(resetPage: true);
            case "download":
                return await PrepareDownloadAsync(input, next, app, ct);
            case "upload":
                return await UploadToVfsAsync(input, next, ct);
            case "open-app":
                return next with
                {
                    Notice = next.Files.PreviewApp is { } appName
                        ? $"Smart App '{appName}' source folder selected."
                        : "Select a Smart App folder to open.",
                };
            default: throw new ArgumentException("Unknown Files action.", nameof(operation));
        }
    }

    private async Task<FilesWorkspaceState> UploadToVfsAsync(FilesWorkspaceInput input, FilesWorkspaceState next, CancellationToken ct)
    {
        var folderItem = next.Files.Breadcrumbs.LastOrDefault()?.Item;
        if (folderItem is null || !folderItem.Flags.HasFlag(ItemFlags.Write))
        {
            throw new InvalidOperationException("Open a writable folder before uploading.");
        }

        var name = (input.Name ?? next.Typed.Name ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            var ticket = ComputeUploadTicketUrl(next.Files, null);
            return next with
            {
                Prompt = "upload",
                UploadTicketUrl = ticket,
                Typed = next.Typed with { Prompt = null },
                Notice = ticket is not null ? $"Enter a filename to upload, or post via upload ticket ({ticket})." : "Enter a filename to upload.",
            };
        }

        var nameRule = FilesPathRules.ValidateSingleSegmentName(name);
        if (nameRule.Broken) { throw new ArgumentException(nameRule.Message); }
        SafeRelativePath.TryParse(name, out var safeName);
        name = safeName.Value;

        var rawText = input.Text ?? next.Typed.Content ?? "";
        byte[] bytes;
        if (input.IsBase64)
        {
            bytes = Convert.FromBase64String(rawText);
            if (bytes.Length > FilesPathRules.MaxInlineTextBytes)
            {
                throw new InvalidOperationException("Uploaded inline payload is limited to 256 KiB.");
            }
        }
        else
        {
            var sizeRule = FilesPathRules.ValidateInlineTextSize(rawText);
            if (sizeRule.Broken) { throw new InvalidOperationException(sizeRule.Message); }
            bytes = Encoding.UTF8.GetBytes(rawText);
        }

        var plan = WritePlan.WriteFile(folderItem.Id, name, bytes, input.Overwrite ? ConflictPolicy.Overwrite : next.Files.Conflict);
        plan = plan with { DryRun = next.Files.DryRun };
        await Show(next with { PendingRequest = "upload" });
        var started = await (_operations ?? throw new InvalidOperationException("Operations service unavailable.")).Start(plan, ct);
        next = State with
        {
            PendingRequest = null,
            UploadTicketUrl = ComputeUploadTicketUrl(next.Files, name),
            Started = [.. State.Started.Where(item => !item.Done).Concat(State.Started.Where(item => item.Done).TakeLast(23)), new(started.Id.Value, $"Upload {name}")],
            Notice = $"Uploading '{name}' ({bytes.Length.ToString(CultureInfo.InvariantCulture)} bytes) to VFS.",
        };
        await Show(next);
        await FollowOperation(started.Id.Value, ct);
        return State;
    }

    private async Task<FilesWorkspaceState> PrepareDownloadAsync(FilesWorkspaceInput input, FilesWorkspaceState next, FilesApp app, CancellationToken ct)
    {
        FilesItem? target;
        if (input.ItemId is not null || input.Index is not null)
        {
            target = ResolveItem(next.Files, input);
            await app.Select(new(target), ct);
            next = next with { Files = app.Snapshot with { Revision = next.Files.Revision } };
        }
        else
        {
            target = next.Files.Selected;
        }

        if (target is null || target.Item.Kind != ItemKind.File)
        {
            return next with { Notice = "Select a file to download." };
        }

        if (!target.Item.Flags.HasFlag(ItemFlags.Read))
        {
            throw new Denied(target.Item.Id);
        }

        var broker = _broker ?? throw new InvalidOperationException("Storage capability broker is unavailable.");
        var brain = ResolveBrainId() ?? new BrainId(SafeBrainId);
        var storage = (await broker.ResolveAll<IStorage>(brain, ct)).FirstOrDefault(s => s.ConnectionKey == target.Connection)?.Capability
            ?? throw new Unavailable(target.Item.Id);

        var content = await storage.Read(target.Item.Id, new ByteRange(0, FilesPathRules.MaxInlineTextBytes), ct);
        var url = next.Files.DownloadUrl ?? StorageContentEndpoints.ContentPath(SafeBrainId, target.Connection, target.Item.Id.Value);
        return next with
        {
            Files = next.Files with { DownloadUrl = url },
            Notice = $"Download ready for '{target.Item.Name}' ({content.Bytes.Length.ToString(CultureInfo.InvariantCulture)} of {(content.TotalLength ?? content.Bytes.Length).ToString(CultureInfo.InvariantCulture)} bytes): {url}",
        };
    }

    // A write the operations gate runs: a name is asked first for a new folder or a rename that has none; the plan is recorded as
    // pending before it starts, so a reactivation in between reports it instead of repeating it. An edit saved over its own file
    // replaces it (the gate asks the person when its policy says so).
    private async Task<FilesWorkspaceState> Start(string operation, FilesWorkspaceInput input, FilesWorkspaceState next, FilesApp app, CancellationToken ct, bool replace = false)
    {
        if (next.Started.Count(item => !item.Done) >= 8) { throw new InvalidOperationException("Wait for a running operation before starting another."); }
        var name = input.Name ?? next.Typed.Name ?? "";
        if (operation is "mkdir" or "rename" && string.IsNullOrWhiteSpace(name))
        {
            // The prompt starts with the selected item's name for a rename, empty for a new folder.
            return next with { Prompt = operation, Typed = next.Typed with { Prompt = operation == "rename" ? next.Files.Selected?.Item.Name : null } };
        }
        if (operation is "mkdir" or "write" or "rename")
        {
            var nameRule = FilesPathRules.ValidateSingleSegmentName(name);
            if (nameRule.Broken) { throw new ArgumentException(nameRule.Message); }
            SafeRelativePath.TryParse(name, out var safeName);
            name = safeName.Value;
        }
        var text = operation == "write" ? input.Text ?? next.Typed.Content ?? "" : "";
        var sizeRule = FilesPathRules.ValidateInlineTextSize(text);
        if (sizeRule.Broken) { throw new InvalidOperationException(sizeRule.Message); }
        var plan = app.Plan(operation, name, text);
        if (replace) { plan = plan with { Conflict = ConflictPolicy.Overwrite }; }
        await Show(next with { PendingRequest = operation });
        var started = await (_operations ?? throw new InvalidOperationException("Operations service unavailable.")).Start(plan, ct);
        var label = plan.DryRun ? "Dry run" : operation == "delete" ? "Move to trash" : operation;
        next = State with
        {
            PendingRequest = null,
            Started = [.. State.Started.Where(item => !item.Done).Concat(State.Started.Where(item => item.Done).TakeLast(23)), new(started.Id.Value, label)],
        };
        await Show(next);
        await FollowOperation(started.Id.Value, ct);
        return State;
    }

    [On]
    [Description("Keep what the person typed into a Files field (name, content, prompt, editor, search, filter); search and filter run as they change.")]
    public async Task Type(FilesType typed)
    {
        ArgumentNullException.ThrowIfNull(typed);
        RequireSameBrain();
        var value = typed.Value ?? "";
        if (value.Length > MaxTyped) { throw new ArgumentException("A Files field holds at most 262144 characters.", nameof(typed)); }
        var kept = State.Typed;
        switch (typed.Field)
        {
            case NameField: await Show(State with { Typed = kept with { Name = value } }); return;
            case ContentField: await Show(State with { Typed = kept with { Content = value } }); return;
            case PromptField: await Show(State with { Typed = kept with { Prompt = value } }); return;
            case EditorField: await Show(State with { Typed = kept with { Editor = value } }); return;
            case FilterField:
                await Show(State with { Typed = kept with { Filter = value } });
                if (!string.Equals(State.Files.Filter, value, StringComparison.Ordinal)) { await ExecuteTypedAsync("filter", new(Query: value)); }
                return;
            case SearchField:
                await Show(State with { Typed = kept with { Search = value } });
                if (!string.IsNullOrWhiteSpace(value) && !(State.Files.Searching && string.Equals(State.Files.Search, value, StringComparison.Ordinal)))
                { await ExecuteTypedAsync("search", new(Query: value, Everywhere: true)); }
                return;
            default: throw new ArgumentException("Unknown Files field.", nameof(typed));
        }
    }

    [On]
    public async Task On(OperationProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        if (!State.Started.Any(item => item.Id == progress.Operation.Value && !item.Done)) { return; }
        var fraction = Math.Clamp(progress.Fraction, 0, 1);
        await Show(State with
        {
            Started = [.. State.Started.Select(item => item.Id == progress.Operation.Value ? item with { Fraction = fraction } : item)],
        });
    }

    [On]
    public async Task On(OperationDone done)
    {
        ArgumentNullException.ThrowIfNull(done);
        if (!State.Started.Any(item => item.Id == done.Operation.Value && !item.Done)) { return; }
        var next = State with
        {
            Files = State.Files with { Revision = checked(State.Files.Revision + 1) },
            Started = [.. State.Started.Select(item => item.Id == done.Operation.Value
                ? item with { Done = true, Fraction = 1, Status = StatusOf(item, done.Result), Failed = done.Result is OperationResult.Failed }
                : item)],
        };
        if (next.Files.Connection is { } connection && _broker is not null)
        {
            try
            {
                var app = CreateApp(next.Files);
                await app.Browse(new(connection, next.Files.Folder));
                next = next with { Files = app.Snapshot with { Revision = next.Files.Revision }, PageOffset = 0 };
            }
            catch (StorageException error) { next = next with { Notice = "Storage: " + error.Code }; }
        }
        await Show(WithSyncedTreeExpansion(next));
        await Context.Wires.Remove(new NeuronId(Id.Brain, "runtime.operation", done.Operation.Value));
    }

    internal static string StatusOf(FilesStartedOperation operation, OperationResult result) => result switch
    {
        OperationResult.Succeeded => operation.Label == "Move to trash" ? "Moved to trash" : "Completed",
        OperationResult.Cancelled => "Cancelled",
        OperationResult.Planned => "Dry run complete. No files changed.",
        OperationResult.Failed failed => "Failed: " + failed.Code,
        _ => "Finished",
    };

    // The selected file's text when the person may edit it here: a text preview in a writable folder that a field can hold.
    internal static string? Editable(FilesState files)
        => files.Selected is { Item.Kind: ItemKind.File } selected
            && FilesApp.IsText(selected.Item.Name)
            && files.Breadcrumbs.LastOrDefault()?.Item.Flags.HasFlag(ItemFlags.Write) == true
            && files.Preview is { } text
            && !string.Equals(text, FilesCopy.PreviewUnavailable, StringComparison.Ordinal)
            && text.Length <= MaxEditableText
            && files.PreviewNote is null
                ? text
                : null;

    // Ino gets the prompt as a request; Files does not wait for it and keeps the prompt on screen either way.
    private async Task HandToIno(FilesState files, string prompt)
    {
        var preview = files.Preview;
        var enriched = !string.IsNullOrWhiteSpace(preview) && !string.Equals(preview, FilesCopy.PreviewUnavailable, StringComparison.Ordinal)
            ? $"{prompt}\n\n[File Preview]\n{(preview.Length <= 1200 ? preview : preview[..1200])}"
            : prompt;
        try
        {
            await Get<IApp>(PlainNeuronContracts.IdOf(typeof(IApp), IntoChat.OS.Host.Primitives.AppRef.Of(Id.Brain, ShippedApps.Ino).Key)).Request("send", enriched);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "The Ino handoff was not delivered.");
        }
    }

    private async Task FollowOperation(string operation, CancellationToken ct = default)
    {
        if (_operations is null || _history is null) { return; }
        var source = new NeuronId(Id.Brain, "runtime.operation", operation);
        // Ensure starts a fresh cursor at the tail. Read durable history after subscribing so a fast completion cannot fall
        // between Start and Watch; a later delivery is harmless because a completed operation is applied once.
        await Context.Wires.Ensure(source, typeof(OperationProgress), typeof(OperationDone));
        await _operations.Reconcile(new(operation), ct);
        long since = 0;
        OperationProgress? latest = null;
        while (true)
        {
            var page = await _history.Read(source, since, 128, ct);
            foreach (var entry in page.Signals)
            {
                if (entry.Signal is OperationDone done && done.Operation.Value == operation) { await On(done); return; }
                if (entry.Signal is OperationProgress progress && progress.Operation.Value == operation) { latest = progress; }
                since = entry.Sequence;
            }
            if (page.Signals.Count == 0 || since >= page.Last) { break; }
        }
        if (latest is not null) { await On(latest); }
    }

    private string? ComputeUploadTicketUrl(FilesState files, string? fileName)
    {
        if (files.Connection is not { Length: > 0 } conn || files.Folder is not { } folder)
        {
            return null;
        }

        var safeName = string.IsNullOrWhiteSpace(fileName) ? "upload.txt" : fileName.Trim();
        return "/brains/" + Uri.EscapeDataString(SafeBrainId)
            + "/storage/" + StorageContentEndpoints.Segment(conn)
            + "/items/" + StorageContentEndpoints.Escape(folder.Value)
            + "/upload-ticket?name=" + Uri.EscapeDataString(safeName);
    }

    private static FilesStorage ResolveStorage(FilesStorage[] storages, FilesWorkspaceInput input)
    {
        if (!string.IsNullOrWhiteSpace(input.Connection)
            && storages.FirstOrDefault(s => string.Equals(s.Connection, input.Connection, StringComparison.Ordinal)) is { } byConn)
        {
            return byConn;
        }

        return At(storages, input.Index);
    }

    private static FilesLocation ResolveBrowseTarget(FilesState files, FilesWorkspaceInput input)
    {
        if (!string.IsNullOrWhiteSpace(input.Connection))
        {
            return new(input.Connection, input.ItemId);
        }

        var item = At(files.Items, input.Index);
        return new(item.Connection, item.Item.Id);
    }

    private static FilesItem ResolveItem(FilesState files, FilesWorkspaceInput input)
    {
        if (!string.IsNullOrWhiteSpace(input.Connection) && input.ItemId is { } id
            && files.Items.FirstOrDefault(e => e.Connection == input.Connection && e.Item.Id == id) is { } matched)
        {
            return matched;
        }

        if (!string.IsNullOrWhiteSpace(input.Connection) && input.ItemId is { } directId)
        {
            return new FilesItem(input.Connection, new Item(directId, directId.Value, ItemKind.File, null, null, ItemFlags.Read));
        }

        return At(files.Items, input.Index);
    }

    internal static string StorageNodeId(string connection) => "storage:" + connection;

    internal static string ItemNodeId(string connection, ItemId itemId)
        => $"item:{Uri.EscapeDataString(connection)}:{Uri.EscapeDataString(itemId.Value)}";

    private static bool TryParseStorageNodeId(string id, out string connection)
    {
        const string prefix = "storage:";
        if (!string.IsNullOrEmpty(id) && id.StartsWith(prefix, StringComparison.Ordinal) && id.Length > prefix.Length)
        {
            connection = id[prefix.Length..];
            return true;
        }

        connection = string.Empty;
        return false;
    }

    private static bool TryParseItemNodeId(string id, out string connection, out ItemId itemId)
    {
        connection = string.Empty;
        itemId = default;
        const string prefix = "item:";
        if (string.IsNullOrEmpty(id) || !id.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var rest = id[prefix.Length..];
        var sep = rest.IndexOf(':', StringComparison.Ordinal);
        if (sep <= 0 || sep >= rest.Length - 1)
        {
            return false;
        }

        connection = Uri.UnescapeDataString(rest[..sep]);
        itemId = new ItemId(Uri.UnescapeDataString(rest[(sep + 1)..]));
        return connection.Length > 0 && itemId.Value.Length > 0;
    }

    private static FilesWorkspaceState WithSyncedTreeExpansion(FilesWorkspaceState state)
    {
        var expanded = new HashSet<string>(state.ExpandedTreeIds, StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(state.Files.Connection))
        {
            expanded.Add(StorageNodeId(state.Files.Connection));
        }

        foreach (var crumb in state.Files.Breadcrumbs)
        {
            expanded.Add(ItemNodeId(crumb.Connection, crumb.Item.Id));
        }

        return state with { ExpandedTreeIds = [.. expanded] };
    }

    private static T At<T>(T[] items, int? index) => index is >= 0 && index < items.Length ? items[index.Value] : throw new StaleActionException("This item is no longer available.");
}
