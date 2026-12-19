using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.State;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.AI.Conversations;

internal sealed record ConversationLogPage(
    int PageIndex,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PreviousPageSha256,
    long FirstRevision,
    long LastRevision,
    LoggedEntry[] Entries);

internal sealed record ConversationLogPageRef(
    int PageIndex,
    string CasSha256,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PreviousPageSha256,
    long FirstRevision,
    long LastRevision,
    int EntryCount);

internal static class ConversationCasPageStore
{
    public const int HotWindowEntries = 200;
    public const int PageChunkSize = 100;

    public static async ValueTask<ConversationState> SealOverflowIfNeededAsync(
        ConversationState state, BrainId brain, IBrainCasStore? casStore, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (casStore is null || state.Log.Length <= HotWindowEntries)
        {
            return state;
        }

        var hot = state.Log;
        var pages = state.ArchivedPages.Length > 0 ? state.ArchivedPages.ToList() : [];
        while (hot.Length > HotWindowEntries && hot.Length >= PageChunkSize)
        {
            var chunk = hot[..PageChunkSize];
            var prevSha = pages.Count > 0 ? pages[^1].CasSha256 : null;
            var page = new ConversationLogPage(pages.Count, prevSha, chunk[0].Revision, chunk[^1].Revision, chunk);
            var payload = JsonSerializer.SerializeToUtf8Bytes(page, ConversationJsonContext.Default.ConversationLogPage);
            var sha256 = await casStore.PutContentAsync(brain, payload, ct);
            pages.Add(new ConversationLogPageRef(page.PageIndex, sha256, prevSha, page.FirstRevision, page.LastRevision, chunk.Length));
            hot = hot[PageChunkSize..];
        }

        return state with { Log = hot, ArchivedPages = [.. pages] };
    }

    public static async ValueTask<ConversationLogPage?> LoadPageAsync(
        BrainId brain, IBrainCasStore? casStore, string casSha256, CancellationToken ct = default)
    {
        if (casStore is null || string.IsNullOrWhiteSpace(casSha256))
        {
            return null;
        }

        var raw = await casStore.GetContentAsync(brain, casSha256.Trim(), ct);
        return raw is null || raw.Length == 0
            ? null
            : JsonSerializer.Deserialize(raw, ConversationJsonContext.Default.ConversationLogPage);
    }

    public static async ValueTask<LoggedEntry[]> LoadCombinedLogAsync(
        ConversationState state, BrainId brain, IBrainCasStore? casStore, long? sinceRevision = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (casStore is null || state.ArchivedPages.Length == 0 || (sinceRevision is { } rev && state.ArchivedPages[^1].LastRevision <= rev))
        {
            return state.Log;
        }

        var combined = new List<LoggedEntry>(state.ArchivedPages.Length * PageChunkSize + state.Log.Length);
        foreach (var pageRef in state.ArchivedPages)
        {
            if (sinceRevision is { } minRev && pageRef.LastRevision <= minRev)
            {
                continue;
            }

            if (await LoadPageAsync(brain, casStore, pageRef.CasSha256, ct) is { Entries.Length: > 0 } loaded)
            {
                combined.AddRange(loaded.Entries);
            }
        }

        combined.AddRange(state.Log);
        return [.. combined];
    }

    public static async ValueTask<(ConversationState State, bool Updated)> MutateEntryAcrossPagesAsync(
        ConversationState state, BrainId brain, IBrainCasStore? casStore, EntryId target, long nextRevision, Func<Said, Said> transform, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(transform);
        if (Array.FindIndex(state.Log, item => item.Entry.Id == target) >= 0)
        {
            return (state with { Log = ConversationLog.Replace(state.Log, target, nextRevision, transform) }, true);
        }

        if (casStore is null || state.ArchivedPages.Length == 0)
        {
            throw new KeyNotFoundException($"Conversation entry '{target}' was not found.");
        }

        var (matchedIdx, matchedPage) = await FindArchivedPageAsync(state.ArchivedPages, brain, casStore, target, ct);
        var updatedPageEntries = ConversationLog.Replace(matchedPage.Entries, target, nextRevision, transform);
        var newPages = await RewriteArchivedChainAsync(state.ArchivedPages, matchedIdx, matchedPage, updatedPageEntries, nextRevision, brain, casStore, ct);
        return (state with { ArchivedPages = newPages }, true);
    }

    private static async ValueTask<(int Index, ConversationLogPage Page)> FindArchivedPageAsync(
        ConversationLogPageRef[] archivedPages, BrainId brain, IBrainCasStore casStore, EntryId target, CancellationToken ct)
    {
        for (var i = archivedPages.Length - 1; i >= 0; i--)
        {
            var page = await LoadPageAsync(brain, casStore, archivedPages[i].CasSha256, ct);
            if (page is not null && Array.FindIndex(page.Entries, item => item.Entry.Id == target) >= 0)
            {
                return (i, page);
            }
        }

        throw new KeyNotFoundException($"Conversation entry '{target}' was not found.");
    }

    private static async ValueTask<ConversationLogPageRef[]> RewriteArchivedChainAsync(
        ConversationLogPageRef[] archivedPages, int matchedIdx, ConversationLogPage matchedPage,
        LoggedEntry[] updatedEntries, long nextRevision, BrainId brain, IBrainCasStore casStore, CancellationToken ct)
    {
        var newPages = archivedPages.ToArray();
        var prevSha = matchedIdx > 0 ? newPages[matchedIdx - 1].CasSha256 : null;
        for (var i = matchedIdx; i < newPages.Length; i++)
        {
            var sourceEntries = i == matchedIdx ? updatedEntries : (await LoadPageAsync(brain, casStore, archivedPages[i].CasSha256, ct))?.Entries ?? [];
            var lastRev = i == matchedIdx ? Math.Max(matchedPage.LastRevision, nextRevision) : newPages[i].LastRevision;
            var rebuilt = new ConversationLogPage(i, prevSha, newPages[i].FirstRevision, lastRev, sourceEntries);
            var sha = await casStore.PutContentAsync(brain, JsonSerializer.SerializeToUtf8Bytes(rebuilt, ConversationJsonContext.Default.ConversationLogPage), ct);
            newPages[i] = newPages[i] with { CasSha256 = sha, PreviousPageSha256 = prevSha, LastRevision = lastRev, EntryCount = sourceEntries.Length };
            prevSha = sha;
        }

        return newPages;
    }
}
