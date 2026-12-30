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
        => FilesViewBuilder.Build(
            s,
            new FilesRenderContext(
                _entries,
                _localRoots,
                _shaCache,
                _history.Count > 0,
                _creatingFolder,
                _newFolderName,
                _pickerKind,
                _pickerCallerAppId,
                _pickerFileName,
                _pickerExtensions,
                _pickerShowAllFiles,
                BuildPickerSaveTarget(s)));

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

    private (IStorageMounts? StorageMounts, ILocalDiskStorage? LocalDisk) ResolveStorageDependencies()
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

        return (storageMounts, localDisk);
    }

    private async Task EnsureSelectedSha256Async(
        string? entryId,
        IStorageMounts? storageMounts,
        ILocalDiskStorage? localDisk,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(entryId)) { return; }

        var index = Array.FindIndex(_entries, e => string.Equals(e.Id, entryId, StringComparison.OrdinalIgnoreCase));
        if (index < 0) { return; }

        var entry = _entries[index];
        if (entry.IsFolder) { return; }

        if (_shaCache.TryGetValue(entry.Id, out var cached) && !string.IsNullOrWhiteSpace(cached))
        {
            if (string.IsNullOrWhiteSpace(entry.FullSha256))
            {
                _entries[index] = entry with
                {
                    FullSha256 = cached,
                    Sha256Short = FilesCatalogBuilder.FormatShortSha256(cached),
                };
            }

            return;
        }

        if (!string.IsNullOrWhiteSpace(entry.FullSha256))
        {
            _shaCache[entry.Id] = entry.FullSha256;
            return;
        }

        var sha = await FilesCatalogBuilder.ComputeSha256Async(Id.Brain, storageMounts, localDisk, entry, ct);
        if (!string.IsNullOrWhiteSpace(sha))
        {
            _shaCache[entry.Id] = sha;
            _entries[index] = entry with
            {
                FullSha256 = sha,
                Sha256Short = FilesCatalogBuilder.FormatShortSha256(sha),
            };
        }
    }

    private async Task BrowseCurrentAsync(
        string mountId,
        string folderPath,
        bool persistNavigation,
        CancellationToken ct,
        Func<FilesScreenState, FilesScreenState>? transformState = null,
        bool forcePersist = false)
    {
        var (storageMounts, localDisk) = ResolveStorageDependencies();
        var result = await FilesCatalogBuilder.BrowseDirectoryAsync(Id.Brain, storageMounts, localDisk, mountId, folderPath, ct);
        _entries = result.Entries;
        _localRoots = result.LocalRoots;

        var navigationChanged = !string.Equals(result.ResolvedMountId, State.ActiveMountId, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(result.ResolvedFolderPath, State.CurrentPath, StringComparison.Ordinal);
        var next = State with
        {
            ActiveMountId = result.ResolvedMountId,
            CurrentPath = result.ResolvedFolderPath,
            Entries = null,
            LeasedFolders = null,
        };
        if (transformState is not null)
        {
            next = transformState(next);
        }

        var activeExtFilter = _pickerKind is "select" or "save" && !_pickerShowAllFiles ? _pickerExtensions : null;
        var visible = FilesCatalogBuilder.FilterEntries(_entries, next.ActiveMountId, next.SourceFilter, next.TypeFilter, next.SearchQuery, activeExtFilter);
        var selected = next.SelectedFileId;
        if (string.IsNullOrWhiteSpace(selected) || !visible.Any(e => string.Equals(e.Id, selected, StringComparison.OrdinalIgnoreCase)))
        {
            selected = visible.FirstOrDefault(static e => !e.IsFolder)?.Id
                ?? visible.FirstOrDefault()?.Id
                ?? _entries.FirstOrDefault(static e => !e.IsFolder)?.Id
                ?? _entries.FirstOrDefault()?.Id;
        }

        next = next with { SelectedFileId = selected };

        if (_pickerKind is null)
        {
            await EnsureSelectedSha256Async(selected, storageMounts, localDisk, ct);
        }

        if (forcePersist || (persistNavigation && navigationChanged))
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
        var query = msg.Query?.Trim() ?? State.SearchQuery;
        await BrowseCurrentAsync(
            mount,
            string.Empty,
            persistNavigation: false,
            CancellationToken.None,
            transformState: s => s with { SearchQuery = query, ViewMode = mode },
            forcePersist: true);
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
            await BrowseCurrentAsync(
                "local",
                folder,
                persistNavigation: true,
                CancellationToken.None,
                transformState: static s => s with { SourceFilter = "local" });
            return;
        }

        var mountId = raw.ToLowerInvariant();
        var nextSource = mountId == "all" ? "all" : mountId;
        await BrowseCurrentAsync(
            mountId,
            string.Empty,
            persistNavigation: true,
            CancellationToken.None,
            transformState: s => s with { SourceFilter = nextSource });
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

        if (entry is not null && !entry.IsFolder)
        {
            var (storageMounts, localDisk) = ResolveStorageDependencies();
            await EnsureSelectedSha256Async(entry.Id, storageMounts, localDisk, CancellationToken.None);
        }

        await ShowEphemeral(State with { SelectedFileId = msg.Id, ContextMenuFileId = null });
    }

    [On]
    public async Task On(FilesOpenContextMenu msg)
    {
        var (storageMounts, localDisk) = ResolveStorageDependencies();
        await EnsureSelectedSha256Async(msg.Id, storageMounts, localDisk, CancellationToken.None);
        await ShowEphemeral(State with { SelectedFileId = msg.Id, ContextMenuFileId = msg.Id });
    }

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
}
