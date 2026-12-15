using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Confirmation;
using DigitalBrain.Contracts;
using DigitalBrain.Errors;
using DigitalBrain.Neurons;
using DigitalBrain.Operations;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.State;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Flutter.Views;
using IntoChat.OS.Modules.Flutter.Workspace;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Flutter.Screens;

/// <summary>
/// Unified screen gateway neuron for listing, reading and acting on UI across built-in apps and runtime units.
/// </summary>
[Neuron(IScreenDirectory.TypeName, State = "screens")]
[DigitalBrain.Access.OwnerSurface]
internal sealed partial class ScreenDirectoryNeuron(
    INeuronProxies? proxies = null,
    ILogger<ScreenDirectoryNeuron>? logger = null,
    IScreenTargetResolver? targetResolver = null)
    : UiNeuron<ScreenDirectoryState>, IScreenDirectory
{
    private readonly string? _brainOverride;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<ScreenDirectoryNeuron>.Instance;

    private ScreenTreeNavigator Navigator => new(
        ResolveNeuron<IScreen>,
        brain => ResolveNeuron<IApprovals>(IApprovals.Key(brain)),
        brain => ResolveNeuron<IConfirmationInbox>(IConfirmationInbox.Key(brain)),
        targetResolver,
        _logger);

    internal ScreenDirectoryNeuron(
        INeuronProxies? proxies,
        string? brainOverride,
        ILogger<ScreenDirectoryNeuron>? logger = null,
        IScreenTargetResolver? targetResolver = null)
        : this(proxies, logger, targetResolver)
        => _brainOverride = brainOverride;

    private string BrainId => _brainOverride ?? Id.Brain.Value;

    private bool UseDirectContextGet => _brainOverride is null && (proxies is null || proxies.GetType().Name.Contains("Orleans", StringComparison.Ordinal));
    private T ResolveNeuron<T>(NeuronId id) where T : class => UseDirectContextGet ? Get<T>(id) : (proxies?.Get<T>(id) ?? Get<T>(id));
    private T ResolveNeuron<T>(string key) where T : class => ResolveNeuron<T>(PlainNeuronContracts.IdOf(typeof(T), key));

    // A contained read failure is reported as an observable fault on the brain's signal log; the directory still
    // builds what it can from the neurons that answered. A fault that cannot publish is logged, never thrown.
    private async Task Faulted(string operation, Exception error)
    {
        var detail = error.Message.Length > 500 ? error.Message[..500] : error.Message;
        try
        {
            await Publish(new OperationFaulted(operation, "screen.directory.read", Retryable: true, detail)).ConfigureAwait(true);
        }
        catch (Exception publishError) when (publishError is not OperationCanceledException and not OutOfMemoryException)
        {
            Warn_publishing_fault(_logger, publishError, operation);
        }
    }

    [DigitalBrain.Contracts.ReadOnlyCall]
    public async Task<ScreenSummary[]> List()
    {
        var brainId = BrainId;
        var summaries = new Dictionary<string, ScreenSummary>(StringComparer.OrdinalIgnoreCase);

        // 1. Read Workspace
        WorkspaceState? ws = null;
        try
        {
            ws = await ResolveNeuron<IWorkspace>(IWorkspace.Key(brainId)).Read();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Warn_Workspace_could_not_be_read_for_scre(_logger, ex);
            await Faulted("screen.directory.workspace", ex).ConfigureAwait(true);
        }

        // 2. Read Pending Approvals count by app / subject
        var pendingApprovalsByApp = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var approvalsNeuron = ResolveNeuron<IApprovals>(IApprovals.Key(brainId));
            var pendingList = await approvalsNeuron.Pending();
            foreach (var app in pendingList)
            {
                var targetApp = string.IsNullOrEmpty(app.Subject) ? "confirmations" : app.Subject;
                pendingApprovalsByApp[targetApp] = pendingApprovalsByApp.GetValueOrDefault(targetApp) + 1;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Warn_IApprovals_could_not_be_read_for_scr(_logger, ex);
            await Faulted("screen.directory.approvals", ex).ConfigureAwait(true);
            try
            {
                var inbox = await ResolveNeuron<IConfirmationInbox>(IConfirmationInbox.Key(brainId)).Read();
                if (inbox.Pending.Length > 0)
                {
                    pendingApprovalsByApp["confirmations"] = inbox.Pending.Length;
                }
            }
            catch (Exception inboxEx) when (inboxEx is not OperationCanceledException)
            {
                Warn_IConfirmationInbox_could_not_be_read(_logger, inboxEx);
                await Faulted("screen.directory.confirmation-inbox", inboxEx).ConfigureAwait(true);
            }
        }

        // 3. Process open views from workspace
        if (ws is not null)
        {
            foreach (var view in ws.OpenViews ?? [])
            {
                if (string.IsNullOrWhiteSpace(view.Id)) { continue; }
                var appId = ScreenViewResolver.NormalizeAppId(brainId, view.App);
                var isFocused = string.Equals(view.Id, ws.FocusedViewId, StringComparison.Ordinal)
                    || string.Equals(appId, ws.FocusedViewId, StringComparison.OrdinalIgnoreCase);
                var pendingCount = pendingApprovalsByApp.GetValueOrDefault(appId, 0);

                var title = ScreenTreeNavigator.FormatTitle(appId);
                summaries[appId] = new ScreenSummary(
                    AppId: appId,
                    Title: title,
                    Kind: view.Variant.Length > 0 ? view.Variant : "app",
                    OpenInWorkspace: true,
                    Focused: isFocused,
                    PendingApprovals: pendingCount,
                    InstanceId: view.Id);
            }
        }

        // 4. Derive shipped and installed apps from the brain's app catalog (IAppStore). A store that is
        // absent or fails contributes no apps: an unreadable catalog is not a catalog, so nothing is guessed.
        IReadOnlyList<GalleryEntry>? catalogEntries = null;
        try
        {
            catalogEntries = await ResolveNeuron<IAppStore>(IAppStore.Key(brainId)).List();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Warn_IAppStore_could_not_be_read_for_scre(_logger, ex);
            await Faulted("screen.directory.app-store", ex).ConfigureAwait(true);
        }

        if (catalogEntries is { Count: > 0 })
        {
            foreach (var entry in catalogEntries)
            {
                if (!string.Equals(entry.Kind, "app", StringComparison.OrdinalIgnoreCase)
                    || string.IsNullOrWhiteSpace(entry.Name))
                {
                    continue;
                }
                var appId = ScreenViewResolver.NormalizeAppId(brainId, entry.InstalledName ?? entry.Name);
                if (!summaries.ContainsKey(appId))
                {
                    var pendingCount = pendingApprovalsByApp.GetValueOrDefault(appId, 0);
                    summaries[appId] = new ScreenSummary(
                        AppId: appId,
                        Title: string.IsNullOrWhiteSpace(entry.Title) ? ScreenTreeNavigator.FormatTitle(appId) : entry.Title,
                        Kind: "app",
                        OpenInWorkspace: false,
                        Focused: false,
                        PendingApprovals: pendingCount,
                        InstanceId: "main");
                }
            }
        }

        if (!summaries.ContainsKey("confirmations"))
        {
            var confPending = pendingApprovalsByApp.Values.Sum();
            summaries["confirmations"] = new ScreenSummary(
                AppId: "confirmations",
                Title: "Confirmations",
                Kind: "surface",
                OpenInWorkspace: false,
                Focused: false,
                PendingApprovals: confPending,
                InstanceId: "main");
        }

        return [.. summaries.Values];
    }

    [DigitalBrain.Contracts.ReadOnlyCall]
    public async Task<ScreenSnapshot?> Read(string appId, string instanceId = "main")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        var brainId = BrainId;
        var normalizedApp = ScreenViewResolver.NormalizeAppId(brainId, appId);

        long generation = 1L;
        string resolvedKind = "app";
        View? viewObject = null;
        JsonElement? viewJson = null;

        ResolvedScreen? resolved = DigitalBrain.BrainId.IsValid(brainId)
            ? await ScreenViewResolver.ResolveAsync(new BrainId(brainId), normalizedApp, targetResolver, hosted: null)
            : null;

        if (resolved?.Kind == ScreenResolutionKind.Confirmation || normalizedApp == "confirmations")
        {
            try
            {
                var inbox = await ResolveNeuron<IConfirmationInbox>(IConfirmationInbox.Key(brainId)).Read();
                viewObject = ConfirmationView.Render(inbox, Context.Caller, brainId);
                generation = 1L;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Warn_ConfirmationView_render_failed(_logger, ex);
                await Faulted("screen.directory.confirmations", ex).ConfigureAwait(true);
            }
        }

        if (viewObject is null
            && resolved is { Kind: ScreenResolutionKind.Screen, ScreenId: { } resolvedScreenId }
            && (!UseDirectContextGet || Implements<IScreen>(resolvedScreenId)))
        {
            try
            {
                var screen = ResolveNeuron<IScreen>(resolvedScreenId);
                var pub = await screen.Read();
                if (pub is null && !resolved.IsAgentApp)
                {
                    var appPrefix = resolvedScreenId.Type.StartsWith("app.", StringComparison.Ordinal) ? resolvedScreenId.Type[4..] : resolvedScreenId.Type;
                    await screen.Request($"{appPrefix}.open", ScreenTreeNavigator.EmptyObject);
                    pub = await screen.Read();
                }
                if (pub is not null)
                {
                    generation = pub.Generation;
                    viewJson = ChildKeys.Hide(await Navigator.InlineChildrenAsync(pub.View));
                    if (resolved.IsAgentApp)
                    {
                        resolvedKind = IScreenTargetResolver.AgentAppKind;
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Warn_IScreen_read_failed(_logger, ex);
                await Faulted("screen.directory.screen", ex).ConfigureAwait(true);
            }
        }

        if (viewObject is null && viewJson is null)
        {
            // Try IView: {brainId}/apps/{normalizedApp}/view or appId
            try
            {
                var viewName = appId.Contains('/') ? appId : IntoChat.OS.Host.Primitives.AppRef.Of(new BrainId(brainId), normalizedApp).ViewKey;
                var pub = await ResolveNeuron<IView>(viewName).Read();
                if (pub is not null)
                {
                    generation = pub.Generation;
                    viewJson = ChildKeys.Hide(pub.View);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Warn_IView_read_failed(_logger, ex);
                await Faulted("screen.directory.view", ex).ConfigureAwait(true);
            }
        }

        if (viewObject is null && viewJson is null)
        {
            // Try runtime unit IViewReader at {brainId}/{normalizedApp}/default when hosted
            try
            {
                var unitNeuronId = new NeuronId(new BrainId(brainId), normalizedApp, "default");
                if (!UseDirectContextGet || Implements<IViewReader>(unitNeuronId))
                {
                    var unitView = await ResolveNeuron<IViewReader>(unitNeuronId).Read(normalizedApp);
                    if (unitView is not null)
                    {
                        generation = unitView.Generation;
                        viewJson = ChildKeys.Hide(unitView.View);
                        resolvedKind = "unit";
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Warn_IViewReader_read_failed(_logger, ex);
                await Faulted("screen.directory.view-reader", ex).ConfigureAwait(true);
            }
        }

        if (viewObject is null && viewJson is null)
        {
            try
            {
                var installs = ResolveNeuron<IInstalls>(new NeuronId(new BrainId(brainId), "synapse.installs", "default"));
                var isPending = (await installs.Pending(CancellationToken.None)).Any(p => string.Equals(p.Alias, normalizedApp, StringComparison.Ordinal));
                var isInstalled = isPending || await installs.Describe(normalizedApp, CancellationToken.None) is not null;
                if (isInstalled)
                {
                    var unitApprovals = await Navigator.ExtractApprovalsAsync(brainId, normalizedApp, null);
                    return new ScreenSnapshot(
                        AppId: normalizedApp,
                        InstanceId: instanceId,
                        Title: ScreenTreeNavigator.FormatTitle(normalizedApp),
                        Kind: "unit",
                        Generation: 0L,
                        View: null,
                        Controls: [],
                        PendingApprovals: unitApprovals);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Warn_IInstalls_check_for_runtime_unit_fai(_logger, ex);
                await Faulted("screen.directory.installs", ex).ConfigureAwait(true);
            }
        }

        if (viewObject is not null && viewJson is null)
        {
            try
            {
                var serialized = ViewValidation.Serialize(viewObject);
                viewJson = ViewValidation.Parse(serialized);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Warn_View_serialization_failed(_logger, ex);
                await Faulted("screen.directory.view-serialize", ex).ConfigureAwait(true);
            }
        }

        if (viewObject is null && viewJson is null)
        {
            // Fallback: check if IApp exists and auto-open it on first screen read
            try
            {
                var appKey = IntoChat.OS.Host.Primitives.AppRef.Of(new BrainId(brainId), normalizedApp).Key;
                var appNeuron = ResolveNeuron<IApp>(appKey);
                var app = await appNeuron.Read();
                if (app is not null && !string.IsNullOrWhiteSpace(app.Manifest.Title))
                {
                    try
                    {
                        await appNeuron.Request("open", "{}");
                        var viewName = appId.Contains('/') ? appId : IntoChat.OS.Host.Primitives.AppRef.Of(new BrainId(brainId), normalizedApp).ViewKey;
                        var pub = await ResolveNeuron<IView>(viewName).Read();
                        if (pub is not null)
                        {
                            generation = pub.Generation;
                            viewJson = ChildKeys.Hide(pub.View);
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        Warn_IApp_auto_open_failed(_logger, ex);
                        await Faulted("screen.directory.app-open", ex).ConfigureAwait(true);
                    }

                    if (viewJson is null)
                    {
                        return new ScreenSnapshot(
                            AppId: normalizedApp,
                            InstanceId: instanceId,
                            Title: app.Manifest.Title,
                            Kind: "app",
                            Generation: 0L,
                            View: null,
                            Controls: [],
                            PendingApprovals: []);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Warn_IApp_read_failed(_logger, ex);
                await Faulted("screen.directory.app", ex).ConfigureAwait(true);
            }
            if (viewJson is null)
            {
                return null;
            }
        }

        if (viewObject is null && viewJson is { } rawView)
        {
            try
            {
                viewObject = rawView.Deserialize(ShellUiJsonContext.Default.View);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Warn_View_deserialization_failed(_logger, ex);
                await Faulted("screen.directory.view-deserialize", ex).ConfigureAwait(true);
            }
        }

        var controls = ScreenTreeNavigator.ExtractNodes(viewJson);
        var pendingApprovals = await Navigator.ExtractApprovalsAsync(brainId, normalizedApp, viewJson);

        return new ScreenSnapshot(
            AppId: normalizedApp,
            InstanceId: instanceId,
            Title: ScreenTreeNavigator.FormatTitle(normalizedApp),
            Kind: resolvedKind,
            Generation: generation,
            View: viewObject,
            Controls: controls,
            PendingApprovals: pendingApprovals);
    }

    // An agent acts by key: the node at the key path of the view it read ("key" on the screen, "slot/key" on a child) names a
    // command, which goes to the top-level screen's Dispatch with the child path as its target, so a child is reached only through
    // its parent and the parent's gates. A generation, when given, must be the one the agent read.
    public async Task<ScreenActionResult> Act(string appId, string key, string? value = null, long? generation = null, string instanceId = "main")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        var brainId = BrainId;
        var normalizedApp = ScreenViewResolver.NormalizeAppId(brainId, appId);

        var current = await Read(appId, instanceId);
        if (current is null)
        {
            return new ScreenActionResult(false, $"Screen for app '{appId}' not found.");
        }

        try
        {
            if (generation is { } seen && seen != current.Generation) { throw new ActivationRefusedException(ActivationRefusedException.Stale); }
            var nav = Navigator;
            var screen = await nav.TopScreenAsync(brainId, appId, normalizedApp, current.Kind)
                ?? throw new ActivationRefusedException(ActivationRefusedException.UnknownNode);
            var (path, view, nodeKey) = await nav.NodeViewAsync(screen.Id, screen.View, key);
            var node = ViewValidation.Find(view.View, nodeKey) ?? throw new ActivationRefusedException(ActivationRefusedException.UnknownNode);
            if (node.TryGetProperty("enabled", out var enabled) && enabled.ValueKind == JsonValueKind.False)
            {
                throw new ActivationRefusedException(ControlProps.Disabled);
            }
            if (node.TryGetProperty("resolve", out var resolve) && resolve.ValueKind == JsonValueKind.Object)
            {
                throw new UnauthorizedAccessException("Only the OS confirmation inbox can answer a confirmation.");
            }
            // An intent is the client's to perform: no screen hears it.
            if (!ScreenTreeNavigator.IsIntent(node))
            {
                var command = view.CommandAt(nodeKey);
                var args = value is null ? command.Args : ViewArgs.WithValue(command.Args, value);
                await ResolveNeuron<IScreen>(screen.Id).Dispatch(command with { Target = ScreenTreeNavigator.Through(path, command), Args = args });
            }
            return new ScreenActionResult(true, "Action accepted.", await Read(appId, instanceId));
        }
        catch (ActivationRefusedException refused)
        {
            return new ScreenActionResult(false, $"Action refused: {refused.Reason}");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or StaleActionException or ArgumentException)
        {
            return new ScreenActionResult(false, ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Warn_Acting_on_of_failed(_logger, ex, key, appId);
            await Faulted("screen.directory.act", ex).ConfigureAwait(true);
            return new ScreenActionResult(false, ex.Message);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "publishing {operation} fault")]
    private static partial void Warn_publishing_fault(ILogger logger, Exception exception, string operation);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Workspace could not be read for screen directory.")]
    private static partial void Warn_Workspace_could_not_be_read_for_scre(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "IApprovals could not be read for screen directory.")]
    private static partial void Warn_IApprovals_could_not_be_read_for_scr(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "IConfirmationInbox could not be read for screen directory.")]
    private static partial void Warn_IConfirmationInbox_could_not_be_read(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "IAppStore could not be read for screen directory.")]
    private static partial void Warn_IAppStore_could_not_be_read_for_scre(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "ConfirmationView render failed.")]
    private static partial void Warn_ConfirmationView_render_failed(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "IScreen read failed.")]
    private static partial void Warn_IScreen_read_failed(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "IView read failed.")]
    private static partial void Warn_IView_read_failed(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "IViewReader read failed.")]
    private static partial void Warn_IViewReader_read_failed(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "IInstalls check for runtime unit failed.")]
    private static partial void Warn_IInstalls_check_for_runtime_unit_fai(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "View serialization failed.")]
    private static partial void Warn_View_serialization_failed(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "IApp auto-open failed.")]
    private static partial void Warn_IApp_auto_open_failed(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "IApp read failed.")]
    private static partial void Warn_IApp_read_failed(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "View deserialization failed.")]
    private static partial void Warn_View_deserialization_failed(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Acting on '{key}' of '{appId}' failed.")]
    private static partial void Warn_Acting_on_of_failed(ILogger logger, Exception exception, string key, string appId);
}

[GenerateSerializer, Alias("ui.screen-directory-state")]
[ExportableState]
// Holds nothing now. Id(0) was ResolvedApprovals, the ids the deleted screen approve route had answered; stored state that still
// carries it reads with the field skipped (the inbox is the one record of an answer). Do not reuse Id(0).
internal sealed partial record ScreenDirectoryState;
