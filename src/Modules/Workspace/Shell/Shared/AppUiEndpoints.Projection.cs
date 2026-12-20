using System.Diagnostics;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Host.Custody.PinVault;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Compute;
using IntoChat.OS.Modules.Flutter.Workspace;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using HostAppRef = IntoChat.OS.Host.Primitives.AppRef;

namespace IntoChat.OS.Modules.Flutter;

internal static partial class AppUiEndpoints
{
    internal static async Task<IResult> ReadComputeSummary(
        INeuronProxies brain, string scope, CancellationToken ct, Caller? caller)
    {
        if (caller?.For?.Principal is not { Length: > 0 }) { throw new UnauthorizedAccessException("Only a signed-in person reads compute usage."); }
        if (!BrainId.IsValid(scope) || caller.Brain != new BrainId(scope)) { throw new UnauthorizedAccessException("The compute summary belongs to another brain."); }

        var state = await brain.Get<ICompute>(new NeuronId(new BrainId(scope), "ui.compute", "compute")).Read().WaitAsync(ct);
        var balance = Math.Max(0L, state.MonthlyBudgetMicros - state.SpentMicros);
        return OkJson(new ComputeSummaryResponse(balance, state.SpentMicros, state.Rows ?? []), WorkspaceJsonContext.Default.ComputeSummaryResponse);
    }

    internal static async Task<IResult> ReadDesktopProjection(
        INeuronProxies brain, string scope, CancellationToken ct, Caller? caller,
        ILogger? logger = null, PinVaultStatusReader? pinVaultReader = null)
    {
        if (caller?.For?.Principal is not { Length: > 0 }) { throw new UnauthorizedAccessException("Only a signed-in person reads the desktop projection."); }
        if (!BrainId.IsValid(scope) || caller.Brain != new BrainId(scope)) { throw new UnauthorizedAccessException("The desktop projection belongs to another brain."); }

        var brainId = new BrainId(scope);
        var tiles = await ReadOptionalTilesAsync(brain, brainId, logger, ct);
        var ws = await ReadOptionalWorkspaceAsync(brain, brainId, logger, ct);
        var (stylePreset, barLayout, settings) = await ReadOptionalStyleAsync(brain, brainId, logger, ct);
        var (companionMascotId, companionOrbEnabled) = await ReadOptionalCompanionAsync(brain, brainId, settings, logger, ct);
        var windows = ProjectWindows(ws, tiles, scope, brainId);
        var pins = ProjectPins(ws);
        var pinVault = await ReadOptionalPinVaultAsync(pinVaultReader, caller, logger, ct);

        return OkJson(
            new DesktopShellProjection(
                windows,
                ws?.FocusedViewId,
                pins,
                tiles,
                [],
                stylePreset,
                barLayout,
                PinVault: pinVault,
                CompanionMascotId: companionMascotId,
                CompanionOrbEnabled: companionOrbEnabled),
            WorkspaceJsonContext.Default.DesktopShellProjection);
    }

    internal static async Task<IResult> SelectCompanionMascot(
        CompanionMascotRequest input, INeuronProxies brain, string scope, CancellationToken ct, Caller? caller)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (caller?.For?.Principal is not { Length: > 0 }) { throw new UnauthorizedAccessException("Only a signed-in person updates the companion mascot."); }
        if (!BrainId.IsValid(scope) || caller.Brain != new BrainId(scope)) { throw new UnauthorizedAccessException("The companion belongs to another brain."); }

        var brainId = new BrainId(scope);
        var next = await brain.Get<ICompanion>(new NeuronId(brainId, "os.companion", ICompanion.DefaultKey))
            .SelectMascot(input.MascotId).WaitAsync(ct);
        await brain.Get<IUserSettings>(new NeuronId(brainId, "os.settings", IUserSettings.DefaultKey))
            .SetVariable("companion.persona", next.MascotId).WaitAsync(ct);
        return OkJson(next, WorkspaceJsonContext.Default.CompanionConfig);
    }

    internal static async Task<IResult> SetCompanionEnabled(
        CompanionEnabledRequest input, INeuronProxies brain, string scope, CancellationToken ct, Caller? caller)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (caller?.For?.Principal is not { Length: > 0 }) { throw new UnauthorizedAccessException("Only a signed-in person toggles the companion."); }
        if (!BrainId.IsValid(scope) || caller.Brain != new BrainId(scope)) { throw new UnauthorizedAccessException("The companion belongs to another brain."); }

        var brainId = new BrainId(scope);
        var next = await brain.Get<ICompanion>(new NeuronId(brainId, "os.companion", ICompanion.DefaultKey))
            .SetEnabled(input.Enabled).WaitAsync(ct);
        await brain.Get<IUserSettings>(new NeuronId(brainId, "os.settings", IUserSettings.DefaultKey))
            .SetVariable("companion.floating-orb", next.Enabled ? "true" : "false").WaitAsync(ct);
        return OkJson(next, WorkspaceJsonContext.Default.CompanionConfig);
    }

    internal static async Task<IResult> ExecuteWorkspaceCommand(
        WorkspaceCommandRequest input, INeuronProxies brain, string scope, CancellationToken ct, Caller? caller)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (caller?.For?.Principal is not { Length: > 0 }) { throw new UnauthorizedAccessException("Only a signed-in person mutates workspace windows."); }
        if (!BrainId.IsValid(scope) || caller.Brain != new BrainId(scope)) { throw new UnauthorizedAccessException("The workspace belongs to another brain."); }

        var brainId = new BrainId(scope);
        var ws = brain.Get<IWorkspace>(new NeuronId(brainId, IWorkspace.Type, "main"));
        var op = (input.Operation ?? string.Empty).Trim().ToLowerInvariant();
        try
        {
            return await ExecuteWorkspaceRetryLoopAsync(ws, brainId, input, op, ct);
        }
        catch (RevisionConflictException error) { return ErrorJson(StatusCodes.Status409Conflict, error.Message, "RevisionConflict"); }
        catch (InvalidOperationException error) { return ErrorJson(StatusCodes.Status409Conflict, error.Message, "InvalidWorkspaceOperation"); }
        catch (KeyNotFoundException) { return ErrorJson(StatusCodes.Status404NotFound, "The requested workspace item was not found."); }
        catch (ArgumentException error) { return ErrorJson(StatusCodes.Status400BadRequest, error.Message); }
        catch (Exception error) when (error is TimeoutException or BrainUnavailableException)
        {
            return ErrorJson(StatusCodes.Status503ServiceUnavailable, "The workspace operation timed out. Refresh before retrying.", "TransientUnavailable");
        }
    }

    private static async Task<IResult> ExecuteWorkspaceRetryLoopAsync(
        IWorkspace ws, BrainId brainId, WorkspaceCommandRequest input, string op, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                var state = await DispatchWorkspaceOpAsync(ws, brainId, input, op, ct);
                return OkJson(state, WorkspaceJsonContext.Default.WorkspaceState);
            }
            catch (RevisionConflictException) when (attempt < 2)
            {
            }
        }
        throw new UnreachableException();
    }

    private static Task<WorkspaceState> DispatchWorkspaceOpAsync(
        IWorkspace ws, BrainId brainId, WorkspaceCommandRequest input, string op, CancellationToken ct)
        => op switch
        {
            "open" or "desktop.open" => ws.OpenWindow(input.AppId ?? "ino").WaitAsync(ct),
            "settings" or "desktop.settings" => ws.OpenWindow("settings").WaitAsync(ct),
            "focus" or "desktop.focus" => ws.FocusWindow(input.WindowId ?? string.Empty).WaitAsync(ct),
            "close" or "desktop.close" => ws.CloseWindow(input.Target ?? input.WindowId ?? string.Empty).WaitAsync(ct),
            "close-app" or "desktop.close-app" => CloseAppAsync(ws, brainId, input.AppId, ct),
            "tab" or "desktop.tab" when input.WindowId is { Length: > 0 } && input.TabIndex is { } idx => ws.SelectTab(input.WindowId, idx).WaitAsync(ct),
            "tab" or "desktop.tab" when ParseWindowTabTarget(input.Target, out var parsedWin, out var parsedIdx) => ws.SelectTab(parsedWin, parsedIdx).WaitAsync(ct),
            "newtab" or "desktop.newtab" => ws.NewTab(input.WindowId, input.AppId ?? "ino").WaitAsync(ct),
            "pin" or "desktop.pin" => ws.SetPinned(input.AppId ?? string.Empty, input.Pinned ?? true).WaitAsync(ct),
            "unpin" or "desktop.unpin" => ws.SetPinned(input.AppId ?? string.Empty, false).WaitAsync(ct),
            "favourite" or "desktop.favourite" => ws.ToggleFavourite(input.WindowId ?? string.Empty).WaitAsync(ct),
            _ => ws.Read().WaitAsync(ct),
        };

    private static async Task<WorkspaceState> CloseAppAsync(IWorkspace ws, BrainId brainId, string? rawAppId, CancellationToken ct)
    {
        var current = await ws.Read().WaitAsync(ct);
        return await ws.Close(ResolveWorkspaceAppKey(brainId, rawAppId), $"close-app-{Guid.NewGuid():N}", current.Revision).WaitAsync(ct);
    }

    private static string ResolveWorkspaceAppKey(BrainId brainId, string? rawAppId)
    {
        var trimmed = (rawAppId ?? string.Empty).Trim();
        if (HostAppRef.TryParse(brainId, trimmed, out var parsed)) { return parsed.Key; }
        if (trimmed.StartsWith(HostAppRef.ScreenTypePrefix, StringComparison.Ordinal)) { trimmed = trimmed[HostAppRef.ScreenTypePrefix.Length..]; }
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

    private static async Task<AppTile[]> ReadOptionalTilesAsync(INeuronProxies brain, BrainId brainId, ILogger? logger, CancellationToken ct)
    {
        try { return await brain.Get<IInstalledApps>(new NeuronId(brainId, "apps.installed", IInstalledApps.DefaultKey)).List().WaitAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { if (logger is not null) { LogInstalledAppsUnavailable(logger, ex); } return []; }
    }

    private static async Task<WorkspaceState?> ReadOptionalWorkspaceAsync(INeuronProxies brain, BrainId brainId, ILogger? logger, CancellationToken ct)
    {
        try { return await brain.Get<IWorkspace>(new NeuronId(brainId, IWorkspace.Type, "main")).Read().WaitAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { if (logger is not null) { LogWorkspaceUnavailable(logger, ex); } return null; }
    }

    private static async Task<(string StylePreset, string BarLayout, UserSettingsState? Settings)> ReadOptionalStyleAsync(INeuronProxies brain, BrainId brainId, ILogger? logger, CancellationToken ct)
    {
        try
        {
            var settings = await brain.Get<IUserSettings>(new NeuronId(brainId, "os.settings", "settings")).Read().WaitAsync(ct);
            return (SettingChoices.NormalizeStylePreset(settings.StylePreset), SettingChoices.NormalizeBarLayout(settings.BarLayout), settings);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { LogSettingsUnavailable(logger, ex); }
            return ("warm-paper", "floating-glass", null);
        }
    }

    private static async Task<(string MascotId, bool OrbEnabled)> ReadOptionalCompanionAsync(
        INeuronProxies brain, BrainId brainId, UserSettingsState? settings, ILogger? logger, CancellationToken ct)
    {
        try
        {
            var config = await brain.Get<ICompanion>(new NeuronId(brainId, "os.companion", ICompanion.DefaultKey)).Read().WaitAsync(ct);
            var mascot = string.IsNullOrWhiteSpace(config.MascotId) ? "ino" : config.MascotId.Trim().ToLowerInvariant();
            return (mascot, config.Enabled);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { LogCompanionUnavailable(logger, ex); }
            var vars = settings?.Variables ?? [];
            var rawMascot = vars.FirstOrDefault(static v => string.Equals(v.Key, "companion.persona", StringComparison.OrdinalIgnoreCase))?.Value?.Trim();
            var mascot = string.IsNullOrWhiteSpace(rawMascot) ? "ino" : rawMascot.ToLowerInvariant();
            var rawOrb = vars.FirstOrDefault(static v => string.Equals(v.Key, "companion.floating-orb", StringComparison.OrdinalIgnoreCase))?.Value;
            var orbEnabled = rawOrb is null || !bool.TryParse(rawOrb, out var parsed) || parsed;
            return (mascot, orbEnabled);
        }
    }

    private static async Task<PinVaultStatusSnapshot?> ReadOptionalPinVaultAsync(PinVaultStatusReader? reader, Caller caller, ILogger? logger, CancellationToken ct)
    {
        if (reader is null || GuestSurface.Is(caller)) { return null; }
        try { return await reader.ReadAsync(ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException) { if (logger is not null) { LogPinVaultUnavailable(logger, ex); } return null; }
    }

    private static DesktopWindowProjection[] ProjectWindows(WorkspaceState? ws, AppTile[] tiles, string scope, BrainId brainId)
    {
        var tilesById = new Dictionary<string, AppTile>(StringComparer.OrdinalIgnoreCase);
        foreach (var tile in tiles) { if (tile is not null && !string.IsNullOrWhiteSpace(tile.Id)) { tilesById.TryAdd(tile.Id, tile); } }
        var activeWindows = (ws?.Windows ?? []).Where(static w => w.Tabs is { Length: > 0 }).ToArray();
        var windows = new DesktopWindowProjection[activeWindows.Length];
        for (var i = 0; i < activeWindows.Length; i++)
        {
            var w = activeWindows[i];
            var activeIndex = Math.Max(0, Array.FindIndex(w.Tabs, t => t.Id == w.ActiveTabId));
            var activeTab = w.Tabs[activeIndex];
            var appId = AppIdForTab(scope, activeTab);
            var tabs = w.Tabs.Select((tab, j) =>
            {
                var tabAppId = AppIdForTab(scope, tab);
                return new DesktopTabProjection(tab.Id, tabAppId, TitleForApp(tilesById, tabAppId), Selected: j == activeIndex);
            }).ToArray();
            windows[i] = new DesktopWindowProjection(
                w.Id, appId, TitleForApp(tilesById, appId), HostAppRef.Of(brainId, appId).Key, tabs, activeTab.Id,
                (ws?.Pins ?? []).Any(p => string.Equals(p.Id, appId, StringComparison.OrdinalIgnoreCase)),
                (ws?.Favourites ?? []).Any(f => string.Equals(f.App, activeTab.App, StringComparison.OrdinalIgnoreCase)));
        }
        return windows;
    }

    private static string[] ProjectPins(WorkspaceState? ws)
        => (ws?.Pins ?? []).Select(static p => p.Id?.Trim()).Where(static id => !string.IsNullOrWhiteSpace(id))
            .Select(static id => AppAliases.Normalize(id!)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private static string AppIdForTab(string scope, WorkspaceViewRef tab)
        => AppAliases.Normalize(HostAppRef.NameOf(scope, tab.App) ?? tab.Id);

    private static string TitleForApp(Dictionary<string, AppTile> tilesById, string id)
        => tilesById.TryGetValue(id, out var known) && !string.IsNullOrWhiteSpace(known.Title)
            ? known.Title
            : (string.IsNullOrWhiteSpace(id) ? "App" : char.ToUpperInvariant(id[0]) + id[1..]);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional IInstalledApps unavailable when projecting shell.")]
    private static partial void LogInstalledAppsUnavailable(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional IWorkspace unavailable when projecting shell.")]
    private static partial void LogWorkspaceUnavailable(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional IUserSettings unavailable when projecting shell.")]
    private static partial void LogSettingsUnavailable(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional PinVaultStatusReader unavailable when projecting shell.")]
    private static partial void LogPinVaultUnavailable(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional ICompanion unavailable when projecting shell.")]
    private static partial void LogCompanionUnavailable(ILogger logger, Exception ex);
}
