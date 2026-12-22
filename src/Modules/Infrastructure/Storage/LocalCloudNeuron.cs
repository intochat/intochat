using DigitalBrain;
using IntoChat.OS.Host.Configuration;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Capabilities.Storage.Gating;
using DigitalBrain.Confirmation;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Modules;
using DigitalBrain.Neurons;
using DigitalBrain.Operations;
using DigitalBrain.Runtime.Orleans;
using IntoChat.Mesh.Domain;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.LocalDisk;

[Module(Id)]
public sealed partial class CloudModule : Module
{
    public const string Id = "cloud";
    public const string WorkspaceNeuronType = "local-cloud";

    public static string SandboxKey(string connector)
    {
        var name = new string([.. (connector ?? string.Empty).Where(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')]);
        return "sandbox-" + (name.Length == 0 ? "default" : name);
    }

    public static ModuleManifest Manifest { get; } = new(Provides: [Capability.Storage.V1], Requires: [], Needs: [], Settings: [], Secrets: []);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(sp => new BrainWorkspaceRoots(
            ResolveHomeRoot(sp.GetService<IConfiguration>() ?? configuration),
            Path.GetTempPath()));
        services.TryAddSingleton<ConfinedDiskCoordinator>();
        _ = Egress.AddEgressClient(services, DefaultCloudVfsBackendResolver.CloudVfsEgressName, EgressPolicy.Public);
        services.TryAddSingleton(sp => new LocalVfsProjectionService(
            (sp.GetService<IConfiguration>() ?? configuration)?["IntoChatOS:CloudVfs:ProjectedFolder"],
            sp.GetService<TimeProvider>()));
        services.TryAddSingleton<ICloudVfsBackendResolver>(sp => new DefaultCloudVfsBackendResolver(
            sp.GetService<IEgress>(),
            sp.GetService<DynamicMeshTrustStore>(),
            sp.GetService<IMasterKeyCustody>(),
            clock: sp.GetService<TimeProvider>(),
            keyStoreDirectory: Path.Combine(
                ResolveHomeRoot(sp.GetService<IConfiguration>() ?? configuration),
                "vfs-keys")));
    }

    private static string ResolveHomeRoot(IConfiguration? configuration)
    {
        var raw = configuration?[IntoChatOSNames.HomeKey]?.Trim();
        if (!string.IsNullOrWhiteSpace(raw)
            && !string.Equals(raw, "memory", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(raw, ":memory:", StringComparison.OrdinalIgnoreCase))
        {
            return Path.GetFullPath(raw);
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");
    }
}

internal sealed partial class BrainWorkspaceRoots(string home, string temp)
{
    public string For(BrainId brain) => Path.Combine(PathConfinement.Normalize(home), "brains", Segment(brain), "workspace");

    public string Legacy(BrainId brain) => Path.Combine(PathConfinement.Normalize(temp), "intochat-vfs", Segment(brain));

    public string Sandbox(BrainId brain, string key) => Path.Combine(PathConfinement.Normalize(home), "brains", Segment(brain), "sandbox", key);

    public string Relate(BrainId brain) => Path.Combine(PathConfinement.Normalize(home), "brains", Segment(brain), "relate.rl");

    private static string Segment(BrainId brain)
    {
        var value = brain.Value;
        if (string.IsNullOrWhiteSpace(value) || value.Contains(':', StringComparison.Ordinal)
            || !SafeRelativePath.TryParse(value, out var safe) || safe.Value.Contains('/') || safe.Value != value)
        {
            throw new ArgumentException("The brain id is not a folder name.", nameof(brain));
        }

        return value;
    }
}

internal sealed partial class LocalCloudState
{
    public string? RootDirectory { get; set; }
    public long MaxStorageBytes { get; set; } = LocalCloudNeuron.DefaultMaxStorageBytes;
    public bool Migrated { get; set; }
}

[Signal("local-cloud.workspace")]
internal sealed partial record BrainWorkspaceChanged(string Action, int Copied) : Signal;

[Neuron(CloudModule.WorkspaceNeuronType)]
internal sealed partial class LocalCloudNeuron(
    IOperations operations,
    BrainWorkspaceRoots? workspaces = null,
    IConfirmations? confirmations = null,
    IStorageWriteAuthorizer? authorizer = null,
    ConfinedDiskCoordinator? coordinator = null,
    ILogger<LocalCloudNeuron>? logger = null) : Neuron<LocalCloudState>, IStorage, IStorageUpload
{
    public const string RootId = "workspace";
    public const long DefaultMaxStorageBytes = 1024L * 1024 * 1024;

    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<LocalCloudNeuron>.Instance;
    private StorageUploadSessions? _uploads;

    private ConfinedDiskStorage Engine => new([new LocalRoot(RootId, Root())], operations, forPath: null, coordinator,
        ConfinedDiskShape.Workspace(State.MaxStorageBytes, WorkspaceNames.IsHiddenOrSecretSegment), _logger);

    private StorageUploadSessions Uploads => _uploads ??= new(() => Engine, () => DigitalBrain.Access.UploadScope.Of(Context.Caller), Context.Time);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        if (State.Migrated || workspaces is null || !IsWorkspace)
        {
            return;
        }

        var root = State.RootDirectory is { Length: > 0 } kept && Directory.Exists(kept) ? kept : workspaces.For(Id.Brain);
        _ = Directory.CreateDirectory(root);
        var (copied, failed) = WorkspaceMigration.CopyIfAbsent(workspaces.Legacy(Id.Brain), root, _logger);
        await Save(new LocalCloudState { RootDirectory = root, MaxStorageBytes = State.MaxStorageBytes, Migrated = failed == 0 },
            new BrainWorkspaceChanged(failed == 0 ? "migrated" : "migration-incomplete", copied)).ConfigureAwait(true);
    }

    protected override async Task OnDeactivate(DeactivationCause cause, CancellationToken cancellationToken)
    {
        if (_uploads is not null)
        {
            await _uploads.DisposeAsync().ConfigureAwait(true);
        }
    }

    public Task<StorageDescriptor> Describe(CancellationToken ct = default) => Engine.Describe(ct);
    public Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default) => Engine.Roots(ct);
    public Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default) => Engine.List(folder, query, ct);
    public Task<Item> Stat(ItemId id, CancellationToken ct = default) => Engine.Stat(id, ct);
    public Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default) => Engine.Read(id, range, ct);
    public Task<Page<Item>> Search(SearchQuery query, CancellationToken ct = default) => Engine.Search(query, ct);
    public Task<IReadOnlyList<Item>> Ancestors(ItemId id, CancellationToken ct = default) => Engine.Ancestors(id, ct);
    public Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default) => Engine.OpenRead(item, range, ct);

    public async Task<OperationId> Write(WritePlan plan, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        await StorageWriteGate.AuthorizeAsync(Context.Id, this, plan, Context.Caller, authorizer, confirmations, StorageWritePolicy.WorkspaceDirect, ct).ConfigureAwait(true);
        return await Engine.Write(plan, ct).ConfigureAwait(true);
    }

    public async Task<StorageWriteStream> OpenWrite(WritePlan plan, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        await StorageWriteGate.AuthorizeAsync(Context.Id, this, plan, Context.Caller, authorizer, confirmations, StorageWritePolicy.WorkspaceDirect, ct).ConfigureAwait(true);
        return await Engine.OpenWrite(plan, ct).ConfigureAwait(true);
    }

    async Task<string> IStorageUpload.BeginUpload(WritePlan plan, CancellationToken ct)
    {
        await StorageWriteGate.AuthorizeAsync(Context.Id, this, plan, Context.Caller, authorizer, confirmations, StorageWritePolicy.WorkspaceDirect, ct).ConfigureAwait(true);
        return await Uploads.BeginUpload(plan, ct).ConfigureAwait(true);
    }

    Task IStorageUpload.AppendUpload(string upload, long offset, byte[] bytes, CancellationToken ct) => Uploads.AppendUpload(upload, offset, bytes, ct);
    Task<ItemId> IStorageUpload.CommitUpload(string upload, long length, CancellationToken ct) => Uploads.CommitUpload(upload, length, ct);
    Task IStorageUpload.AbortUpload(string upload, CancellationToken ct) => Uploads.AbortUpload(upload, ct);

    private bool IsWorkspace => Id.Key == "main";

    private string Root()
    {
        var folders = workspaces ?? throw new Unavailable(null, new InvalidOperationException("This host has no workspace folder for brains."));
        var root = State.RootDirectory is { Length: > 0 } stored ? stored
            : IsWorkspace ? folders.For(Id.Brain)
            : Id.Key.StartsWith("sandbox-", StringComparison.Ordinal) && !Id.Key.Contains('/', StringComparison.Ordinal) ? folders.Sandbox(Id.Brain, Id.Key)
            : throw new Unavailable(null, new InvalidOperationException("A workspace key is main or a sandbox key."));
        _ = Directory.CreateDirectory(root);
        return PathConfinement.Normalize(root);
    }
}
