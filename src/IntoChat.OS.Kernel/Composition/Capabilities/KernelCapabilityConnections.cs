using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Broker;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Identity.Local.Vault;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Host.Connections;
using IntoChat.OS.Modules.Identity.Directory;
using IntoChat.OS.Modules.Identity.Secrets;
using IntoChat.OS.Modules.LocalDisk;
using IntoChat.OS.Runtime;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StorageV1 = DigitalBrain.Capabilities.Storage.IStorage;

namespace IntoChat.OS.Kernel.Composition.Capabilities;

public sealed record SandboxCapabilityBinding<TCapability>(
    string ConnectionKey, string Badge, bool Isolated, TCapability Capability) where TCapability : class;

public static class KernelCapabilities
{
    public static void Configure(CapabilityRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        if (!registry.Known(Capability.Http.V1))
        {
            registry.Register(Capability.Http.V1, typeof(IHttpRead), CapabilityConnectionMode.ManyConnections);
        }
        if (!registry.Known(Capability.Tools.V1))
        {
            registry.Register(Capability.Tools.V1, typeof(DigitalBrain.Capabilities.Tools.ITool), CapabilityConnectionMode.ManyConnections);
        }
    }

    public static IHostApplicationBuilder AddKernelCapabilities(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _ = builder.ConfigureCapabilities(Configure);
        builder.Services.TryAddSingleton<ICapabilityConnections, KernelCapabilityConnections>();
        _ = MasterKeyServiceCollectionExtensions.AddOsSecretVaultPort(builder.Services);
        _ = builder.Services.AddSecretsCapability<LocalVaultPort>(static sp => sp.GetRequiredService<ISecretVaultPort>());
        _ = OsDirectoryHosting.AddOsDirectoryPort(builder.Services);
        _ = builder.Services.AddIdentityCapability<OsIdentityDirectory>();
        return builder;
    }
}

public sealed class KernelCapabilityConnections(IServiceProvider plain, IServiceProvider services, ILogger<KernelCapabilityConnections> logger)
    : ICapabilityConnections
{
    public const string SandboxCredentialsBadge = "SANDBOX / TEST CREDENTIALS";
    public const string SandboxConnectionId = "sandbox-test";
    private readonly ILogger _logger = logger;

    private static NeuronId LocalDiskId(BrainId brain) => new(brain, "local-disk", "main");
    private static string LocalDiskConnectionKey(BrainId brain) => LocalDiskId(brain).ToString();
    public static NeuronId LocalCloudId(BrainId brain) => new(brain, CloudModule.WorkspaceNeuronType, "main");
    public static string LocalCloudConnectionKey(BrainId brain) => LocalCloudId(brain).ToString();
    public static string SandboxConnectionKey(BrainId brain, string connector = "sandbox") => ConnectionKeys.For(brain.Value, connector, SandboxConnectionId);

    public static bool IsSandboxCaller(string? callerApp)
    {
        if (string.IsNullOrWhiteSpace(callerApp)) { return false; }
        var normalized = callerApp.Trim();
        return string.Equals(normalized, "sandbox", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "creator-sandbox", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith("/sandbox", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith("/creator-sandbox", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith("sandbox:", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith("test:", StringComparison.OrdinalIgnoreCase);
    }

    public Task<IReadOnlyList<BrainConnection>> ListInOrder(BrainId brain, CancellationToken ct)
        => Edge.AsKernel(brain, () => ListInOrderAsKernel(brain, ct));

    private async Task<IReadOnlyList<BrainConnection>> ListInOrderAsKernel(BrainId brain, CancellationToken ct)
    {
        var summaries = await Requests(brain).ListConnections().WaitAsync(ct).ConfigureAwait(false);
        var list = summaries.OrderBy(summary => summary.Order).Select(ToConnection).ToList();
        await TryAppendLocalDiskConnectionAsync(brain, list, ct).ConfigureAwait(false);
        await TryAppendWorkspaceConnectionAsync(brain, list, ct).ConfigureAwait(false);
        return list;
    }

    private async Task TryAppendLocalDiskConnectionAsync(BrainId brain, List<BrainConnection> list, CancellationToken ct)
    {
        var localKey = LocalDiskConnectionKey(brain);
        if (list.Any(item => string.Equals(item.Key, localKey, StringComparison.Ordinal))) { return; }
        try
        {
            var roots = await SiloNeurons.Get<StorageV1>(plain, LocalDiskId(brain)).Roots(ct).WaitAsync(ct).ConfigureAwait(false);
            if (roots.Count > 0)
            {
                list.Add(new BrainConnection(localKey, Environment.MachineName, true, [Capability.Storage.V1], ConnectionStorage.Root(localKey)));
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "LocalDisk module is optional in isolated test hosts for {Brain}", brain.Value);
        }
    }

    private async Task TryAppendWorkspaceConnectionAsync(BrainId brain, List<BrainConnection> list, CancellationToken ct)
    {
        var workspaceKey = LocalCloudConnectionKey(brain);
        if (list.Any(item => string.Equals(item.Key, workspaceKey, StringComparison.Ordinal))) { return; }
        try
        {
            _ = await SiloNeurons.Get<StorageV1>(plain, LocalCloudId(brain)).Roots(ct).WaitAsync(ct).ConfigureAwait(false);
            list.Add(new BrainConnection(workspaceKey, "Workspace", true, [Capability.Storage.V1], ConnectionStorage.Root(workspaceKey)));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "The workspace (cloud module) is not hosted for {Brain}", brain.Value);
        }
    }

    public Task<TCapability> Bind<TCapability>(BrainId brain, string key, string callerApp, CancellationToken ct) where TCapability : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var badge = IsSandboxCaller(callerApp) ? SandboxCredentialsBadge : null;
        if (TryBindBuiltInStorage<TCapability>(brain, key, badge, out var builtInStorage))
        {
            return Task.FromResult(builtInStorage!);
        }

        var (owner, connector, connectionId) = ConnectionKeys.Parse(key);
        EnsureAuthorizedOwnerOrBinding(brain, owner, key, ct);
        if ((string.Equals(connectionId, SandboxConnectionId, StringComparison.Ordinal) || IsSandboxCaller(callerApp))
            && typeof(TCapability) == typeof(StorageV1)
            && services.GetService<ConnectionNeuronTypes>()?.NeuronOf(connector) is null)
        {
            return Task.FromResult((TCapability)(object)BindIsolatedSandboxStorage(brain, key, connector));
        }

        _logger.LogDebug("Binding {Capability} of connection {Connection} for {App}", typeof(TCapability).Name, key, callerApp);
        object bound = typeof(TCapability) == typeof(StorageV1) ? BindStorage(key, connector, badge) : plain.GetNeuron<TCapability>(services, key);
        return Task.FromResult((TCapability)bound);
    }

    private bool TryBindBuiltInStorage<TCapability>(BrainId brain, string key, string? badge, out TCapability? capability) where TCapability : class
    {
        capability = null;
        if (typeof(TCapability) != typeof(StorageV1)) { return false; }
        if (string.Equals(key, LocalDiskConnectionKey(brain), StringComparison.Ordinal))
        {
            capability = (TCapability)(object)new ConnectionStorage(SiloNeurons.Get<StorageV1>(plain, LocalDiskId(brain)), key, null, services.GetService<IStorageWriteAuthorizer>(), badge, Edge);
            return true;
        }

        if (string.Equals(key, LocalCloudConnectionKey(brain), StringComparison.Ordinal))
        {
            var id = LocalCloudId(brain);
            capability = (TCapability)(object)new ConnectionStorage(SiloNeurons.Get<StorageV1>(plain, id), key, (IStorageUpload)SiloNeurons.Get(plain, typeof(IStorageUpload), id), services.GetService<IStorageWriteAuthorizer>(), badge, Edge);
            return true;
        }

        return false;
    }

    private void EnsureAuthorizedOwnerOrBinding(BrainId brain, string owner, string key, CancellationToken ct)
    {
        var bindings = services.GetService<IConnectionBindings>();
        var isBound = owner != brain.Value && bindings is not null && bindings.IsBound(key, ct).AsTask().GetAwaiter().GetResult();
        if (owner != brain.Value && !isBound) { throw new ArgumentException("The connection belongs to another brain.", nameof(key)); }
    }

    private ConnectionStorage BindIsolatedSandboxStorage(BrainId brain, string key, string connector)
    {
        var sandboxId = new NeuronId(brain, CloudModule.WorkspaceNeuronType, CloudModule.SandboxKey(connector));
        return new ConnectionStorage(
            SiloNeurons.Get<StorageV1>(plain, sandboxId), key,
            (IStorageUpload)SiloNeurons.Get(plain, typeof(IStorageUpload), sandboxId),
            services.GetService<IStorageWriteAuthorizer>(), SandboxCredentialsBadge, Edge);
    }

    public async Task<SandboxCapabilityBinding<TCapability>> BindSandboxTestCapability<TCapability>(
        BrainId brain, string callerApp, string connector = "sandbox", CancellationToken ct = default) where TCapability : class
    {
        var key = SandboxConnectionKey(brain, connector);
        var bound = await Bind<TCapability>(brain, key, string.IsNullOrWhiteSpace(callerApp) ? "sandbox" : callerApp, ct).ConfigureAwait(false);
        return new SandboxCapabilityBinding<TCapability>(key, SandboxCredentialsBadge, Isolated: true, bound);
    }

    public Task RequestConnection(BrainId brain, CapabilityId capability, string callerApp, CancellationToken ct)
        => Edge.AsKernel(brain, () => RequestConnectionAsKernel(brain, capability, callerApp, ct));

    private async Task<bool> RequestConnectionAsKernel(BrainId brain, CapabilityId capability, string callerApp, CancellationToken ct)
    {
        var requests = Requests(brain);
        var kinds = (await requests.ListKinds().WaitAsync(ct).ConfigureAwait(false)).Select(kind => kind.Id).ToList();
        var hosted = services.GetService<ConnectionNeuronTypes>();
        var candidates = kinds.Where(kind => hosted?.ProvidesOf(kind).Any(provided => provided.Satisfies(capability)) == true).ToList();
        if (candidates.Count == 0) { _logger.LogInformation("{App} needs {Capability} in brain {Brain}; no module offered here provides it", callerApp, capability, brain.Value); return true; }
        var pending = await requests.ListPending().WaitAsync(ct).ConfigureAwait(false);
        if (pending.Any(request => candidates.Contains(request.Kind, StringComparer.Ordinal))) { return true; }
        var request = await requests.Request(candidates[0]).WaitAsync(ct).ConfigureAwait(false);
        _logger.LogInformation("{App} needs {Capability} in brain {Brain}: requested a {Kind} connection ({Request})", callerApp, capability, brain.Value, request.Kind, request.Id);
        return true;
    }

    private DigitalBrain.Access.EdgeAuthority Edge => services.GetRequiredService<DigitalBrain.Access.EdgeAuthority>();
    private IConnectionRequests Requests(BrainId brain) => SiloNeurons.Get<IConnectionRequests>(plain, IConnectionRequests.Key(brain.Value));

    private StorageV1 BindStorage(string key, string connector, string? sandboxBadge = null)
    {
        var neuron = services.GetService<ConnectionNeuronTypes>()?.NeuronOf(connector);
        if (neuron is not null && typeof(StorageV1).IsAssignableFrom(neuron))
        {
            var id = ConnectionGrains.IdFor(key);
            var uploads = typeof(IStorageUpload).IsAssignableFrom(neuron) ? (IStorageUpload)SiloNeurons.Get(plain, typeof(IStorageUpload), id) : null;
            return new ConnectionStorage((StorageV1)SiloNeurons.Get(plain, typeof(StorageV1), id), key, uploads, services.GetService<IStorageWriteAuthorizer>(), sandboxBadge, Edge);
        }

        throw new InvalidOperationException($"Connection '{connector}' does not implement storage.");
    }

    private static BrainConnection ToConnection(ConnectionSummary summary)
        => new(summary.Neuron, summary.Account is { Length: > 0 } account ? account : summary.Id, summary.Status == "connected",
            [.. summary.Provides.Select(text => CapabilityId.TryParse(text, out var id) ? id : (CapabilityId?)null).OfType<CapabilityId>()],
            ConnectionStorage.Root(summary.Neuron));
}
