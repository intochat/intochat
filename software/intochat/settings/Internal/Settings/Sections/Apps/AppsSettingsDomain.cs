using IntoChat.Software.Settings.Internal.Settings.Contracts;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.UI.Host;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Apps;

internal sealed class AppsSettingsDomain
{
    internal static bool IsBuiltInAppsPage(string subPage) => string.Equals(subPage, "memory", StringComparison.OrdinalIgnoreCase);

    public async Task<SettingsAppState> HydrateAsync(SettingsTurn turn, SettingsAppState basis, string? currentSubPage, string? subPage)
    {
        var nextApps = basis.Apps with { Apps = await TryListAppsAsync(turn, basis.Apps), Error = null };
        if (string.IsNullOrWhiteSpace(subPage))
        {
            nextApps = nextApps with { ToolQuery = "" };
        }
        else if (IsBuiltInAppsPage(subPage))
        {
            nextApps = await AppsMemoryLoader.LoadMemoryAsync(turn, nextApps with { ToolQuery = "", MemoryEditingId = null });
        }
        else if (!string.Equals(subPage, currentSubPage, StringComparison.Ordinal))
        {
            nextApps = nextApps with { ToolQuery = "" };
        }

        return basis with { Apps = nextApps };
    }

    public Task<SettingsAppState> MemorySearchAsync(SettingsTurn turn, SettingsAppState state, string? query) => AppsMemoryDomain.MemorySearchAsync(turn, state, query);
    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemorySaveRuleAsync(SettingsTurn turn, SettingsAppState state, SettingsMemorySaveRule req) => AppsMemoryDomain.MemorySaveRuleAsync(turn, state, req);
    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemorySaveFactAsync(SettingsTurn turn, SettingsAppState state, SettingsMemorySaveFact req) => AppsMemoryDomain.MemorySaveFactAsync(turn, state, req);
    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemoryDeleteAsync(SettingsTurn turn, SettingsAppState state, SettingsMemoryDelete req) => AppsMemoryDomain.MemoryDeleteAsync(turn, state, req);
    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemoryUndoDeleteAsync(SettingsTurn turn, SettingsAppState state) => AppsMemoryDomain.MemoryUndoDeleteAsync(turn, state);
    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemoryExportAsync(SettingsTurn turn, SettingsAppState state) => AppsMemoryDomain.MemoryExportAsync(turn, state);
    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemoryBulkClearAsync(SettingsTurn turn, SettingsAppState state, SettingsMemoryBulkClear req) => AppsMemoryDomain.MemoryBulkClearAsync(turn, state, req);
    public Task<(SettingsAppState Next, SettingsActionResult Outcome)?> HandleMemorySubmittedAsync(SettingsTurn turn, SettingsAppState state, string form, Func<string, string> val, Func<string, int, int> intVal)
        => AppsMemoryDomain.HandleMemorySubmittedAsync(turn, state, form, val, intVal);

    private static async Task<AppTile[]> TryListAppsAsync(SettingsTurn turn, AppsSettingsState current)
        => await turn.ReadOptionalAsync<IInstalledApps, AppTile[]>(IInstalledApps.DefaultKey,
            async i => [.. (await i.List()).Where(static t => !BuiltInSoftware.Services.Contains(t.Id)).OrderBy(static t => t.Title, StringComparer.OrdinalIgnoreCase)],
            "IInstalledApps") ?? current.Apps ?? [];
}