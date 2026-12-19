using System.Globalization;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using Microsoft.Extensions.Logging;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Sections;


public sealed class AppsSettingsDomain
{
    internal static bool IsBuiltInAppsPage(string subPage) => string.Equals(subPage, "memory", StringComparison.OrdinalIgnoreCase);

    public async Task<SettingsAppState> HydrateAsync(
        SettingsTurn turn, SettingsAppState basis, string? currentSubPage, string? subPage)
    {
        var nextApps = basis.Apps with { Apps = await TryListAppsAsync(turn, basis.Apps), Error = null };
        if (string.IsNullOrWhiteSpace(subPage))
        {
            nextApps = nextApps with { Page = null, ToolQuery = "" };
        }
        else if (IsBuiltInAppsPage(subPage))
        {
            nextApps = await AppsMemoryDomain.LoadMemoryAsync(turn, nextApps with { Page = null, ToolQuery = "", MemoryEditingId = null });
        }
        else
        {
            if (!string.Equals(subPage, currentSubPage, StringComparison.Ordinal)) { nextApps = nextApps with { ToolQuery = "" }; }
            nextApps = nextApps with { Page = await TryReadAppPageAsync(turn, subPage) };
        }

        return basis with { Apps = nextApps };
    }

    public Task<SettingsAppState> MemorySearchAsync(SettingsTurn turn, SettingsAppState state, string? query)
        => AppsMemoryDomain.MemorySearchAsync(turn, state, query);

    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemorySaveRuleAsync(
        SettingsTurn turn, SettingsAppState state, SettingsMemorySaveRule req)
        => AppsMemoryDomain.MemorySaveRuleAsync(turn, state, req);

    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemorySaveFactAsync(
        SettingsTurn turn, SettingsAppState state, SettingsMemorySaveFact req)
        => AppsMemoryDomain.MemorySaveFactAsync(turn, state, req);

    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemoryDeleteAsync(
        SettingsTurn turn, SettingsAppState state, SettingsMemoryDelete req)
        => AppsMemoryDomain.MemoryDeleteAsync(turn, state, req);

    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemoryUndoDeleteAsync(SettingsTurn turn, SettingsAppState state)
        => AppsMemoryDomain.MemoryUndoDeleteAsync(turn, state);

    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemoryExportAsync(SettingsTurn turn, SettingsAppState state)
        => AppsMemoryDomain.MemoryExportAsync(turn, state);

    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemoryBulkClearAsync(
        SettingsTurn turn, SettingsAppState state, SettingsMemoryBulkClear req)
        => AppsMemoryDomain.MemoryBulkClearAsync(turn, state, req);

    public Task<(SettingsAppState Next, SettingsActionResult Outcome)?> HandleMemorySubmittedAsync(
        SettingsTurn turn, SettingsAppState state, string form, Func<string, string> val, Func<string, int, int> intVal)
        => AppsMemoryDomain.HandleMemorySubmittedAsync(turn, state, form, val, intVal);

    public async Task<SettingsAppState?> ApplyAppSettingAsync(
        SettingsTurn turn, SettingsAppState state, string app, AppSettingChange change)
    {
        if (string.IsNullOrWhiteSpace(app) || turn.BrainId is not { } brain) { return null; }
        try
        {
            var page = await turn.Brain.Get<IAppSettings>(IAppSettings.NeuronIdOf(brain, app)).Apply(change);
            var nextApps = state.Apps with { Page = page, Error = null };
            return state with { Apps = nextApps, Status = page.Notice ?? $"Saved {nextApps.AppTitleOf(app)} settings." };
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            turn.Log.LogWarning(error, "Applying {Row} on {App}'s settings failed.", change.RowId, app);
            return state with { Apps = state.Apps with { Error = error.Message }, Status = error.Message };
        }
    }

    private static async Task<AppSettingsPage?> TryReadAppPageAsync(SettingsTurn turn, string app)
    {
        if (turn.BrainId is not { } brain) { return null; }
        try { return await turn.Brain.Get<IAppSettings>(IAppSettings.NeuronIdOf(brain, app)).Read(); }
        catch (Exception error) when (error is not OperationCanceledException) { turn.Log.LogDebug(error, "{App} has no settings of its own.", app); return null; }
    }

    private static async Task<AppTile[]> TryListAppsAsync(SettingsTurn turn, AppsSettingsState current)
    {
        try
        {
            if (turn.OptionalNeuron<IInstalledApps>(IInstalledApps.DefaultKey) is not { } installed) { return current.Apps ?? []; }
            var tiles = await installed.List();
            return [.. tiles.Where(static t => !ShippedApps.Services.Contains(t.Id)).OrderBy(static t => t.Title, StringComparer.OrdinalIgnoreCase)];
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "Installed apps optional."); return current.Apps ?? []; }
    }
}
