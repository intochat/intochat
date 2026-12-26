using IntoChat.Software.Settings.Internal.Settings.Contracts;
using IntoChat.Sdk.Memory;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Apps;

internal static class AppsMemoryLoader
{
    internal static (SettingsAppState Next, SettingsActionResult Outcome) MemoryUnavailable(SettingsAppState state)
    {
        const string msg = "Memory service is unavailable in this host.";
        return (state with { Apps = state.Apps with { Error = msg, MemoryAvailable = false } }, new SettingsActionResult(msg));
    }

    internal static async Task<AppsSettingsState> LoadMemoryAsync(SettingsTurn turn, AppsSettingsState basis)
    {
        if (turn.OptionalNeuron<IBrainMemory>(IBrainMemory.DefaultKey) is not { } memory)
        {
            return basis with { MemoryAvailable = false, MemoryItems = [], MemoryScopes = [] };
        }

        try
        {
            var hits = await memory.SearchMemory(basis.MemoryQuery.Trim(), limit: 24);
            var items = hits.Select(static h => new MemoryEntryView(
                h.Id,
                h.Kind,
                "owner",
                "Owner",
                h.Title,
                h.Snippet,
                7,
                h.OccurredAt ?? DateTimeOffset.UnixEpoch)).ToArray();
            return basis with { MemoryAvailable = true, MemoryItems = items, MemoryScopes = ["owner"] };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            turn.Log.LogWarning(ex, "Loading memory items failed.");
            return basis with { MemoryAvailable = false, Error = ex.Message };
        }
    }
}
