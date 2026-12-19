using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Confirmation;
using DigitalBrain.Contracts;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Flutter.Views;
using IntoChat.OS.Modules.Flutter.Workspace;
using Microsoft.Extensions.Logging;
using HostAppRef = IntoChat.OS.Host.Primitives.AppRef;

namespace IntoChat.OS.Modules.Flutter.Screens;

internal sealed partial class ScreenDirectoryReadHelpers(
    Func<NeuronId, IScreen> resolveScreen,
    Func<string, IView> resolveView,
    Func<NeuronId, IViewReader> resolveViewReader,
    Func<NeuronId, IInstalls> resolveInstalls,
    Func<string, IApp> resolveApp,
    Func<NeuronId, Type, bool> isDirectImplemented,
    ScreenTreeNavigator navigator,
    Func<string, Exception, Task> faulted,
    ILogger? logger)
{
    public static void MergeWorkspaceViews(string brainId, WorkspaceState? ws, Dictionary<string, int> pending, Dictionary<string, ScreenSummary> summaries)
    {
        if (ws is null) { return; }
        foreach (var view in ws.OpenViews ?? [])
        {
            if (string.IsNullOrWhiteSpace(view.Id)) { continue; }
            var appId = ScreenViewResolver.NormalizeAppId(brainId, view.App);
            var isFocused = string.Equals(view.Id, ws.FocusedViewId, StringComparison.Ordinal)
                || string.Equals(appId, ws.FocusedViewId, StringComparison.OrdinalIgnoreCase);
            summaries[appId] = new ScreenSummary(
                appId, ScreenTreeNavigator.FormatTitle(appId),
                view.Variant.Length > 0 ? view.Variant : "app",
                true, isFocused, pending.GetValueOrDefault(appId, 0), view.Id);
        }
    }

    public static void MergeCatalogEntries(string brainId, IReadOnlyList<GalleryEntry>? catalogEntries, Dictionary<string, int> pending, Dictionary<string, ScreenSummary> summaries)
    {
        if (catalogEntries is not { Count: > 0 }) { return; }
        foreach (var entry in catalogEntries)
        {
            if (!string.Equals(entry.Kind, "app", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(entry.Name)) { continue; }
            var appId = ScreenViewResolver.NormalizeAppId(brainId, entry.InstalledName ?? entry.Name);
            if (!summaries.ContainsKey(appId))
            {
                summaries[appId] = new ScreenSummary(
                    appId, string.IsNullOrWhiteSpace(entry.Title) ? ScreenTreeNavigator.FormatTitle(appId) : entry.Title,
                    "app", false, false, pending.GetValueOrDefault(appId, 0), "main");
            }
        }
    }

    public async Task<(View? View, JsonElement? Json, long Generation, string Kind)> TryReadConfirmationOrScreenAsync(
        string brainId, string normalizedApp, ResolvedScreen? resolved, Func<IConfirmationInbox> getInbox, Caller? caller)
    {
        View? viewObject = null;
        JsonElement? viewJson = null;
        var generation = 1L;
        var resolvedKind = "app";

        if (resolved?.Kind == ScreenResolutionKind.Confirmation || normalizedApp == "confirmations")
        {
            try { viewObject = ConfirmationView.Render(await getInbox().Read(), caller, brainId); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (logger is not null) { WarnConfirmationRenderFailed(logger, ex); }
                await faulted("screen.directory.confirmations", ex).ConfigureAwait(true);
            }
        }

        if (viewObject is null && resolved is { Kind: ScreenResolutionKind.Screen, ScreenId: { } screenId } && isDirectImplemented(screenId, typeof(IScreen)))
        {
            (viewJson, generation, resolvedKind) = await ReadHostedScreenAsync(resolved, screenId, resolvedKind);
        }
        return (viewObject, viewJson, generation, resolvedKind);
    }

    public async Task<(JsonElement? Json, long Generation)> TryReadViewAsync(string brainId, string appId, string normalizedApp, long generation)
    {
        try
        {
            var viewName = appId.Contains('/') ? appId : HostAppRef.Of(new BrainId(brainId), normalizedApp).ViewKey;
            if (await resolveView(viewName).Read() is { } pub) { return (ChildKeys.Hide(pub.View), pub.Generation); }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnViewReadFailed(logger, ex); }
            await faulted("screen.directory.view", ex).ConfigureAwait(true);
        }
        return (null, generation);
    }

    public async Task<(JsonElement? Json, long Generation, string Kind)> TryReadUnitViewReaderAsync(
        string brainId, string normalizedApp, long generation, string kind)
    {
        try
        {
            var unitNeuronId = new NeuronId(new BrainId(brainId), normalizedApp, "default");
            if (isDirectImplemented(unitNeuronId, typeof(IViewReader)) && await resolveViewReader(unitNeuronId).Read(normalizedApp) is { } unitView)
            {
                return (ChildKeys.Hide(unitView.View), unitView.Generation, "unit");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnViewReaderFailed(logger, ex); }
            await faulted("screen.directory.view-reader", ex).ConfigureAwait(true);
        }
        return (null, generation, kind);
    }

    public async Task<ScreenSnapshot?> TryReadPendingInstallSnapshotAsync(string brainId, string normalizedApp, string instanceId)
    {
        try
        {
            var installs = resolveInstalls(new NeuronId(new BrainId(brainId), "synapse.installs", "default"));
            var isPending = (await installs.Pending(CancellationToken.None)).Any(p => string.Equals(p.Alias, normalizedApp, StringComparison.Ordinal));
            if (isPending || await installs.Describe(normalizedApp, CancellationToken.None) is not null)
            {
                var unitApprovals = await navigator.ExtractApprovalsAsync(brainId, normalizedApp, null);
                return new ScreenSnapshot(normalizedApp, instanceId, ScreenTreeNavigator.FormatTitle(normalizedApp), "unit", 0L, null, [], unitApprovals);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnInstallsCheckFailed(logger, ex); }
            await faulted("screen.directory.installs", ex).ConfigureAwait(true);
        }
        return null;
    }

    public async Task<(JsonElement? Json, long Generation, ScreenSnapshot? EarlyReturn)> TryAutoOpenAppFallbackAsync(
        string brainId, string appId, string normalizedApp, string instanceId, long generation)
    {
        try
        {
            var appKey = HostAppRef.Of(new BrainId(brainId), normalizedApp).Key;
            var appNeuron = resolveApp(appKey);
            var app = await appNeuron.Read();
            if (app is null || string.IsNullOrWhiteSpace(app.Manifest.Title)) { return (null, generation, null); }

            var (viewJson, gen) = await AutoOpenAppAsync(brainId, appId, normalizedApp, appNeuron, generation);
            if (viewJson is null) { return (null, gen, new ScreenSnapshot(normalizedApp, instanceId, app.Manifest.Title, "app", 0L, null, [], [])); }
            return (viewJson, gen, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnAppReadFailed(logger, ex); }
            await faulted("screen.directory.app", ex).ConfigureAwait(true);
            return (null, generation, null);
        }
    }

    private async Task<(JsonElement? Json, long Generation, string Kind)> ReadHostedScreenAsync(ResolvedScreen resolved, NeuronId screenId, string kind)
    {
        try
        {
            var screen = resolveScreen(screenId);
            var pub = await screen.Read();
            if (pub is null && !resolved.IsAgentApp)
            {
                var appPrefix = screenId.Type.StartsWith("app.", StringComparison.Ordinal) ? screenId.Type[4..] : screenId.Type;
                await screen.Request($"{appPrefix}.open", ScreenTreeNavigator.EmptyObject);
                pub = await screen.Read();
            }
            if (pub is not null)
            {
                return (ChildKeys.Hide(await navigator.InlineChildrenAsync(pub.View)), pub.Generation,
                    resolved.IsAgentApp ? IScreenTargetResolver.AgentAppKind : kind);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnScreenReadFailed(logger, ex); }
            await faulted("screen.directory.screen", ex).ConfigureAwait(true);
        }
        return (null, 1L, kind);
    }

    private async Task<(JsonElement? Json, long Generation)> AutoOpenAppAsync(
        string brainId, string appId, string normalizedApp, IApp appNeuron, long generation)
    {
        try
        {
            await appNeuron.Request("open", "{}");
            var viewName = appId.Contains('/') ? appId : HostAppRef.Of(new BrainId(brainId), normalizedApp).ViewKey;
            if (await resolveView(viewName).Read() is { } pub) { return (ChildKeys.Hide(pub.View), pub.Generation); }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnAppOpenFailed(logger, ex); }
            await faulted("screen.directory.app-open", ex).ConfigureAwait(true);
        }
        return (null, generation);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "ConfirmationView render failed.")]
    private static partial void WarnConfirmationRenderFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "IScreen read failed.")]
    private static partial void WarnScreenReadFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "IView read failed.")]
    private static partial void WarnViewReadFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "IViewReader read failed.")]
    private static partial void WarnViewReaderFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "IInstalls check for runtime unit failed.")]
    private static partial void WarnInstallsCheckFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "IApp auto-open failed.")]
    private static partial void WarnAppOpenFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "IApp read failed.")]
    private static partial void WarnAppReadFailed(ILogger logger, Exception exception);
}
