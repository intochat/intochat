using IntoChat.Software.Marketplace.Runtime.Workspace.Apps;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.UI.Protocol;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host.Protocol.Screens;
using IntoChat.Sdk.UI.Host.Views;
using IntoChat.Sdk.Tools.Confirmation;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using IntoChat.Errors;
using IntoChat.Sdk.Sandbox.Host;
using IntoChat.Sdk.Sandbox.Install;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.Tools.Approvals;
using IntoChat.Sdk.UI.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Screens;


[GrainType(IScreenDirectory.TypeName)]
[IntoChat.Sdk.Identity.Access.OwnerSurface]
internal sealed partial class ScreenDirectoryNeuron : UiNeuron<ScreenDirectoryState>, IScreenDirectory
{
    private readonly INeuronProxies? proxies;
    private readonly ILogger<ScreenDirectoryNeuron>? logger;
    private readonly IScreenTargetResolver? targetResolver;
    private readonly string? _brainOverride;

    [ActivatorUtilitiesConstructor]
    public ScreenDirectoryNeuron(
        [PersistentState("screens", "brain-state")] IPersistentState<ScreenDirectoryState> state,
        INeuronProxies? proxies = null,
        ILogger<ScreenDirectoryNeuron>? logger = null,
        IScreenTargetResolver? targetResolver = null)
        : base(state)
    {
        this.proxies = proxies;
        this.logger = logger;
        this.targetResolver = targetResolver;
    }

    internal ScreenDirectoryNeuron(
        INeuronProxies? proxies,
        string? brainOverride,
        ILogger<ScreenDirectoryNeuron>? logger = null,
        IScreenTargetResolver? targetResolver = null)
        : this(new InMemoryPersistentState<ScreenDirectoryState>(), proxies, logger, targetResolver)
        => _brainOverride = brainOverride;

    private string BrainId => _brainOverride ?? Id.Brain.Value;

    private bool UseDirectContextGet => _brainOverride is null && proxies is null;

    private bool CanResolveContract(NeuronId id, Type contract)
    {
        if (!UseDirectContextGet) { return true; }
        if (contract == typeof(IScreen)) { return this.Implements<IScreen>(id); }
        if (contract == typeof(IViewReader)) { return this.Implements<IViewReader>(id); }
        return true;
    }

    private T ResolveNeuron<T>(NeuronId id) where T : class => UseDirectContextGet ? Get<T>(id) : (proxies?.Get<T>(id) ?? Get<T>(id));
    private T ResolveNeuron<T>(string key) where T : class => ResolveNeuron<T>(PlainNeuronContracts.IdOf(typeof(T), key));

    [Orleans.Concurrency.ReadOnly]
    public async Task<ScreenSummary[]> List()
    {
        var brainId = BrainId;
        var summaries = new Dictionary<string, ScreenSummary>(StringComparer.OrdinalIgnoreCase);
        var ws = await TryReadWorkspaceAsync(brainId);
        var pending = await ReadPendingApprovalsAsync(brainId);
        MergeWorkspaceViews(brainId, ws, pending, summaries);
        MergeCatalogEntries(brainId, await TryListAppStoreAsync(brainId), pending, summaries);

        if (!summaries.ContainsKey("confirmations"))
        {
            summaries["confirmations"] = new ScreenSummary("confirmations", "Confirmations", "surface", false, false, pending.Values.Sum(), "main");
        }
        return [.. summaries.Values];
    }

    [Orleans.Concurrency.ReadOnly]
    public async Task<ScreenSnapshot?> Read(string appId, string instanceId = "main")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        var brainId = BrainId;
        var normalizedApp = ScreenViewResolver.NormalizeAppId(brainId, appId);
        var resolved = DigitalBrain.BrainId.IsValid(brainId)
            ? await ScreenViewResolver.ResolveAsync(new BrainId(brainId), normalizedApp, targetResolver, hosted: null)
            : null;

        var (viewObject, viewJson, generation, kind) = await TryReadConfirmationOrScreenAsync(brainId, normalizedApp, resolved, this.Caller);

        if (viewObject is null && viewJson is null) { (viewJson, generation) = await TryReadViewAsync(brainId, appId, normalizedApp, generation); }
        if (viewObject is null && viewJson is null) { (viewJson, generation, kind) = await TryReadUnitViewReaderAsync(brainId, normalizedApp, generation, kind); }
        if (viewObject is null && viewJson is null && await TryReadPendingInstallSnapshotAsync(brainId, normalizedApp, instanceId) is { } unitSnap) { return unitSnap; }
        if (viewObject is not null && viewJson is null) { viewJson = await TrySerializeViewAsync(viewObject); }

        if (viewObject is null && viewJson is null)
        {
            var (fallbackJson, fallbackGen, earlyReturn) = await TryAutoOpenAppFallbackAsync(brainId, appId, normalizedApp, instanceId, generation);
            if (earlyReturn is not null) { return earlyReturn; }
            if (fallbackJson is null) { return null; }
            (viewJson, generation) = (fallbackJson, fallbackGen);
        }

        if (viewObject is null && viewJson is { } rawView) { viewObject = await TryDeserializeViewAsync(rawView); }
        var controls = ScreenTreeHelpers.ExtractNodes(viewJson);
        var pendingApprovals = await ExtractApprovalsAsync(brainId, normalizedApp, viewJson);
        return new ScreenSnapshot(normalizedApp, instanceId, ScreenTreeHelpers.FormatTitle(normalizedApp), kind, generation, viewObject, controls, pendingApprovals);
    }

    public async Task<ScreenActionResult> Act(string appId, string key, string? value = null, long? generation = null, string instanceId = "main")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var brainId = BrainId;
        var normalizedApp = ScreenViewResolver.NormalizeAppId(brainId, appId);
        var current = await Read(appId, instanceId);
        if (current is null) { return new ScreenActionResult(false, $"Screen for app '{appId}' not found."); }

        try
        {
            await DispatchNodeCommandAsync(brainId, appId, normalizedApp, current, key, value, generation);
            return new ScreenActionResult(true, "Action accepted.", await Read(appId, instanceId));
        }
        catch (ActivationRefusedException refused) { return new ScreenActionResult(false, $"Action refused: {refused.Reason}"); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or StaleActionException or ArgumentException) { return new ScreenActionResult(false, ex.Message); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnActingFailed(logger, ex, key, appId); }
            await Faulted("screen.directory.act", ex).ConfigureAwait(true);
            return new ScreenActionResult(false, ex.Message);
        }
    }

    private async Task DispatchNodeCommandAsync(
        string brainId, string appId, string normalizedApp, ScreenSnapshot current, string key, string? value, long? generation)
    {
        if (generation is { } seen && seen != current.Generation) { throw new ActivationRefusedException(ActivationRefusedException.Stale); }
        var screen = await TopScreenAsync(brainId, appId, normalizedApp, current.Kind) ?? throw new ActivationRefusedException(ActivationRefusedException.UnknownNode);
        var (path, view, nodeKey) = await NodeViewAsync(screen.Id, screen.View, key);
        var node = ViewValidation.Find(view.View, nodeKey) ?? throw new ActivationRefusedException(ActivationRefusedException.UnknownNode);
        if (node.TryGetProperty("enabled", out var enabled) && enabled.ValueKind == JsonValueKind.False) { throw new ActivationRefusedException("control.disabled"); }
        if (node.TryGetProperty("resolve", out var resolve) && resolve.ValueKind == JsonValueKind.Object)
        {
            throw new UnauthorizedAccessException("Only the OS confirmation inbox can answer a confirmation.");
        }
        if (!ScreenTreeHelpers.IsIntent(node))
        {
            var command = view.CommandAt(nodeKey);
            var args = value is null ? command.Args : ViewArgs.WithValue(command.Args, value);
            var through = ScreenTreeHelpers.Through(path, command);
            await ResolveNeuron<IScreen>(screen.Id).Dispatch(command with { Target = through, Args = args });
            if (string.Equals(screen.Id.Type, UIVocabulary.ViewType, StringComparison.Ordinal)
                && (string.IsNullOrEmpty(through) || string.Equals(through, ".", StringComparison.Ordinal))
                && screen.Id.Key.Split('/') is ["apps", var appSlug, ..]
                && IntoChat.Sdk.Sandbox.Primitives.AppRef.TryOf(new BrainId(brainId), appSlug, out var appRef))
            {
                await AppSignalDispatchBarrier.WaitPendingAsync(appRef.Key);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Acting on '{Key}' of '{AppId}' failed.")]
    private static partial void WarnActingFailed(ILogger logger, Exception exception, string key, string appId);
}

[GenerateSerializer, Alias("ui.screen-directory-state")]
internal sealed partial record ScreenDirectoryState;
