using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Contracts;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Operations;
using DigitalBrain.Runtime.Orleans.Capabilities;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Apps;

[GenerateSerializer, Alias("files.tracked-operation")]
internal sealed record FilesTrackedOperation(
    [property: Id(0)] string Id,
    [property: Id(1)] string Label,
    [property: Id(2)] double Fraction,
    [property: Id(3)] bool Done,
    [property: Id(4)] bool Failed,
    [property: Id(5)] string? Status,
    [property: Id(6)] string Connection,
    [property: Id(7)] string? FolderId,
    [property: Id(8)] string? ItemId,
    [property: Id(9)] string Action)
{
    public OperationStatusDto ToDto() => new(Id, Label, Fraction, Done, Failed, Status);
}

[GenerateSerializer, Alias("files.browser-state")]
internal sealed record FilesBrowserState
{
    [Id(0)]
    public FilesTrackedOperation[] Operations { get; init; } = [];
}

[Neuron(FilesBrowserDefaults.TypeName, State = "files-browser")]
[OwnerSurface]
internal sealed class FilesBrowserNeuron : Neuron<FilesBrowserState>, IFilesBrowser
{
    private const int MaxActiveOperations = 8;
    private const int KeptCompletedOperations = 24;

    private readonly ICapabilityBroker? _broker;
    private readonly IOperations? _operations;
    private readonly ISignalHistory? _history;

    public FilesBrowserNeuron() : this(null, null, null) { }

    [ActivatorUtilitiesConstructor]
    public FilesBrowserNeuron(ICapabilityBroker? broker = null, IOperations? operations = null, ISignalHistory? history = null)
    {
        _broker = broker;
        _operations = operations;
        _history = history;
    }

    public static AppBundle Bundle { get; } = new(
        Name: FilesBrowserDefaults.AppName,
        Version: "5.0.0",
        Manifest: new AppManifest(
            "Files",
            "Browse, search, create and manage files across connected storages, with safe confirmations.",
            [], [], [],
            Requires: new AppRequirements(Capabilities: ["storage@1"]),
            Icon: "folder",
            Category: "Workspace",
            Dock: 2),
        Spec: string.Empty,
        Files: new Dictionary<string, string>(StringComparer.Ordinal),
        CompiledType: typeof(FilesBrowserNeuron).AssemblyQualifiedName);

    private string AppKey => Id.Brain.Value + "/apps/" + FilesBrowserDefaults.AppName;

    private ICapabilityBroker ScopedBroker()
    {
        var broker = _broker ?? throw new InvalidOperationException("Storage capability broker is unavailable.");
        return broker is CapabilityBroker runtime ? runtime.ForApp(AppKey) : broker;
    }

    private FilesQueryService Queries() => new(ScopedBroker());
    private FilesCommandService Commands() => new(ScopedBroker(), _operations ?? throw new InvalidOperationException("Operations service unavailable."));

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await Context.Wires.EnsureBrainWide(
            typeof(OperationProgress), typeof(OperationDone),
            typeof(FilesCreateFolderCommand), typeof(FilesWriteTextCommand),
            typeof(FilesRenameCommand), typeof(FilesTransferCommand),
            typeof(FilesTrashCommand), typeof(FilesCancelOperationCommand));
        foreach (var operation in State.Operations.Where(static op => !op.Done))
        {
            await FollowOperationAsync(operation.Id, cancellationToken);
        }
    }

    [ReadOnlyCall]
    public Task<StorageSummaryDto[]> ListStorages(CancellationToken ct = default)
    {
        RequireSameBrain();
        return Queries().ListStoragesAsync(Id.Brain, ct);
    }

    [ReadOnlyCall]
    public Task<DirectoryPageDto> Browse(string connection, string? folderId = null, string? cursor = null, int pageSize = 100, CancellationToken ct = default)
    {
        RequireSameBrain();
        return Queries().BrowseAsync(Id.Brain, connection, folderId, cursor, pageSize, ct);
    }

    [ReadOnlyCall]
    public Task<SearchResultsDto> Search(string query, string? connection = null, string? withinFolderId = null, bool everywhere = false, CancellationToken ct = default)
    {
        RequireSameBrain();
        return Queries().SearchAsync(Id.Brain, query, connection, withinFolderId, everywhere, ct);
    }

    [ReadOnlyCall]
    public Task<FilePreviewDto> Preview(string connection, string itemId, CancellationToken ct = default)
    {
        RequireSameBrain();
        return Queries().PreviewAsync(Id.Brain, connection, itemId, ct);
    }

    [ReadOnlyCall]
    public Task<OperationStatusDto[]> ListOperations(CancellationToken ct = default)
    {
        RequireSameBrain();
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(State.Operations.Select(static op => op.ToDto()).ToArray());
    }

    public Task<OperationStatusDto> CreateFolder(string connection, string parentFolderId, string name, CancellationToken ct = default)
        => ExecuteCommandAsync(c => c.CreateFolderAsync(Id.Brain, connection, parentFolderId, name, ct), ct);

    public Task<OperationStatusDto> WriteTextFile(string connection, string parentFolderId, string name, string content, ConflictPolicy conflict = ConflictPolicy.Fail, CancellationToken ct = default)
        => ExecuteCommandAsync(c => c.WriteTextFileAsync(Id.Brain, connection, parentFolderId, name, content, conflict, ct), ct);

    public Task<OperationStatusDto> Rename(string connection, string itemId, string newName, CancellationToken ct = default)
        => ExecuteCommandAsync(c => c.RenameAsync(Id.Brain, connection, itemId, newName, ct), ct);

    public Task<OperationStatusDto> Transfer(string sourceConnection, string sourceItemId, string destConnection, string destFolderId, bool isMove, ConflictPolicy conflict = ConflictPolicy.Fail, CancellationToken ct = default)
        => ExecuteCommandAsync(c => c.TransferAsync(Id.Brain, sourceConnection, sourceItemId, destConnection, destFolderId, isMove, conflict, ct), ct);

    public Task<OperationStatusDto> Trash(string connection, string itemId, CancellationToken ct = default)
        => ExecuteCommandAsync(c => c.TrashAsync(Id.Brain, connection, itemId, ct), ct);

    public async Task CancelOperation(string operationId, CancellationToken ct = default)
    {
        RequireSameBrain();
        await Commands().CancelOperationAsync(operationId, ct);
    }

    [On]
    public Task OnCreateFolder(FilesCreateFolderCommand cmd) { ArgumentNullException.ThrowIfNull(cmd); return CreateFolder(cmd.Connection, cmd.ParentFolderId, cmd.Name); }

    [On]
    public Task OnWriteText(FilesWriteTextCommand cmd) { ArgumentNullException.ThrowIfNull(cmd); return WriteTextFile(cmd.Connection, cmd.ParentFolderId, cmd.Name, cmd.Content, cmd.Conflict); }

    [On]
    public Task OnRename(FilesRenameCommand cmd) { ArgumentNullException.ThrowIfNull(cmd); return Rename(cmd.Connection, cmd.ItemId, cmd.NewName); }

    [On]
    public Task OnTransfer(FilesTransferCommand cmd) { ArgumentNullException.ThrowIfNull(cmd); return Transfer(cmd.SourceConnection, cmd.SourceItemId, cmd.DestConnection, cmd.DestFolderId, cmd.IsMove, cmd.Conflict); }

    [On]
    public Task OnTrash(FilesTrashCommand cmd) { ArgumentNullException.ThrowIfNull(cmd); return Trash(cmd.Connection, cmd.ItemId); }

    [On]
    public Task OnCancelOperation(FilesCancelOperationCommand cmd) { ArgumentNullException.ThrowIfNull(cmd); return CancelOperation(cmd.OperationId); }

    [On]
    public async Task On(OperationProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        if (FilesOperationTracker.ApplyProgress(State, progress) is { } next) { await Store(next); }
    }

    [On]
    public async Task On(OperationDone done)
    {
        ArgumentNullException.ThrowIfNull(done);
        if (FilesOperationTracker.ApplyDone(State, done) is not { } result) { return; }
        if (result.Changed is { } signal) { await Save(result.Next, signal); }
        else { await Store(result.Next); }
    }

    private async Task<OperationStatusDto> ExecuteCommandAsync(Func<FilesCommandService, Task<FilesStartedCommand>> start, CancellationToken ct)
    {
        RequireSameBrain();
        if (State.Operations.Count(static op => !op.Done) >= MaxActiveOperations)
        {
            throw new InvalidOperationException("Wait for a running operation before starting another.");
        }

        var started = await start(Commands());
        var tracked = new FilesTrackedOperation(started.OperationId.Value, started.Label, 0, false, false, null, started.Connection, started.FolderId, started.ItemId, started.Action);
        var retained = State.Operations.Where(static item => !item.Done)
            .Concat(State.Operations.Where(static item => item.Done).TakeLast(KeptCompletedOperations - 1))
            .Append(tracked).ToArray();

        await Store(State with { Operations = retained });
        await FollowOperationAsync(tracked.Id, ct);
        return (State.Operations.FirstOrDefault(op => op.Id == tracked.Id) ?? tracked).ToDto();
    }

    private Task FollowOperationAsync(string operationId, CancellationToken ct)
        => FilesOperationTracker.FollowAsync(_operations, _history ?? Context.SignalHistory, Id.Brain, operationId, On, On, ct);
}
