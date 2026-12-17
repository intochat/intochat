using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Capabilities.Storage.Gating;
using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using DigitalBrain.Operations;
using IntoChat.Mesh;
using IntoChat.OS.Modules.LocalDisk;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;

internal sealed class IntoChatCloudVfsState
{
    public string? RootDirectory { get; set; }

    public IntoChatCloudMode Mode { get; set; } = IntoChatCloudMode.PrivateMeshOnly;

    public DeviceReplicaPolicy ReplicaPolicy { get; set; } = DeviceReplicaPolicy.SmartLruCache;

    public long MaxStorageBytes { get; set; } = LocalCloudNeuron.DefaultMaxStorageBytes;

    public long CacheLimitBytes { get; set; } = 512L * 1024 * 1024;

    public CloudStorageBackendSpec[] Backends { get; set; } = [];

    public DateTimeOffset? LastSyncedAtUtc { get; set; }
}

[Neuron(IIntoChatCloud.TypeName)]
internal sealed partial class IntoChatCloudVfsNeuron(
    IOperations operations,
    BrainWorkspaceRoots? workspaces = null,
    IConfirmations? confirmations = null,
    IStorageWriteAuthorizer? authorizer = null,
    ConfinedDiskCoordinator? coordinator = null,
    LocalVfsProjectionService? projection = null,
    ICloudVfsBackendResolver? backendResolver = null,
    ILogger<IntoChatCloudVfsNeuron>? logger = null) : Neuron<IntoChatCloudVfsState>, IIntoChatCloud, IStorage, IStorageUpload
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<IntoChatCloudVfsNeuron>.Instance;
    private IntoChatCloudVfsEngine? _engine;
    private StorageUploadSessions? _uploads;

    private IntoChatCloudVfsEngine Engine => _engine ??= new(
        Id.Brain,
        ResolveRoot(),
        State.MaxStorageBytes,
        operations,
        coordinator,
        projection,
        backendResolver,
        _logger);

    private StorageUploadSessions Uploads => _uploads ??= new(
        () => Engine.Local.Storage,
        () => UploadScope.Of(Context.Caller),
        Context.Time);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        Engine.EnsureCanonicalFolders();
        await Engine.IndexLocalWorkspaceAsync(cancellationToken).ConfigureAwait(true);
    }

    protected override async Task OnDeactivate(DeactivationCause cause, CancellationToken cancellationToken)
    {
        if (_uploads is not null)
        {
            await _uploads.DisposeAsync().ConfigureAwait(true);
        }
    }

    public async Task<IntoChatCloudSnapshot> Status(CancellationToken ct = default)
    {
        var desc = await Engine.Local.Storage.Describe(ct).ConfigureAwait(true);
        var peers = await TryGetMeshPeersAsync().ConfigureAwait(true);
        var used = desc.Quota.Used ?? 0L;
        return new IntoChatCloudSnapshot(
            Mode: State.Mode,
            ReplicaPolicy: State.ReplicaPolicy,
            LocalUsedBytes: used,
            LocalQuotaBytes: State.MaxStorageBytes,
            IndexedItemCount: Engine.Catalog.Count,
            PairedMeshDeviceCount: peers.Count,
            Backends: State.Backends ?? [],
            ProjectedLocalFolder: Engine.ProjectedFolder,
            LastSyncedAtUtc: State.LastSyncedAtUtc);
    }

    public async Task<IntoChatCloudSnapshot> ConfigureMode(
        IntoChatCloudMode mode,
        DeviceReplicaPolicy replicaPolicy,
        long? cacheLimitBytes = null,
        CancellationToken ct = default)
    {
        var nextCache = cacheLimitBytes is > 0 ? cacheLimitBytes.Value : State.CacheLimitBytes;
        var nextState = CopyState(State);
        nextState.Mode = mode;
        nextState.ReplicaPolicy = replicaPolicy;
        nextState.CacheLimitBytes = nextCache;
        await Save(nextState, new IntoChatCloudModeChanged(mode, replicaPolicy)).ConfigureAwait(true);

        var peers = await TryGetMeshPeersAsync().ConfigureAwait(true);
        await Engine.ApplyCachePolicyAsync(replicaPolicy, nextCache, mode, nextState.Backends, peers, ct).ConfigureAwait(true);
        return await Status(ct).ConfigureAwait(true);
    }

    public async Task<IntoChatCloudSnapshot> UpsertBackend(CloudStorageBackendSpec backend, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(backend);
        ArgumentException.ThrowIfNullOrWhiteSpace(backend.BackendId);
        var nextBackends = (State.Backends ?? [])
            .Where(b => !string.Equals(b.BackendId, backend.BackendId, StringComparison.OrdinalIgnoreCase))
            .Append(backend)
            .ToArray();
        var nextState = CopyState(State);
        nextState.Backends = nextBackends;
        await Save(nextState, new IntoChatCloudModeChanged(nextState.Mode, nextState.ReplicaPolicy)).ConfigureAwait(true);
        return await Status(ct).ConfigureAwait(true);
    }

    public async Task<IntoChatCloudSnapshot> RemoveBackend(string backendId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backendId);
        var nextState = CopyState(State);
        nextState.Backends = [.. (State.Backends ?? []).Where(b => !string.Equals(b.BackendId, backendId, StringComparison.OrdinalIgnoreCase))];
        await Save(nextState, new IntoChatCloudModeChanged(nextState.Mode, nextState.ReplicaPolicy)).ConfigureAwait(true);
        return await Status(ct).ConfigureAwait(true);
    }

    public async Task<int> SyncNow(string? backendId = null, CancellationToken ct = default)
    {
        var peers = await TryGetMeshPeersAsync().ConfigureAwait(true);
        var (synced, bytes) = await Engine.SyncAllAsync(State.Mode, State.Backends ?? [], peers, backendId, ct).ConfigureAwait(true);
        var nextState = CopyState(State);
        nextState.LastSyncedAtUtc = Context.Time.GetUtcNow();
        await Save(nextState, new IntoChatCloudSynced(backendId ?? "*", synced, bytes)).ConfigureAwait(true);
        return synced;
    }

    public Task<StorageDescriptor> Describe(CancellationToken ct = default) => Engine.Local.Storage.Describe(ct);
    public Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default) => Engine.Local.Storage.Roots(ct);
    public Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default) => Engine.Local.Storage.List(folder, query, ct);
    public Task<Item> Stat(ItemId id, CancellationToken ct = default) => Engine.StatOrVirtualAsync(id, ct);
    public Task<Page<Item>> Search(SearchQuery query, CancellationToken ct = default) => Engine.Local.Storage.Search(query, ct);
    public Task<IReadOnlyList<Item>> Ancestors(ItemId id, CancellationToken ct = default) => Engine.Local.Storage.Ancestors(id, ct);

    public async Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default)
    {
        var peers = await TryGetMeshPeersAsync().ConfigureAwait(true);
        return await Engine.ReadOrHydrateAsync(id, range, State.Mode, State.Backends ?? [], peers, ct).ConfigureAwait(true);
    }

    public async Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default)
    {
        var peers = await TryGetMeshPeersAsync().ConfigureAwait(true);
        return await Engine.OpenReadOrHydrateAsync(item, range, State.Mode, State.Backends ?? [], peers, ct).ConfigureAwait(true);
    }

    public async Task<OperationId> Write(WritePlan plan, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        await StorageWriteGate.AuthorizeAsync(Context.Id, this, plan, Context.Caller, authorizer, confirmations, StorageWritePolicy.WorkspaceDirect, ct).ConfigureAwait(true);
        return await Engine.Local.Storage.Write(plan, ct).ConfigureAwait(true);
    }

    public async Task<StorageWriteStream> OpenWrite(WritePlan plan, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        await StorageWriteGate.AuthorizeAsync(Context.Id, this, plan, Context.Caller, authorizer, confirmations, StorageWritePolicy.WorkspaceDirect, ct).ConfigureAwait(true);
        return await Engine.Local.Storage.OpenWrite(plan, ct).ConfigureAwait(true);
    }

    async Task<string> IStorageUpload.BeginUpload(WritePlan plan, CancellationToken ct)
    {
        await StorageWriteGate.AuthorizeAsync(Context.Id, this, plan, Context.Caller, authorizer, confirmations, StorageWritePolicy.WorkspaceDirect, ct).ConfigureAwait(true);
        return await Uploads.BeginUpload(plan, ct).ConfigureAwait(true);
    }

    Task IStorageUpload.AppendUpload(string upload, long offset, byte[] bytes, CancellationToken ct) => Uploads.AppendUpload(upload, offset, bytes, ct);

    async Task<ItemId> IStorageUpload.CommitUpload(string upload, long length, CancellationToken ct)
    {
        var itemId = await Uploads.CommitUpload(upload, length, ct).ConfigureAwait(true);
        await Engine.IndexLocalWorkspaceAsync(ct).ConfigureAwait(true);
        return itemId;
    }

    Task IStorageUpload.AbortUpload(string upload, CancellationToken ct) => Uploads.AbortUpload(upload, ct);

    private async Task<IReadOnlyList<MeshPeerTarget>> TryGetMeshPeersAsync()
    {
        try
        {
            if (Context.ClassOf(IMesh.ModuleId) is null)
            {
                return [];
            }

            var mesh = Brain.Get<IMesh>(new NeuronId(Id.Brain, IMesh.ModuleId, IMesh.DefaultKey));
            var snap = await mesh.Status().ConfigureAwait(true);
            return snap.Peers ?? [];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return [];
        }
    }

    private string ResolveRoot()
    {
        var folders = workspaces ?? throw new Unavailable(null, new InvalidOperationException("This host has no workspace folder for brains."));
        var root = State.RootDirectory is { Length: > 0 } stored ? stored
            : Id.Key == IIntoChatCloud.DefaultKey ? folders.For(Id.Brain)
            : folders.Sandbox(Id.Brain, Id.Key);
        Directory.CreateDirectory(root);
        return PathConfinement.Normalize(root);
    }

    private static IntoChatCloudVfsState CopyState(IntoChatCloudVfsState src) => new()
    {
        RootDirectory = src.RootDirectory,
        Mode = src.Mode,
        ReplicaPolicy = src.ReplicaPolicy,
        MaxStorageBytes = src.MaxStorageBytes,
        CacheLimitBytes = src.CacheLimitBytes,
        Backends = src.Backends ?? [],
        LastSyncedAtUtc = src.LastSyncedAtUtc,
    };
}
