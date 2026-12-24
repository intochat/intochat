using IntoChat.Confirmation;
using IntoChat.Contracts;
using IntoChat.Errors;
using IntoChat.State;
using IntoChat.Units;
using IntoChat.Modules.Apps.Approvals;
using IntoChat.UI.Protocol.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.UI.Protocol.Screens;

internal interface IScreenDirectoryGrain : IScreenDirectory, IGrainWithStringKey;

[GrainType(IScreenDirectory.TypeName)]
[IntoChat.Access.OwnerSurface]
internal sealed partial class ScreenDirectoryNeuron : UiNeuron<ScreenDirectoryState>, IScreenDirectoryGrain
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
        : this(new IntoChat.UI.InMemoryPersistentState<ScreenDirectoryState>(), proxies, logger, targetResolver)
        => _brainOverride = brainOverride;

    private ScreenTreeNavigator Navigator => new(
        ResolveNeuron<IScreen>,
        brain => ResolveNeuron<IApprovals>(IApprovals.Key(brain)),
        brain => ResolveNeuron<IConfirmations>(IConfirmations.Key(brain)),
        targetResolver,
        logger);

    private ScreenDirectoryReadHelpers Helpers => new(
        ResolveNeuron<IScreen>,
        ResolveNeuron<IView>,
        ResolveNeuron<IViewReader>,
        ResolveNeuron<IInstalls>,
        ResolveNeuron<IApp>,
        CanResolveContract,
        Navigator,
        Faulted,
        logger);

    private string BrainId => _brainOverride ?? Id.Brain.Value;

    private bool UseDirectContextGet => _brainOverride is null && proxies is null;

    private bool CanResolveContract(NeuronId id, Type contract)
    {
        if (!UseDirectContextGet) { return true; }
        if (contract == typeof(IScreen)) { return Implements<IScreen>(id); }
        if (contract == typeof(IViewReader)) { return Implements<IViewReader>(id); }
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
        ScreenDirectoryReadHelpers.MergeWorkspaceViews(brainId, ws, pending, summaries);
        ScreenDirectoryReadHelpers.MergeCatalogEntries(brainId, await TryListAppStoreAsync(brainId), pending, summaries);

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

        var helpers = Helpers;
        var (viewObject, viewJson, generation, kind) = await helpers.TryReadConfirmationOrScreenAsync(
            brainId, normalizedApp, resolved, () => ResolveNeuron<IConfirmations>(IConfirmations.Key(brainId)), Caller);

        if (viewObject is null && viewJson is null) { (viewJson, generation) = await helpers.TryReadViewAsync(brainId, appId, normalizedApp, generation); }
        if (viewObject is null && viewJson is null) { (viewJson, generation, kind) = await helpers.TryReadUnitViewReaderAsync(brainId, normalizedApp, generation, kind); }
        if (viewObject is null && viewJson is null && await helpers.TryReadPendingInstallSnapshotAsync(brainId, normalizedApp, instanceId) is { } unitSnap) { return unitSnap; }
        if (viewObject is not null && viewJson is null) { viewJson = await TrySerializeViewAsync(viewObject); }

        if (viewObject is null && viewJson is null)
        {
            var (fallbackJson, fallbackGen, earlyReturn) = await helpers.TryAutoOpenAppFallbackAsync(brainId, appId, normalizedApp, instanceId, generation);
            if (earlyReturn is not null) { return earlyReturn; }
            if (fallbackJson is null) { return null; }
            (viewJson, generation) = (fallbackJson, fallbackGen);
        }

        if (viewObject is null && viewJson is { } rawView) { viewObject = await TryDeserializeViewAsync(rawView); }
        var controls = ScreenTreeNavigator.ExtractNodes(viewJson);
        var pendingApprovals = await Navigator.ExtractApprovalsAsync(brainId, normalizedApp, viewJson);
        return new ScreenSnapshot(normalizedApp, instanceId, ScreenTreeNavigator.FormatTitle(normalizedApp), kind, generation, viewObject, controls, pendingApprovals);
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
        var nav = Navigator;
        var screen = await nav.TopScreenAsync(brainId, appId, normalizedApp, current.Kind) ?? throw new ActivationRefusedException(ActivationRefusedException.UnknownNode);
        var (path, view, nodeKey) = await nav.NodeViewAsync(screen.Id, screen.View, key);
        var node = ViewValidation.Find(view.View, nodeKey) ?? throw new ActivationRefusedException(ActivationRefusedException.UnknownNode);
        if (node.TryGetProperty("enabled", out var enabled) && enabled.ValueKind == JsonValueKind.False) { throw new ActivationRefusedException("control.disabled"); }
        if (node.TryGetProperty("resolve", out var resolve) && resolve.ValueKind == JsonValueKind.Object)
        {
            throw new UnauthorizedAccessException("Only the OS confirmation inbox can answer a confirmation.");
        }
        if (!ScreenTreeNavigator.IsIntent(node))
        {
            var command = view.CommandAt(nodeKey);
            var args = value is null ? command.Args : ViewArgs.WithValue(command.Args, value);
            var through = ScreenTreeNavigator.Through(path, command);
            await ResolveNeuron<IScreen>(screen.Id).Dispatch(command with { Target = through, Args = args });
            if (string.Equals(screen.Id.Type, UIVocabulary.ViewType, StringComparison.Ordinal)
                && (string.IsNullOrEmpty(through) || string.Equals(through, ".", StringComparison.Ordinal))
                && screen.Id.Key.Split('/') is ["apps", var appSlug, ..]
                && IntoChat.Host.Primitives.AppRef.TryOf(new BrainId(brainId), appSlug, out var appRef))
            {
                await IntoChat.Modules.Apps.AppSignalDispatchBarrier.WaitPendingAsync(appRef.Key);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Acting on '{Key}' of '{AppId}' failed.")]
    private static partial void WarnActingFailed(ILogger logger, Exception exception, string key, string appId);
}

[GenerateSerializer, Alias("ui.screen-directory-state")]
[ExportableState]
internal sealed partial record ScreenDirectoryState;
