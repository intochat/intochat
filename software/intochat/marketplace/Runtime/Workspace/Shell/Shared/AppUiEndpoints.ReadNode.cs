using IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Screens;
using IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Views;
using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.UI.Protocol;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools.Confirmation;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using IntoChat.Host.Kernel;
using IntoChat.Sdk.Orleans.Runtime;
using IntoChat.Sdk.UI.Host.Protocol.Screens;
using IntoChat.Sdk.UI.Host.Views;
using IntoChat.Sdk.UI.Host.Protocol.Viewport;
using IntoChat.Sdk.UI.Views;
using IntoChat.Sdk.UI.Host.Protocol.WebBrowser;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using HostAppRef = IntoChat.Sdk.Sandbox.Primitives.AppRef;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Shared;

internal static partial class AppUiEndpoints
{
    internal static async Task<IResult> ReadNode(
        string kind, string name, INeuronProxies brain, string scope, CancellationToken ct,
        ILogger? logger = null, IHostedAppTypes? hosted = null, Caller? caller = null,
        IScreenTargetResolver? resolver = null, IHostedNeuronTypes? hostedNeurons = null, IResourceGrantStore? grants = null)
    {
        if (kind == UIVocabulary.ConfirmationType)
        {
            if (name != IConfirmations.Key(scope)) { throw new UnauthorizedAccessException(); }
            return OkJson(ConfirmationView.Render(await brain.Get<IConfirmations>(PlainNeuronContracts.IdOf(typeof(IConfirmations), name)).Pending().WaitAsync(ct), caller, scope), WorkspaceJsonContext.Default.View);
        }

        var unit = kind is UIVocabulary.ViewType or "viewport" ? ScreenViewResolver.UnitAlias(scope, name) : null;
        if (unit is null && !ScreenViewResolver.OwnsUi(scope, name))
        {
            return await ReadForeignShareableNodeAsync(kind, name, brain, scope, caller, hostedNeurons, grants, ct);
        }

        var brainId = new BrainId(scope);
        return kind switch
        {
            UIVocabulary.ViewType => await ReadViewNodeAsync(name, unit, brain, brainId, scope, logger, hosted, resolver, hostedNeurons, ct),
            "viewport" => await ReadViewportNodeAsync(name, unit, brain, brainId, scope, logger, hosted, resolver, hostedNeurons, ct),
            UIVocabulary.WebBrowserType => OkJson(await brain.Get<IWebBrowser>(PlainNeuronContracts.IdOf(typeof(IWebBrowser), name)).Read().WaitAsync(ct), WorkspaceJsonContext.Default.WebBrowserView),
            _ => throw new ArgumentException("Unknown app UI kind."),
        };
    }

    private static async Task<IResult> ReadViewportNodeAsync(
        string name, string? unit, INeuronProxies brain, BrainId brainId, string scope, ILogger? logger,
        IHostedAppTypes? hosted, IScreenTargetResolver? resolver, IHostedNeuronTypes? hostedNeurons, CancellationToken ct)
    {
        if (unit is not null)
        {
            var unitView = await ScreenViewResolver.ReadUnitViewAsync(brain, brainId, unit, logger, ct);
            var failing = unitView is null ? null : await brain.Get<IDebuggerReads>(IDebuggerReads.Key(scope)).Failing(unit).WaitAsync(ct);
            return OkJson(
                new UnitViewportResponse(unitView?.Generation ?? 0L, null,
                    unitView is null ? null : new ViewRef(UIVocabulary.ViewType, new NeuronId(brainId, unit, unit).FullKey()), UnitError(unitView, failing)),
                WorkspaceJsonContext.Default.UnitViewportResponse);
        }

        var viewport = await brain.Get<IViewport>(PlainNeuronContracts.IdOf(typeof(IViewport), name)).Read().WaitAsync(ct);
        if (viewport.Target is not { } target)
        {
            return await ReadUntargetedViewportAsync(name, viewport, brain, brainId, scope, logger, hosted, resolver, hostedNeurons, ct);
        }
        return await ReadTargetedViewportAsync(viewport, target, brain, brainId, scope, logger, hosted, resolver, hostedNeurons, ct);
    }

    private static async Task<IResult> ReadUntargetedViewportAsync(
        string name, ViewportState viewport, INeuronProxies brain, BrainId brainId, string scope, ILogger? logger,
        IHostedAppTypes? hosted, IScreenTargetResolver? resolver, IHostedNeuronTypes? hostedNeurons, CancellationToken ct)
    {
        var directViewName = name.EndsWith("/view", StringComparison.Ordinal) ? name : $"{name}/view";
        if (ScreenViewResolver.OwnsUi(scope, directViewName))
        {
            if (ScreenViewResolver.ScreenAlias(scope, directViewName) is not null)
            {
                var directResolved = await ScreenViewResolver.ResolveAsync(brainId, directViewName, resolver, hosted, ct, hostedNeurons);
                if (directResolved is { Kind: ScreenResolutionKind.NotLoaded })
                {
                    return OkJson(new EmptyViewportResponse(viewport.Revision, null, null), WorkspaceJsonContext.Default.EmptyViewportResponse);
                }
                if (directResolved is { Kind: ScreenResolutionKind.Screen, ScreenId: { } directScreenId }
                    && await ScreenViewResolver.TryReadScreenAsync(brain, directScreenId, logger, "Published screen view could not be read.", ct, hostedNeurons) is { } published)
                {
                    return OkJson(new UnitViewportResponse(published.Generation, null, new ViewRef(UIVocabulary.ViewType, directViewName), null), WorkspaceJsonContext.Default.UnitViewportResponse);
                }
            }
            if (await brain.Get<IView>(PlainNeuronContracts.IdOf(typeof(IView), directViewName)).Read().WaitAsync(ct) is { } directView)
            {
                return OkJson(new UnitViewportResponse(directView.Generation, null, new ViewRef(UIVocabulary.ViewType, directViewName), null), WorkspaceJsonContext.Default.UnitViewportResponse);
            }
        }
        return OkJson(new EmptyViewportResponse(viewport.Revision, null, null), WorkspaceJsonContext.Default.EmptyViewportResponse);
    }

    private static async Task<IResult> ReadTargetedViewportAsync(
        ViewportState viewport, IntoChat.Sdk.UI.Host.Protocol.Workspace.WorkspaceViewRef target, INeuronProxies brain, BrainId brainId, string scope, ILogger? logger,
        IHostedAppTypes? hosted, IScreenTargetResolver? resolver, IHostedNeuronTypes? hostedNeurons, CancellationToken ct)
    {
        if (!ScreenViewResolver.OwnsUi(scope, target.App)) { throw new UnauthorizedAccessException(); }
        var appName = HostAppRef.TryParse(brainId, target.App, out var appRef) ? appRef.Name : target.App;
        if (!appName.Contains('/'))
        {
            var resolved = await ScreenViewResolver.ResolveAsync(brainId, appName, resolver, hosted, ct, hostedNeurons);
            if (resolved is { Kind: ScreenResolutionKind.NotLoaded })
            {
                return OkJson(new TargetedViewportResponse(viewport.Revision, viewport.Target, null, "This app is not available in this runtime."), WorkspaceJsonContext.Default.TargetedViewportResponse);
            }
            if (resolved is { Kind: ScreenResolutionKind.Screen, ScreenId: { } screenId }
                && await ScreenViewResolver.TryReadScreenAsync(brain, screenId, logger, "Screen view could not be read.", ct, hostedNeurons) is not null)
            {
                return OkJson(new TargetedViewportResponse(viewport.Revision, viewport.Target, new ViewRef(UIVocabulary.ViewType, HostAppRef.Of(brainId, appName).ViewKey), null), WorkspaceJsonContext.Default.TargetedViewportResponse);
            }
            if (appRef != default && await brain.Get<IView>(PlainNeuronContracts.IdOf(typeof(IView), appRef.ViewKey)).Read().WaitAsync(ct) is not null)
            {
                return OkJson(new TargetedViewportResponse(viewport.Revision, viewport.Target, new ViewRef(UIVocabulary.ViewType, appRef.ViewKey), null), WorkspaceJsonContext.Default.TargetedViewportResponse);
            }
            if (resolved is not { Kind: ScreenResolutionKind.Screen, IsAgentApp: false }
                && await ScreenViewResolver.TryReadUnitReaderAsync(brain, brainId, appName, logger, "Unit view could not be read for viewport.", ct) is not null)
            {
                return OkJson(new TargetedViewportResponse(viewport.Revision, viewport.Target, new ViewRef(UIVocabulary.ViewType, new NeuronId(brainId, "unit", appName).FullKey()), null), WorkspaceJsonContext.Default.TargetedViewportResponse);
            }
        }
        return OkJson(new TargetedViewportResponse(viewport.Revision, viewport.Target, null, "This app has not published this view."), WorkspaceJsonContext.Default.TargetedViewportResponse);
    }

    private static async Task<IResult> ReadViewNodeAsync(
        string name, string? unit, INeuronProxies brain, BrainId brainId, string scope, ILogger? logger,
        IHostedAppTypes? hosted, IScreenTargetResolver? resolver, IHostedNeuronTypes? hostedNeurons, CancellationToken ct)
    {
        if (unit is not null)
        {
            return OkJson(ChildKeys.Hide(await ScreenViewResolver.ReadUnitViewAsync(brain, brainId, unit, logger, ct)), WorkspaceJsonContext.Default.PublishedView);
        }
        if (ScreenViewResolver.ScreenAlias(scope, name) is { } screenAlias)
        {
            var resolved = await ScreenViewResolver.ResolveAsync(brainId, name, resolver, hosted, ct, hostedNeurons);
            if (resolved is { Kind: ScreenResolutionKind.NotLoaded }) { return OkJson(null, WorkspaceJsonContext.Default.PublishedView); }
            if (resolved is { Kind: ScreenResolutionKind.Screen, ScreenId: { } viewScreenId })
            {
                if (await ScreenViewResolver.TryReadScreenAsync(brain, viewScreenId, logger, "Screen view could not be read.", ct, hostedNeurons) is { } published)
                {
                    return OkJson(ChildKeys.Screen(published), WorkspaceJsonContext.Default.PublishedView);
                }
            }
            else if (await brain.Get<IView>(PlainNeuronContracts.IdOf(typeof(IView), name)).Read().WaitAsync(ct) is { } directAppView)
            {
                return OkJson(ChildKeys.Hide(directAppView), WorkspaceJsonContext.Default.PublishedView);
            }

            if (resolved is not { Kind: ScreenResolutionKind.Screen, IsAgentApp: false })
            {
                var candidateUnit = screenAlias.StartsWith("app.", StringComparison.Ordinal) ? screenAlias["app.".Length..] : screenAlias;
                if (await ScreenViewResolver.TryReadUnitReaderAsync(brain, brainId, candidateUnit, logger, "Unit view fallback could not be read.", ct) is { } unitFallback)
                {
                    return OkJson(ChildKeys.Hide(unitFallback), WorkspaceJsonContext.Default.PublishedView);
                }
            }
        }
        return OkJson(ChildKeys.Hide(await brain.Get<IView>(PlainNeuronContracts.IdOf(typeof(IView), name)).Read().WaitAsync(ct)), WorkspaceJsonContext.Default.PublishedView);
    }

    private static async Task<IResult> ReadForeignShareableNodeAsync(
        string kind, string name, INeuronProxies brain, string scope, Caller? caller,
        IHostedNeuronTypes? hostedNeurons, IResourceGrantStore? grants, CancellationToken ct)
    {
        if (!string.Equals(kind, UIVocabulary.ViewType, StringComparison.Ordinal)
            || !TryParseForeignScreenAddress(scope, name, out var foreignBrain, out var foreignType, out var foreignKey))
        {
            throw new UnauthorizedAccessException("The UI belongs to another brain.");
        }

        var guestScreenId = await ResolveGuestShareableScreenAsync(caller, foreignBrain, foreignType, foreignKey, false, hostedNeurons, ct, grants);
        return OkJson(ChildKeys.Screen(await brain.Get<IScreen>(guestScreenId).Read().WaitAsync(ct)), WorkspaceJsonContext.Default.PublishedView);
    }
}
