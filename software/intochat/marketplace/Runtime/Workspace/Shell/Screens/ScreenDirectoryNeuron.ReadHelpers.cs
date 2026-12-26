using IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Shared;
using IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Views;
using IntoChat.Sdk.UI.Host.Protocol.Screens;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host.Views;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Tools.Confirmation;
using IntoChat.Sdk.Sandbox.Host;
using IntoChat.Sdk.Sandbox.Install;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.Views;
using IntoChat.Sdk.UI.Host.Protocol.Workspace;
using Microsoft.Extensions.Logging;
using HostAppRef = IntoChat.Sdk.Sandbox.Primitives.AppRef;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Screens;

internal sealed partial class ScreenDirectoryNeuron
{
    private static void MergeWorkspaceViews(string brainId, WorkspaceState? ws, Dictionary<string, int> pending, Dictionary<string, ScreenSummary> summaries)
    {
        if (ws is null) { return; }
        foreach (var view in ws.OpenViews ?? [])
        {
            if (string.IsNullOrWhiteSpace(view.Id)) { continue; }
            var appId = ScreenViewResolver.NormalizeAppId(brainId, view.App);
            var isFocused = string.Equals(view.Id, ws.FocusedViewId, StringComparison.Ordinal)
                || string.Equals(appId, ws.FocusedViewId, StringComparison.OrdinalIgnoreCase);
            summaries[appId] = new ScreenSummary(
                appId, ScreenTreeHelpers.FormatTitle(appId),
                view.Variant.Length > 0 ? view.Variant : "app",
                true, isFocused, pending.GetValueOrDefault(appId, 0), view.Id);
        }
    }

    private static void MergeCatalogEntries(string brainId, IReadOnlyList<GalleryEntry>? catalogEntries, Dictionary<string, int> pending, Dictionary<string, ScreenSummary> summaries)
    {
        if (catalogEntries is not { Count: > 0 }) { return; }
        foreach (var entry in catalogEntries)
        {
            if (!string.Equals(entry.Kind, "app", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(entry.Name)) { continue; }
            var appId = ScreenViewResolver.NormalizeAppId(brainId, entry.InstalledName ?? entry.Name);
            if (!summaries.ContainsKey(appId))
            {
                summaries[appId] = new ScreenSummary(
                    appId, string.IsNullOrWhiteSpace(entry.Title) ? ScreenTreeHelpers.FormatTitle(appId) : entry.Title,
                    "app", false, false, pending.GetValueOrDefault(appId, 0), "main");
            }
        }
    }

    private async Task<(View? View, JsonElement? Json, long Generation, string Kind)> TryReadConfirmationOrScreenAsync(
        string brainId, string normalizedApp, ResolvedScreen? resolved, Caller? caller)
    {
        View? viewObject = null;
        JsonElement? viewJson = null;
        var generation = 1L;
        var resolvedKind = "app";

        if (resolved?.Kind == ScreenResolutionKind.Confirmation || normalizedApp == "confirmations")
        {
            try { viewObject = ConfirmationView.Render(await ResolveNeuron<IConfirmations>(IConfirmations.Key(brainId)).Pending(), caller, brainId); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (logger is not null) { WarnConfirmationRenderFailed(logger, ex); }
                await Faulted("screen.directory.confirmations", ex).ConfigureAwait(true);
            }
        }

        if (viewObject is null && resolved is { Kind: ScreenResolutionKind.Screen, ScreenId: { } screenId } && CanResolveContract(screenId, typeof(IScreen)))
        {
            (viewJson, generation, resolvedKind) = await ReadHostedScreenAsync(resolved, screenId, resolvedKind);
        }
        return (viewObject, viewJson, generation, resolvedKind);
    }

    private async Task<(JsonElement? Json, long Generation)> TryReadViewAsync(string brainId, string appId, string normalizedApp, long generation)
    {
        try
        {
            var viewName = appId.Contains('/') ? appId : HostAppRef.Of(new BrainId(brainId), normalizedApp).ViewKey;
            if (await ResolveNeuron<IView>(viewName).Read() is { } pub) { return (ChildKeys.Hide(pub.View), pub.Generation); }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnViewReadFailed(logger, ex); }
            await Faulted("screen.directory.view", ex).ConfigureAwait(true);
        }
        return (null, generation);
    }

    private async Task<(JsonElement? Json, long Generation, string Kind)> TryReadUnitViewReaderAsync(
        string brainId, string normalizedApp, long generation, string kind)
    {
        try
        {
            var unitNeuronId = new NeuronId(new BrainId(brainId), normalizedApp, "default");
            if (CanResolveContract(unitNeuronId, typeof(IViewReader)) && await ResolveNeuron<IViewReader>(unitNeuronId).Read(normalizedApp) is { } unitView)
            {
                return (ChildKeys.Hide(unitView.View), unitView.Generation, "unit");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnViewReaderFailed(logger, ex); }
            await Faulted("screen.directory.view-reader", ex).ConfigureAwait(true);
        }
        return (null, generation, kind);
    }

    private async Task<ScreenSnapshot?> TryReadPendingInstallSnapshotAsync(string brainId, string normalizedApp, string instanceId)
    {
        try
        {
            var installs = ResolveNeuron<IInstalls>(new NeuronId(new BrainId(brainId), "synapse.installs", "default"));
            var isPending = (await installs.Pending(CancellationToken.None)).Any(p => string.Equals(p.Alias, normalizedApp, StringComparison.Ordinal));
            if (isPending || await installs.Describe(normalizedApp, CancellationToken.None) is not null)
            {
                var unitApprovals = await ExtractApprovalsAsync(brainId, normalizedApp, null);
                return new ScreenSnapshot(normalizedApp, instanceId, ScreenTreeHelpers.FormatTitle(normalizedApp), "unit", 0L, null, [], unitApprovals);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnInstallsCheckFailed(logger, ex); }
            await Faulted("screen.directory.installs", ex).ConfigureAwait(true);
        }
        return null;
    }

    private async Task<(JsonElement? Json, long Generation, ScreenSnapshot? EarlyReturn)> TryAutoOpenAppFallbackAsync(
        string brainId, string appId, string normalizedApp, string instanceId, long generation)
    {
        try
        {
            var appKey = HostAppRef.Of(new BrainId(brainId), normalizedApp).Key;
            var appNeuron = ResolveNeuron<IApp>(appKey);
            var app = await appNeuron.Read();
            if (app is null || string.IsNullOrWhiteSpace(app.Manifest.Title)) { return (null, generation, null); }

            var (viewJson, gen) = await AutoOpenAppAsync(brainId, appId, normalizedApp, appNeuron, generation);
            if (viewJson is null) { return (null, gen, new ScreenSnapshot(normalizedApp, instanceId, app.Manifest.Title, "app", 0L, null, [], [])); }
            return (viewJson, gen, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnAppReadFailed(logger, ex); }
            await Faulted("screen.directory.app", ex).ConfigureAwait(true);
            return (null, generation, null);
        }
    }

    private async Task<(JsonElement? Json, long Generation, string Kind)> ReadHostedScreenAsync(ResolvedScreen resolved, NeuronId screenId, string kind)
    {
        try
        {
            var screen = ResolveNeuron<IScreen>(screenId);
            var pub = await screen.Read();
            if (pub is null && !resolved.IsAgentApp)
            {
                var appPrefix = screenId.Type.StartsWith("app.", StringComparison.Ordinal) ? screenId.Type[4..] : screenId.Type;
                await screen.Request($"{appPrefix}.open", ScreenTreeHelpers.EmptyObject);
                pub = await screen.Read();
            }
            if (pub is not null)
            {
                return (ChildKeys.Hide(await InlineChildrenAsync(pub.View)), pub.Generation,
                    resolved.IsAgentApp ? IScreenTargetResolver.AgentAppKind : kind);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnScreenReadFailed(logger, ex); }
            await Faulted("screen.directory.screen", ex).ConfigureAwait(true);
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
            if (await ResolveNeuron<IView>(viewName).Read() is { } pub) { return (ChildKeys.Hide(pub.View), pub.Generation); }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnAppOpenFailed(logger, ex); }
            await Faulted("screen.directory.app-open", ex).ConfigureAwait(true);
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
