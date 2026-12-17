using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Components;
using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Host.Custody.PinVault;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Debugger;
using IntoChat.OS.Modules.Apps.Trace;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Flutter.Screens;
using IntoChat.OS.Modules.Flutter.Viewport;
using IntoChat.OS.Modules.Flutter.Views;
using IntoChat.OS.Modules.Flutter.WebBrowser;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using IntoChat.OS.Runtime;
using IntoChat.OS.UI;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using HostAppRef = IntoChat.OS.Host.Primitives.AppRef;
using HostSafeRelativePath = IntoChat.OS.Host.Primitives.SafeRelativePath;

namespace IntoChat.OS.Modules.Flutter;

internal static class AppUiEndpoints
{
    // Retained for test callers serializing view payloads with the same depth limit as ShellUiJsonContext.
    internal static readonly JsonSerializerOptions ViewJson = new(JsonSerializerDefaults.Web) { MaxDepth = 128 };

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var apps = BrainRouteGroups.Brain(endpoints, "/apps").AddEndpointFilter(ModuleRouteGuard.Guard);
        apps.MapPost("/connect", async ([FromServices] IEnumerable<IUiRootProvider> providers, CancellationToken ct) =>
        {
            var provider = providers.SingleOrDefault();
            return OkJson(
                new ConnectResponse(provider is null ? null : await provider.Connect(ct), provider?.ActivationApp, provider?.ShellMode),
                ShellUiJsonContext.Default.ConnectResponse);
        });
        apps.MapGet("/node", (HttpContext http, string kind, string name, INeuronProxies brain, [FromServices] IEnumerable<IHostedAppTypes> hosted, [FromServices] IEnumerable<IScreenTargetResolver> resolvers, [FromServices] IEnumerable<IHostedNeuronTypes> hostedNeurons, [FromServices] IEnumerable<EdgeAuthority> edges, [FromServices] ILoggerFactory loggerFactory, CancellationToken ct)
            => ReadNode(kind, name, brain, BrainScope.CurrentId(), ct, loggerFactory.CreateLogger(typeof(AppUiEndpoints)), hosted.FirstOrDefault(), HttpCaller.Current(http), resolvers.FirstOrDefault(), hostedNeurons.FirstOrDefault(), edges.FirstOrDefault()));
        apps.MapGet("/{name}/children/{**path}", (HttpContext http, string name, string path, INeuronProxies brain, [FromServices] IEnumerable<IHostedAppTypes> hosted, [FromServices] IEnumerable<IScreenTargetResolver> resolvers, [FromServices] IEnumerable<IHostedNeuronTypes> hostedNeurons, [FromServices] IEnumerable<EdgeAuthority> edges, [FromServices] ILoggerFactory loggerFactory, CancellationToken ct)
            => ReadChild(name, path, brain, BrainScope.CurrentId(), ct, HttpCaller.Current(http), hosted.FirstOrDefault(), loggerFactory.CreateLogger(typeof(AppUiEndpoints)), resolvers.FirstOrDefault(), hostedNeurons.FirstOrDefault(), edges.FirstOrDefault()));
        var brainRoutes = BrainRouteGroups.Brain(endpoints).AddEndpointFilter(ModuleRouteGuard.Guard);
        brainRoutes.MapGet("/apps/desktop/projection", (HttpContext http, INeuronProxies brain, [FromServices] ILoggerFactory loggerFactory, [FromServices] IEnumerable<PinVaultStatusReader> pinVaultReaders, CancellationToken ct)
            => ReadDesktopProjection(brain, BrainScope.CurrentId(), ct, HttpCaller.Current(http), loggerFactory.CreateLogger(typeof(AppUiEndpoints)), pinVaultReaders.FirstOrDefault()))
            .WithMetadata(IntoChat.OS.Modules.Identity.Contracts.Accounts.GuestSurface.Door.Instance);
        brainRoutes.MapPost("/workspace/command", (HttpContext http, WorkspaceCommandRequest input, INeuronProxies brain, CancellationToken ct)
            => ExecuteWorkspaceCommand(input, brain, BrainScope.CurrentId(), ct, HttpCaller.Current(http)));
        brainRoutes.MapGet("/compute", (HttpContext http, INeuronProxies brain, CancellationToken ct)
            => ReadComputeSummary(brain, BrainScope.CurrentId(), ct, HttpCaller.Current(http)));
        brainRoutes.MapPost("/act", (HttpContext http, ActRequest input, INeuronProxies brain, [FromServices] IEnumerable<IHostedAppTypes> hosted, [FromServices] IEnumerable<IScreenTargetResolver> resolvers, [FromServices] IEnumerable<IHostedNeuronTypes> hostedNeurons, [FromServices] IEnumerable<EdgeAuthority> edges, [FromServices] ILoggerFactory loggerFactory, CancellationToken ct)
            => Act(input, brain, BrainScope.CurrentId(), ct, HttpCaller.Current(http), hosted.FirstOrDefault(), loggerFactory.CreateLogger(typeof(AppUiEndpoints)), resolvers.FirstOrDefault(), hostedNeurons.FirstOrDefault(), edges.FirstOrDefault()));
    }

    internal static async Task<IResult> ReadComputeSummary(
        INeuronProxies brain,
        string scope,
        CancellationToken ct,
        DigitalBrain.Access.Caller? caller)
    {
        if (caller?.For?.Principal is not { Length: > 0 })
        {
            throw new UnauthorizedAccessException("Only a signed-in person reads compute usage.");
        }
        if (!BrainId.IsValid(scope) || caller.Brain != new BrainId(scope))
        {
            throw new UnauthorizedAccessException("The compute summary belongs to another brain.");
        }
        var computeId = new NeuronId(new BrainId(scope), "ui.compute", "compute");
        var state = await brain.Get<IntoChat.OS.Modules.Flutter.Compute.ICompute>(computeId).Read().WaitAsync(ct);
        var balance = Math.Max(0L, state.MonthlyBudgetMicros - state.SpentMicros);
        return OkJson(
            new ComputeSummaryResponse(balance, state.SpentMicros, state.Rows ?? []),
            ShellUiJsonContext.Default.ComputeSummaryResponse);
    }

    internal static async Task<IResult> ReadDesktopProjection(
        INeuronProxies brain,
        string scope,
        CancellationToken ct,
        DigitalBrain.Access.Caller? caller,
        ILogger? logger = null,
        PinVaultStatusReader? pinVaultReader = null)
    {
        if (caller?.For?.Principal is not { Length: > 0 })
        {
            throw new UnauthorizedAccessException("Only a signed-in person reads the desktop projection.");
        }
        if (!BrainId.IsValid(scope) || caller.Brain != new BrainId(scope))
        {
            throw new UnauthorizedAccessException("The desktop projection belongs to another brain.");
        }

        var log = logger ?? NullLogger.Instance;
        var brainId = new BrainId(scope);
        AppTile[] tiles = [];
        try
        {
            tiles = await brain.Get<IInstalledApps>(new NeuronId(brainId, "apps.installed", IInstalledApps.DefaultKey)).List().WaitAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogDebug(ex, "Optional IInstalledApps unavailable when projecting shell.");
        }

        IntoChat.OS.Modules.Flutter.Workspace.WorkspaceState? ws = null;
        try
        {
            ws = await brain.Get<IntoChat.OS.Modules.Flutter.Workspace.IWorkspace>(new NeuronId(brainId, IntoChat.OS.Modules.Flutter.Workspace.IWorkspace.Type, "main")).Read().WaitAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogDebug(ex, "Optional IWorkspace unavailable when projecting shell.");
        }

        var stylePreset = "warm-paper";
        var barLayout = "floating-glass";
        try
        {
            var settings = await brain.Get<IUserSettings>(new NeuronId(brainId, "os.settings", "settings")).Read().WaitAsync(ct);
            stylePreset = IntoChat.OS.Modules.Apps.SettingChoices.NormalizeStylePreset(settings.StylePreset);
            barLayout = IntoChat.OS.Modules.Apps.SettingChoices.NormalizeBarLayout(settings.BarLayout);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogDebug(ex, "Optional IUserSettings unavailable when projecting shell.");
        }

        var tilesById = new Dictionary<string, AppTile>(StringComparer.OrdinalIgnoreCase);
        foreach (var tile in tiles) { if (tile is not null && !string.IsNullOrWhiteSpace(tile.Id)) { tilesById.TryAdd(tile.Id, tile); } }

        string TitleFor(string id) => tilesById.TryGetValue(id, out var known) && !string.IsNullOrWhiteSpace(known.Title)
            ? known.Title
            : (string.IsNullOrWhiteSpace(id) ? "App" : char.ToUpperInvariant(id[0]) + id[1..]);

        string AppIdFor(IntoChat.OS.Modules.Flutter.Workspace.WorkspaceViewRef tab)
            => AppAliases.Normalize(IntoChat.OS.Host.Primitives.AppRef.NameOf(scope, tab.App) ?? tab.Id);

        var activeWindows = (ws?.Windows ?? []).Where(static w => w.Tabs is { Length: > 0 }).ToArray();
        var windows = new DesktopWindowProjection[activeWindows.Length];
        for (var i = 0; i < activeWindows.Length; i++)
        {
            var window = activeWindows[i];
            var activeIndex = Math.Max(0, Array.FindIndex(window.Tabs, t => t.Id == window.ActiveTabId));
            var activeTab = window.Tabs[activeIndex];
            var appId = AppIdFor(activeTab);
            var isPinned = (ws?.Pins ?? []).Any(p => string.Equals(p.Id, appId, StringComparison.OrdinalIgnoreCase));
            var isFav = (ws?.Favourites ?? []).Any(f => string.Equals(f.App, activeTab.App, StringComparison.OrdinalIgnoreCase));
            var viewportUri = HostAppRef.Of(brainId, appId).Key;

            var tabs = new DesktopTabProjection[window.Tabs.Length];
            for (var j = 0; j < window.Tabs.Length; j++)
            {
                var tab = window.Tabs[j];
                var tabAppId = AppIdFor(tab);
                tabs[j] = new DesktopTabProjection(tab.Id, tabAppId, TitleFor(tabAppId), Selected: j == activeIndex);
            }

            windows[i] = new DesktopWindowProjection(window.Id, appId, TitleFor(appId), viewportUri, tabs, activeTab.Id, isPinned, isFav);
        }

        var pins = (ws?.Pins ?? [])
            .Select(static p => p.Id?.Trim())
            .Where(static id => !string.IsNullOrWhiteSpace(id))
            .Select(static id => AppAliases.Normalize(id!))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        PinVaultStatusSnapshot? pinVault = null;
        if (pinVaultReader is not null
            && !IntoChat.OS.Modules.Identity.Contracts.Accounts.GuestSurface.Is(caller))
        {
            try
            {
                pinVault = await pinVaultReader.ReadAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogDebug(ex, "Optional PinVaultStatusReader unavailable when projecting shell.");
            }
        }

        var projection = new DesktopShellProjection(
            Windows: windows,
            FocusedViewId: ws?.FocusedViewId,
            Pins: pins,
            Tiles: tiles,
            OpenWidgets: [],
            StylePreset: stylePreset,
            BarLayout: barLayout,
            PinVault: pinVault);

        return OkJson(projection, ShellUiJsonContext.Default.DesktopShellProjection);
    }

    internal static async Task<IResult> ExecuteWorkspaceCommand(
        WorkspaceCommandRequest input,
        INeuronProxies brain,
        string scope,
        CancellationToken ct,
        DigitalBrain.Access.Caller? caller)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (caller?.For?.Principal is not { Length: > 0 })
        {
            throw new UnauthorizedAccessException("Only a signed-in person mutates workspace windows.");
        }
        if (!BrainId.IsValid(scope) || caller.Brain != new BrainId(scope))
        {
            throw new UnauthorizedAccessException("The workspace belongs to another brain.");
        }

        var brainId = new BrainId(scope);
        var ws = brain.Get<IntoChat.OS.Modules.Flutter.Workspace.IWorkspace>(
            new NeuronId(brainId, IntoChat.OS.Modules.Flutter.Workspace.IWorkspace.Type, "main"));
        var op = (input.Operation ?? string.Empty).Trim().ToLowerInvariant();

        try
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    var state = op switch
                    {
                        "open" or "desktop.open" => await ws.OpenWindow(input.AppId ?? "ino").WaitAsync(ct),
                        "settings" or "desktop.settings" => await ws.OpenWindow("settings").WaitAsync(ct),
                        "focus" or "desktop.focus" => await ws.FocusWindow(input.WindowId ?? string.Empty).WaitAsync(ct),
                        "close" or "desktop.close" => await ws.CloseWindow(input.Target ?? input.WindowId ?? string.Empty).WaitAsync(ct),
                        "close-app" or "desktop.close-app" => await CloseAppAsync(ws, brainId, input.AppId, ct),
                        "tab" or "desktop.tab" when input.WindowId is { Length: > 0 } && input.TabIndex is { } idx
                            => await ws.SelectTab(input.WindowId, idx).WaitAsync(ct),
                        "tab" or "desktop.tab" when ParseWindowTabTarget(input.Target, out var parsedWin, out var parsedIdx)
                            => await ws.SelectTab(parsedWin, parsedIdx).WaitAsync(ct),
                        "newtab" or "desktop.newtab" => await ws.NewTab(input.WindowId, input.AppId ?? "ino").WaitAsync(ct),
                        "pin" or "desktop.pin" => await ws.SetPinned(input.AppId ?? string.Empty, input.Pinned ?? true).WaitAsync(ct),
                        "unpin" or "desktop.unpin" => await ws.SetPinned(input.AppId ?? string.Empty, false).WaitAsync(ct),
                        "favourite" or "desktop.favourite" => await ws.ToggleFavourite(input.WindowId ?? string.Empty).WaitAsync(ct),
                        "narrow" or "desktop.narrow" or "widget-open" or "desktop.widget-open" or "widget-close" or "desktop.widget-close" or "auto-arrange" or "desktop.auto-arrange"
                            => await ws.Read().WaitAsync(ct),
                        _ => await ws.Read().WaitAsync(ct),
                    };
                    return OkJson(state, ShellUiJsonContext.Default.WorkspaceState);
                }
                catch (RevisionConflictException) when (attempt < 2)
                {
                    // Retry up to 3 attempts on optimistic concurrency conflict with a fresh revision.
                }
            }

            throw new UnreachableException();
        }
        catch (RevisionConflictException error)
        {
            return ErrorJson(StatusCodes.Status409Conflict, error.Message, "RevisionConflict");
        }
        catch (InvalidOperationException error)
        {
            return ErrorJson(StatusCodes.Status409Conflict, error.Message, "InvalidWorkspaceOperation");
        }
        catch (KeyNotFoundException)
        {
            return ErrorJson(StatusCodes.Status404NotFound, "The requested workspace item was not found.");
        }
        catch (ArgumentException error)
        {
            return ErrorJson(StatusCodes.Status400BadRequest, error.Message);
        }
        catch (Exception error) when (error is TimeoutException or Orleans.Runtime.OrleansException)
        {
            return ErrorJson(StatusCodes.Status503ServiceUnavailable, "The workspace operation timed out. Refresh before retrying.", "TransientUnavailable");
        }
    }

    private static async Task<IntoChat.OS.Modules.Flutter.Workspace.WorkspaceState> CloseAppAsync(
        IntoChat.OS.Modules.Flutter.Workspace.IWorkspace ws,
        BrainId brainId,
        string? rawAppId,
        CancellationToken ct)
    {
        var appKey = ResolveWorkspaceAppKey(brainId, rawAppId);
        var current = await ws.Read().WaitAsync(ct);
        return await ws.Close(appKey, $"close-app-{Guid.NewGuid():N}", current.Revision).WaitAsync(ct);
    }

    private static string ResolveWorkspaceAppKey(BrainId brainId, string? rawAppId)
    {
        var trimmed = (rawAppId ?? string.Empty).Trim();
        if (HostAppRef.TryParse(brainId, trimmed, out var parsed))
        {
            return parsed.Key;
        }
        if (trimmed.StartsWith(HostAppRef.ScreenTypePrefix, StringComparison.Ordinal))
        {
            trimmed = trimmed[HostAppRef.ScreenTypePrefix.Length..];
        }
        return HostAppRef.Of(brainId, trimmed.ToLowerInvariant()).Key;
    }

    private static bool ParseWindowTabTarget(string? raw, out string windowId, out int tabIndex)
    {
        windowId = string.Empty;
        tabIndex = 0;
        if (string.IsNullOrWhiteSpace(raw)) { return false; }
        var slash = raw.LastIndexOf('/');
        if (slash <= 0 || !int.TryParse(raw[(slash + 1)..], out tabIndex)) { return false; }
        windowId = raw[..slash];
        return true;
    }

    // POST /act: one command to a neuron address, the only route a person's action takes onto a screen. The request names a
    // top-level screen: an app ({scope}/apps/{name}: a compiled screen, an agent app, a sandboxed app's view neuron, or the unit of
    // that alias) or a unit ({scope}/{alias}, {scope}/units/{alias}), resolved by ScreenViewResolver; and a target relative to it
    // (".", "key" or a key path "a/b"). The parent owns its children, so a child is reached only through the parent's Dispatch,
    // each hop refusing a key its current view does not show. A raw child id is not a screen name and is refused here.
    // Value is a field's text: it joins the args as "value". Args never name "by": the screen that handles the command stamps the person.
    // A node's client-local intent never comes here: the client performs it from the node.
    // Responses: 200 delivered; 400 a missing or malformed field, args naming "by", or a value the args already declare (checked before the handler runs; a handler's ArgumentException is 422); 409 {reason} a refusal (UnknownChild, NotLoaded, NoChildren);
    // 422 {error} the handler failed (Dispatch awaits it, so a child's failure reaches the client).
    internal static async Task<IResult> Act(ActRequest input, INeuronProxies brain, string scope, CancellationToken ct, DigitalBrain.Access.Caller? caller,
        IHostedAppTypes? hosted = null, ILogger? logger = null, IScreenTargetResolver? resolver = null, IHostedNeuronTypes? hostedNeurons = null, EdgeAuthority? edge = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (caller?.For?.Principal is not { Length: > 0 }) { throw new UnauthorizedAccessException("Only a signed-in person acts on a screen."); }
        if (string.IsNullOrWhiteSpace(input.Neuron) || string.IsNullOrWhiteSpace(input.Target) || string.IsNullOrWhiteSpace(input.Signal))
        {
            return ErrorJson(StatusCodes.Status400BadRequest, "An act names its neuron, target and signal.");
        }
        var unit = ScreenViewResolver.UnitAlias(scope, input.Neuron);
        var isOwnScreen = unit is not null || ScreenViewResolver.ScreenAlias(scope, input.Neuron) is not null;
        NeuronId? foreignGuestScreenId = null;
        if (!isOwnScreen)
        {
            foreignGuestScreenId = TryParseForeignScreenAddress(scope, input.Neuron, out var targetBrain, out var screenType, out var screenKey)
                ? await ResolveGuestShareableScreenAsync(
                    brain, caller, targetBrain, screenType, screenKey, requireEditor: true, hostedNeurons, edge, ct)
                : throw new UnauthorizedAccessException($"{input.Neuron} is not a screen of this brain.");
        }
        JsonElement? args;
        try
        {
            // Only the kernel names who acted (the handling screen stamps "by"), and a field's value never replaces one the command declares.
            ViewArgs.RequireUnreserved(input.Args, input.Value);
            args = input.Value is null ? input.Args : ViewArgs.WithValue(input.Args, input.Value);
        }
        catch (ArgumentException error)
        {
            return ErrorJson(StatusCodes.Status400BadRequest, error.Message);
        }

        NeuronId screenId;
        bool isAgentApp = false;
        if (foreignGuestScreenId is { } guestTarget)
        {
            screenId = guestTarget;
        }
        else
        {
            var resolved = await ScreenViewResolver.ResolveAsync(new BrainId(scope), input.Neuron, resolver, hosted, ct, hostedNeurons);
            if (resolved is { Kind: ScreenResolutionKind.Confirmation })
            {
                throw new UnauthorizedAccessException("A confirmation is answered on its own route, not by a command.");
            }
            if (resolved is { Kind: ScreenResolutionKind.NotLoaded })
            {
                return ErrorJson(StatusCodes.Status409Conflict, $"{input.Neuron} is not loaded.", "NotLoaded");
            }
            if (resolved?.ScreenId is not { } ownScreenId)
            {
                throw new UnauthorizedAccessException($"{input.Neuron} is not a screen of this brain.");
            }
            screenId = ownScreenId;
            isAgentApp = resolved.IsAgentApp;
        }

        var screen = brain.Get<IScreen>(screenId);
        try
        {
            if (isAgentApp)
            {
                var appId = ScreenViewResolver.NormalizeAppId(scope, input.Neuron);
                var openArgs = JsonSerializer.SerializeToElement(new SpecialistOpenPayload(appId), ShellUiJsonContext.Default.SpecialistOpenPayload);
                await screen.Dispatch(new DigitalBrain.UI.Command(".", "ino.open-specialist", openArgs)).WaitAsync(ct);
            }
            await screen.Dispatch(new DigitalBrain.UI.Command(input.Target, input.Signal, args)).WaitAsync(ct);
        }
        catch (ActivationRefusedException refused)
        {
            return ErrorJson(StatusCodes.Status409Conflict, $"{input.Target} of {input.Neuron} refused the command.", refused.Reason);
        }
        catch (Exception error) when (error is not OperationCanceledException and not UnauthorizedAccessException)
        {
            (logger ?? NullLogger.Instance).LogWarning(
                error,
                "Act {Signal} on {Target} of {Neuron} failed.",
                SanitizeLogValue(input.Signal),
                SanitizeLogValue(input.Target),
                SanitizeLogValue(input.Neuron));
            return ErrorJson(StatusCodes.Status422UnprocessableEntity, error.Message, "HandlerFailed");
        }
        return OkJson(new ActDeliveredResponse(true), ShellUiJsonContext.Default.ActDeliveredResponse);
    }

    // GET /apps/{name}/children/{path}: the view of a UI child, reached as /act reaches it: through the top-level screen {scope}/apps/{name}
    // and its child table, one key per hop ("a/b"), never by the child's neuron id (which the response does not carry either: its own
    // children are named by key). Responses: 200 the view; 400 a malformed path; 404 {reason: UnknownChild} a key the view does not show;
    // 409 {reason} the app's host is not loaded (NotLoaded) or another refusal; 422 {reason: HandlerFailed} the read failed
    // (an ArgumentException from the handler included: 400 is only for the path checked before it runs).
    internal static async Task<IResult> ReadChild(string name, string path, INeuronProxies brain, string scope, CancellationToken ct, DigitalBrain.Access.Caller? caller,
        IHostedAppTypes? hosted = null, ILogger? logger = null, IScreenTargetResolver? resolver = null, IHostedNeuronTypes? hostedNeurons = null, EdgeAuthority? edge = null)
    {
        if (caller?.For?.Principal is not { Length: > 0 }) { throw new UnauthorizedAccessException("Only a signed-in person reads a screen."); }
        if (!BrainId.IsValid(scope)) { throw new UnauthorizedAccessException("The screen belongs to another brain."); }
        var brainId = new BrainId(scope);
        if (string.IsNullOrWhiteSpace(path)
            || path.Contains('\\', StringComparison.Ordinal)
            || path.StartsWith("./", StringComparison.Ordinal)
            || !HostSafeRelativePath.TryParse(path, out _))
        {
            return ErrorJson(StatusCodes.Status400BadRequest, "A child path is one or more keys separated by '/'.");
        }

        NeuronId screenId;
        string neuron;
        if (caller.Brain != brainId)
        {
            // Seated cross-brain guests may read child views ONLY on [Shareable] screens they hold an active offer for.
            screenId = await ResolveGuestShareableScreenAsync(
                brain, caller, brainId, name, "default", requireEditor: false, hostedNeurons, edge, ct);
            neuron = screenId.ToString();
        }
        else
        {
            if (!HostAppRef.TryOf(brainId, name, out var appRef) || !ScreenViewResolver.OwnsUi(scope, appRef.ViewKey))
            {
                throw new UnauthorizedAccessException($"{name} is not a screen of this brain.");
            }
            neuron = appRef.Key;
            var alias = ScreenViewResolver.ScreenAlias(scope, neuron) ?? throw new UnauthorizedAccessException($"{neuron} is not a screen of this brain.");
            var resolved = await ScreenViewResolver.ResolveAsync(brainId, neuron, resolver, hosted, ct, hostedNeurons);
            if (resolved is { Kind: ScreenResolutionKind.Screen, ScreenId: { } resolvedId })
            {
                screenId = resolvedId;
            }
            else if (resolved is { Kind: ScreenResolutionKind.NotLoaded }
                || (ScreenViewResolver.AppOf(scope, neuron) is { } appKey && !(hosted?.IsHostLoaded(appKey) ?? true)))
            {
                return ErrorJson(StatusCodes.Status409Conflict, $"{neuron} is not loaded.", "NotLoaded");
            }
            else
            {
                screenId = new NeuronId(brainId, alias, "default");
            }
        }

        try
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    var view = await brain.Get<IScreen>(screenId).ReadChild(path).WaitAsync(ct);
                    return OkJson(ChildKeys.Screen(view), ShellUiJsonContext.Default.PublishedView);
                }
                catch (Exception error) when (attempt == 0 && error is TimeoutException or Orleans.Runtime.OrleansException)
                {
                    await Task.Delay(50, ct);
                }
            }

            throw new UnreachableException();
        }
        catch (ActivationRefusedException refused) when (refused.Reason == ActivationRefusedException.UnknownChild)
        {
            return ErrorJson(StatusCodes.Status404NotFound, $"{neuron} shows no child '{path}'.", refused.Reason);
        }
        catch (ActivationRefusedException refused)
        {
            return ErrorJson(StatusCodes.Status409Conflict, $"{path} of {neuron} refused the read.", refused.Reason);
        }
        catch (Exception error) when (error is TimeoutException or Orleans.Runtime.OrleansException)
        {
            (logger ?? NullLogger.Instance).LogWarning(error, "Transient failure reading child {Path} of {Neuron}.", path, neuron);
            return ErrorJson(StatusCodes.Status503ServiceUnavailable, "The component is temporarily unavailable. Refresh before retrying.", "TransientUnavailable");
        }
        catch (Exception error) when (error is not OperationCanceledException and not UnauthorizedAccessException)
        {
            (logger ?? NullLogger.Instance).LogWarning(error, "Reading child {Path} of {Neuron} failed.", path, neuron);
            return ErrorJson(StatusCodes.Status422UnprocessableEntity, error.Message, "HandlerFailed");
        }
    }

    // Dart mirror: NodeContext.act in ui/lib/src/nodes/node_context.dart.
    internal sealed record ActRequest(string? Neuron, string? Target, string? Signal, JsonElement? Args = null, string? Value = null);

    // GET /apps/node: one app UI node of the caller's brain, by kind.
    internal static async Task<IResult> ReadNode(string kind, string name, INeuronProxies brain, string scope, CancellationToken ct, ILogger? logger = null, IHostedAppTypes? hosted = null, DigitalBrain.Access.Caller? caller = null, IScreenTargetResolver? resolver = null, IHostedNeuronTypes? hostedNeurons = null, EdgeAuthority? edge = null)
    {
        var log = logger ?? NullLogger.Instance;
        if (kind == UIVocabulary.ConfirmationType)
        {
            if (name != IConfirmationInbox.Key(scope)) { throw new UnauthorizedAccessException(); }
            return OkJson(
                ConfirmationView.Render(await brain.Get<IConfirmationInbox>(name).Read().WaitAsync(ct), caller, scope),
                ShellUiJsonContext.Default.View);
        }
        var unit = kind is UIVocabulary.ViewType or "viewport" ? ScreenViewResolver.UnitAlias(scope, name) : null;
        if (unit is null && !ScreenViewResolver.OwnsUi(scope, name))
        {
            return await ReadForeignShareableNodeAsync(kind, name, brain, scope, caller, hostedNeurons, edge, ct);
        }
        var brainId = new BrainId(scope);

        if (kind == "viewport")
        {
            return await ReadViewportNodeAsync(name, unit, brain, brainId, scope, log, hosted, resolver, hostedNeurons, ct);
        }
        if (kind == UIVocabulary.ViewType)
        {
            return await ReadViewNodeAsync(name, unit, brain, brainId, scope, log, hosted, resolver, hostedNeurons, ct);
        }
        return kind switch
        {
            UIVocabulary.WebBrowserType => OkJson(await brain.Get<IWebBrowser>(name).Read().WaitAsync(ct), ShellUiJsonContext.Default.WebBrowserView),
            _ => throw new ArgumentException("Unknown app UI kind.")
        };
    }

    private static async Task<IResult> ReadViewportNodeAsync(
        string name,
        string? unit,
        INeuronProxies brain,
        BrainId brainId,
        string scope,
        ILogger log,
        IHostedAppTypes? hosted,
        IScreenTargetResolver? resolver,
        IHostedNeuronTypes? hostedNeurons,
        CancellationToken ct)
    {
        if (unit is not null)
        {
            var unitView = await ScreenViewResolver.ReadUnitViewAsync(brain, brainId, unit, log, ct);
            var failing = unitView is null ? null : await brain.Get<IDebuggerReads>(IDebuggerReads.Key(scope)).Failing(unit).WaitAsync(ct);
            return OkJson(
                new UnitViewportResponse(
                    unitView?.Generation ?? 0L,
                    Target: null,
                    Root: unitView is null ? null : new ViewRef(UIVocabulary.ViewType, new NeuronId(brainId, unit, unit).FullKey()),
                    Error: UnitError(unitView, failing)),
                ShellUiJsonContext.Default.UnitViewportResponse);
        }

        var viewport = await brain.Get<IViewport>(name).Read().WaitAsync(ct);
        if (viewport.Target is not { } target)
        {
            var directViewName = name.EndsWith("/view", StringComparison.Ordinal) ? name : $"{name}/view";
            if (ScreenViewResolver.OwnsUi(scope, directViewName))
            {
                if (ScreenViewResolver.ScreenAlias(scope, directViewName) is not null)
                {
                    var directResolved = await ScreenViewResolver.ResolveAsync(brainId, directViewName, resolver, hosted, ct, hostedNeurons);
                    if (directResolved is { Kind: ScreenResolutionKind.NotLoaded })
                    {
                        return OkJson(new EmptyViewportResponse(viewport.Revision, Root: null, Error: null), ShellUiJsonContext.Default.EmptyViewportResponse);
                    }
                    if (directResolved is { Kind: ScreenResolutionKind.Screen, ScreenId: { } directScreenId }
                        && await ScreenViewResolver.TryReadScreenAsync(brain, directScreenId, log, "Published screen view could not be read.", ct, hostedNeurons) is { } published)
                    {
                        return OkJson(
                            new UnitViewportResponse(published.Generation, Target: null, Root: new ViewRef(UIVocabulary.ViewType, directViewName), Error: null),
                            ShellUiJsonContext.Default.UnitViewportResponse);
                    }
                }
                var directView = await brain.Get<IView>(directViewName).Read().WaitAsync(ct);
                if (directView is not null)
                {
                    return OkJson(
                        new UnitViewportResponse(directView.Generation, Target: null, Root: new ViewRef(UIVocabulary.ViewType, directViewName), Error: null),
                        ShellUiJsonContext.Default.UnitViewportResponse);
                }
            }
            return OkJson(new EmptyViewportResponse(viewport.Revision, Root: null, Error: null), ShellUiJsonContext.Default.EmptyViewportResponse);
        }

        if (!ScreenViewResolver.OwnsUi(scope, target.App)) { throw new UnauthorizedAccessException(); }
        var appName = HostAppRef.TryParse(brainId, target.App, out var appRef)
            ? appRef.Name
            : target.App;
        if (!appName.Contains('/'))
        {
            var viewportResolved = await ScreenViewResolver.ResolveAsync(brainId, appName, resolver, hosted, ct, hostedNeurons);
            if (viewportResolved is { Kind: ScreenResolutionKind.NotLoaded })
            {
                return OkJson(
                    new TargetedViewportResponse(viewport.Revision, viewport.Target, Root: null, Error: "This app is not available in this runtime."),
                    ShellUiJsonContext.Default.TargetedViewportResponse);
            }
            if (viewportResolved is { Kind: ScreenResolutionKind.Screen, ScreenId: { } viewportScreenId }
                && await ScreenViewResolver.TryReadScreenAsync(brain, viewportScreenId, log, "Screen view could not be read.", ct, hostedNeurons) is not null)
            {
                return OkJson(
                    new TargetedViewportResponse(viewport.Revision, viewport.Target, new ViewRef(UIVocabulary.ViewType, HostAppRef.Of(brainId, appName).ViewKey), Error: null),
                    ShellUiJsonContext.Default.TargetedViewportResponse);
            }
            if (appRef != default && await brain.Get<IView>(appRef.ViewKey).Read().WaitAsync(ct) is not null)
            {
                return OkJson(
                    new TargetedViewportResponse(viewport.Revision, viewport.Target, new ViewRef(UIVocabulary.ViewType, appRef.ViewKey), Error: null),
                    ShellUiJsonContext.Default.TargetedViewportResponse);
            }
            if (viewportResolved is not { Kind: ScreenResolutionKind.Screen, IsAgentApp: false }
                && await ScreenViewResolver.TryReadUnitReaderAsync(brain, brainId, appName, log, "Unit view could not be read for viewport.", ct) is not null)
            {
                return OkJson(
                    new TargetedViewportResponse(viewport.Revision, viewport.Target, new ViewRef(UIVocabulary.ViewType, new NeuronId(brainId, "unit", appName).FullKey()), Error: null),
                    ShellUiJsonContext.Default.TargetedViewportResponse);
            }
        }

        return OkJson(
            new TargetedViewportResponse(viewport.Revision, viewport.Target, Root: null, Error: "This app has not published this view."),
            ShellUiJsonContext.Default.TargetedViewportResponse);
    }

    private static async Task<IResult> ReadViewNodeAsync(
        string name,
        string? unit,
        INeuronProxies brain,
        BrainId brainId,
        string scope,
        ILogger log,
        IHostedAppTypes? hosted,
        IScreenTargetResolver? resolver,
        IHostedNeuronTypes? hostedNeurons,
        CancellationToken ct)
    {
        if (unit is not null)
        {
            var unitView = await ScreenViewResolver.ReadUnitViewAsync(brain, brainId, unit, log, ct);
            return OkJson(ChildKeys.Hide(unitView), ShellUiJsonContext.Default.PublishedView);
        }

        if (ScreenViewResolver.ScreenAlias(scope, name) is { } screenAlias)
        {
            var resolved = await ScreenViewResolver.ResolveAsync(brainId, name, resolver, hosted, ct, hostedNeurons);
            if (resolved is { Kind: ScreenResolutionKind.NotLoaded })
            {
                return OkJson(null, ShellUiJsonContext.Default.PublishedView);
            }
            if (resolved is { Kind: ScreenResolutionKind.Screen, ScreenId: { } viewScreenId })
            {
                if (await ScreenViewResolver.TryReadScreenAsync(brain, viewScreenId, log, "Screen view could not be read.", ct, hostedNeurons) is { } published)
                {
                    return OkJson(ChildKeys.Screen(published), ShellUiJsonContext.Default.PublishedView);
                }
            }
            else if (await brain.Get<IView>(name).Read().WaitAsync(ct) is { } directAppView)
            {
                return OkJson(ChildKeys.Hide(directAppView), ShellUiJsonContext.Default.PublishedView);
            }

            if (resolved is not { Kind: ScreenResolutionKind.Screen, IsAgentApp: false })
            {
                var candidateUnit = screenAlias.StartsWith("app.", StringComparison.Ordinal) ? screenAlias["app.".Length..] : screenAlias;
                if (await ScreenViewResolver.TryReadUnitReaderAsync(brain, brainId, candidateUnit, log, "Unit view fallback could not be read.", ct) is { } unitFallback)
                {
                    return OkJson(ChildKeys.Hide(unitFallback), ShellUiJsonContext.Default.PublishedView);
                }
            }
        }

        return OkJson(ChildKeys.Hide(await brain.Get<IView>(name).Read().WaitAsync(ct)), ShellUiJsonContext.Default.PublishedView);
    }

    private static IResult OkJson<T>(T? value, JsonTypeInfo<T> typeInfo)
        => Results.Json(value, typeInfo, statusCode: StatusCodes.Status200OK);

    private static IResult ErrorJson(int statusCode, string error, string? reason = null)
        => Results.Json(new UiErrorResponse(error, reason), ShellUiJsonContext.Default.UiErrorResponse, statusCode: statusCode);

    internal static string? ScreenAlias(string scope, string name) => ScreenViewResolver.ScreenAlias(scope, name);

    internal static string? UnitAlias(string scope, string name) => ScreenViewResolver.UnitAlias(scope, name);

    internal static bool OwnsUi(string scope, string name) => ScreenViewResolver.OwnsUi(scope, name);

    internal static bool TryParseForeignScreenAddress(
        string scope,
        string address,
        out BrainId targetBrain,
        out string screenType,
        out string screenKey)
    {
        targetBrain = default;
        screenType = string.Empty;
        screenKey = "default";
        if (string.IsNullOrWhiteSpace(address))
        {
            return false;
        }

        var parts = address.Trim().Split('/', StringSplitOptions.RemoveEmptyEntries);
        // Expected: {brain}/apps/{screenType} [/view | /{screenKey} | /{screenKey}/view]
        if (parts.Length < 3 || parts.Length > 5 || !string.Equals(parts[1], "apps", StringComparison.Ordinal))
        {
            return false;
        }

        var rawBrain = parts[0];
        if (!BrainId.IsValid(rawBrain) || string.Equals(rawBrain, scope, StringComparison.Ordinal))
        {
            return false;
        }

        var rawType = parts[2];
        if (!HostSafeRelativePath.TryParse(rawType, out _))
        {
            return false;
        }

        var rawKey = "default";
        if (parts.Length == 4)
        {
            if (!string.Equals(parts[3], "view", StringComparison.Ordinal))
            {
                rawKey = parts[3];
            }
        }
        else if (parts.Length == 5)
        {
            if (!string.Equals(parts[4], "view", StringComparison.Ordinal))
            {
                return false;
            }
            rawKey = parts[3];
        }

        if (!HostSafeRelativePath.TryParse(rawKey, out _))
        {
            return false;
        }

        targetBrain = new BrainId(rawBrain);
        screenType = rawType;
        screenKey = rawKey;
        return true;
    }

    private static string SanitizeLogValue(string? value)
        => string.IsNullOrEmpty(value)
            ? string.Empty
            : value.Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", string.Empty, StringComparison.Ordinal);

    private static async Task<IResult> ReadForeignShareableNodeAsync(
        string kind,
        string name,
        INeuronProxies brain,
        string scope,
        Caller? caller,
        IHostedNeuronTypes? hostedNeurons,
        EdgeAuthority? edge,
        CancellationToken ct)
    {
        if (!string.Equals(kind, UIVocabulary.ViewType, StringComparison.Ordinal)
            || !TryParseForeignScreenAddress(scope, name, out var foreignBrain, out var foreignType, out var foreignKey))
        {
            throw new UnauthorizedAccessException("The UI belongs to another brain.");
        }

        var guestScreenId = await ResolveGuestShareableScreenAsync(
            brain, caller, foreignBrain, foreignType, foreignKey, requireEditor: false, hostedNeurons, edge, ct);
        // Preserve caller identity strictly — zero authority elevation.
        var published = await brain.Get<IScreen>(guestScreenId).Read().WaitAsync(ct);
        return OkJson(ChildKeys.Screen(published), ShellUiJsonContext.Default.PublishedView);
    }

    internal static async Task<NeuronId> ResolveGuestShareableScreenAsync(
        INeuronProxies brain,
        Caller? caller,
        BrainId targetBrain,
        string screenType,
        string screenKey,
        bool requireEditor,
        IHostedNeuronTypes? hostedNeurons,
        EdgeAuthority? edge,
        CancellationToken ct)
    {
        if (caller?.For?.Principal is not { Length: > 0 } || caller.For.Account is not { Length: > 0 } account)
        {
            throw new UnauthorizedAccessException("Only a signed-in person may access a shared mini-app.");
        }

        var normalizedType = screenType.Trim();
        var appPrefixedType = normalizedType.Contains('.', StringComparison.Ordinal) ? normalizedType : "app." + normalizedType;

        if (hostedNeurons is null)
        {
            throw new UnauthorizedAccessException("Hosted neuron type catalog is required to verify [Shareable] cross-brain mini-app access.");
        }

        string resolvedType = normalizedType;
        Type? screenClass = null;
        if (hostedNeurons.TryGetNeuronClass(normalizedType, out var directClass) && directClass is not null)
        {
            screenClass = directClass;
            resolvedType = normalizedType;
        }
        else if (hostedNeurons.TryGetNeuronClass(appPrefixedType, out var prefixedClass) && prefixedClass is not null)
        {
            screenClass = prefixedClass;
            resolvedType = appPrefixedType;
        }

        SharedRoomAgentPolicy.ValidateShareableScreenClass(normalizedType, screenClass, "cross-brain guest access");

        var screenId = new NeuronId(targetBrain, resolvedType, screenKey.Trim());
        Role? offerRole;
        using (edge?.Enter(edge.Kernel(targetBrain)))
        {
            offerRole = await brain.Get<IOffers>(new NeuronId(targetBrain, "component.offers", IOffers.DefaultKey))
                .RoleOf(screenId, account, ct)
                .WaitAsync(ct);
        }

        if (offerRole is null)
        {
            throw new UnauthorizedAccessException($"Caller '{account}' has no active offer for shared mini-app '{screenId}'.");
        }

        if (requireEditor && offerRole != Role.Editor)
        {
            throw new UnauthorizedAccessException($"Caller '{account}' does not have editor permission on shared mini-app '{screenId}'.");
        }

        return screenId;
    }

    internal static string? UnitError(PublishedView? view, TraceEntry? failing)
    {
        if (view is null) { return "This unit has not published a view."; }
        if (failing is null) { return null; }
        try
        {
            using var doc = JsonDocument.Parse(failing.Payload);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                var function = doc.RootElement.TryGetProperty("function", out var fn) && fn.ValueKind == JsonValueKind.String ? fn.GetString() ?? "" : "";
                var dot = function.LastIndexOf('.');
                var method = dot >= 0 ? function[(dot + 1)..] : function;
                var message = doc.RootElement.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String ? msg.GetString() ?? "" : "";
                return method.Length == 0 ? "The last reaction failed." : $"{method} failed: {message}";
            }
            return "The last reaction failed.";
        }
        catch (JsonException)
        {
            return "The last reaction failed.";
        }
    }
}

// An activation's field value joins the command's args as "value" (an object's member; other args become {args, value}).
internal static class ViewArgs
{
    // The members only the edge may set: "by" names who acted (no view may declare one), and "value" is the activated field's text
    // (a view that declares one beside a field would be overwritten silently, so it is refused).
    public const string By = "by";
    public const string Value = "value";

    public static void RequireUnreserved(JsonElement? args, string? value)
    {
        if (args is not { ValueKind: JsonValueKind.Object } given) { return; }
        foreach (var member in given.EnumerateObject())
        {
            if (string.Equals(member.Name, By, StringComparison.OrdinalIgnoreCase))
            { throw new ArgumentException("A view's command cannot declare \"by\": only the edge names who acted."); }
            if (value is not null && member.Value.ValueKind != JsonValueKind.Null && string.Equals(member.Name, Value, StringComparison.OrdinalIgnoreCase))
            { throw new ArgumentException("A view's command already declares \"value\"; a field's text cannot replace it."); }
        }
    }

    // The args a view neuron sends its app: the field value joined (WithValue) and, when the args are an object or none, the acting
    // person under "by" in place of any declared one. A positional array or a scalar has no member to carry the person.
    public static JsonElement Stamped(JsonElement? args, string? value, string? by)
    {
        var joined = value is null ? args : WithValue(args, value);
        if (joined is { ValueKind: not (JsonValueKind.Object or JsonValueKind.Null or JsonValueKind.Undefined) } positional) { return positional; }
        var payload = joined is { ValueKind: JsonValueKind.Object } given ? JsonObject.Create(given) ?? [] : new JsonObject();
        foreach (var declared in payload.Select(kv => kv.Key).Where(k => string.Equals(k, By, StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            payload.Remove(declared);
        }
        if (by is not null) { payload[By] = by; }
        using var doc = JsonDocument.Parse(payload.ToJsonString());
        return doc.RootElement.Clone();
    }

    // An object gets a "value" member; an array gets the value appended (a positional last argument); a scalar or no args
    // become {args?, value}. Args that already declare a reserved member are refused.
    public static JsonElement WithValue(JsonElement? args, string value)
    {
        RequireUnreserved(args, value);
        if (args is { ValueKind: JsonValueKind.Array } array)
        {
            var items = JsonArray.Create(array) ?? [];
            items.Add((JsonNode?)JsonValue.Create(value));
            using var arrDoc = JsonDocument.Parse(items.ToJsonString());
            return arrDoc.RootElement.Clone();
        }
        var payload = args is { ValueKind: JsonValueKind.Object } given ? JsonObject.Create(given) ?? [] : new JsonObject();
        foreach (var existing in payload.Select(kv => kv.Key).Where(k => string.Equals(k, Value, StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            payload.Remove(existing);
        }
        if (args is { ValueKind: not (JsonValueKind.Object or JsonValueKind.Null or JsonValueKind.Undefined) } other) { payload["args"] = JsonNode.Parse(other.GetRawText()); }
        payload["value"] = value;
        using var objDoc = JsonDocument.Parse(payload.ToJsonString());
        return objDoc.RootElement.Clone();
    }
}
