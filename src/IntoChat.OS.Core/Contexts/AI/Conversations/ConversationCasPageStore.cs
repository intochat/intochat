using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.State;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.AI.Conversations;

/// <summary>
/// Immutable 100-entry CAS Merkle log page sealed into <see cref="IBrainCasStore"/> when a
/// conversation or Space channel exceeds the 200-entry hot RAM window.
/// </summary>
internal sealed record ConversationLogPage(
    int PageIndex,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PreviousPageSha256,
    long FirstRevision,
    long LastRevision,
    LoggedEntry[] Entries);

/// <summary>
/// Compact CAS page pointer persisted inside <see cref="ConversationState.ArchivedPages"/>.
/// </summary>
internal sealed record ConversationLogPageRef(
    int PageIndex,
    string CasSha256,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PreviousPageSha256,
    long FirstRevision,
    long LastRevision,
    int EntryCount);

/// <summary>
/// Archives cold 100-entry <see cref="ConversationLogPage"/> chunks into <see cref="IBrainCasStore"/>
/// as a SHA-256 Merkle chain whenever <see cref="ConversationState.Log"/> exceeds
/// <see cref="HotWindowEntries"/> (200), and transparently re-hydrates archived pages on demand.
/// </summary>
internal static class ConversationCasPageStore
{
    public const int HotWindowEntries = 200;
    public const int PageChunkSize = 100;

    public static async ValueTask<ConversationState> SealOverflowIfNeededAsync(
        ConversationState state,
        BrainId brain,
        IBrainCasStore? casStore,
        CancellationToken ct = default)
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
            var pageIndex = pages.Count;
            var page = new ConversationLogPage(
                PageIndex: pageIndex,
                PreviousPageSha256: prevSha,
                FirstRevision: chunk[0].Revision,
                LastRevision: chunk[^1].Revision,
                Entries: chunk);

            var payload = JsonSerializer.SerializeToUtf8Bytes(page, ConversationJsonContext.Default.ConversationLogPage);
            var sha256 = await casStore.PutContentAsync(brain, payload, ct);

            pages.Add(new ConversationLogPageRef(
                PageIndex: pageIndex,
                CasSha256: sha256,
                PreviousPageSha256: prevSha,
                FirstRevision: page.FirstRevision,
                LastRevision: page.LastRevision,
                EntryCount: chunk.Length));

            hot = hot[PageChunkSize..];
        }

        return state with
        {
            Log = hot,
            ArchivedPages = [.. pages],
        };
    }

    public static async ValueTask<ConversationLogPage?> LoadPageAsync(
        BrainId brain,
        IBrainCasStore? casStore,
        string casSha256,
        CancellationToken ct = default)
    {
        if (casStore is null || string.IsNullOrWhiteSpace(casSha256))
        {
            return null;
        }

        var raw = await casStore.GetContentAsync(brain, casSha256.Trim(), ct);
        if (raw is null || raw.Length == 0)
        {
            return null;
        }

        return JsonSerializer.Deserialize(raw, ConversationJsonContext.Default.ConversationLogPage);
    }

    public static async ValueTask<LoggedEntry[]> LoadCombinedLogAsync(
        ConversationState state,
        BrainId brain,
        IBrainCasStore? casStore,
        long? sinceRevision = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (casStore is null || state.ArchivedPages.Length == 0)
        {
            return state.Log;
        }

        // Optimization: when sinceRevision is strictly covered by the hot window, skip CAS I/O completely!
        if (sinceRevision is { } rev && state.ArchivedPages[^1].LastRevision <= rev)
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

            var loaded = await LoadPageAsync(brain, casStore, pageRef.CasSha256, ct);
            if (loaded?.Entries is { Length: > 0 } entries)
            {
                combined.AddRange(entries);
            }
        }

        combined.AddRange(state.Log);
        return [.. combined];
    }

    public static async ValueTask<(ConversationState State, bool Updated)> MutateEntryAcrossPagesAsync(
        ConversationState state,
        BrainId brain,
        IBrainCasStore? casStore,
        EntryId target,
        long nextRevision,
        Func<Said, Said> transform,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(transform);

        if (Array.FindIndex(state.Log, item => item.Entry.Id == target) >= 0)
        {
            var updatedHot = ConversationLog.Replace(state.Log, target, nextRevision, transform);
            return (state with { Log = updatedHot }, true);
        }

        if (casStore is null || state.ArchivedPages.Length == 0)
        {
            throw new KeyNotFoundException($"Conversation entry '{target}' was not found.");
        }

        var matchedIdx = -1;
        ConversationLogPage? matchedPage = null;
        for (var i = state.ArchivedPages.Length - 1; i >= 0; i--)
        {
            var page = await LoadPageAsync(brain, casStore, state.ArchivedPages[i].CasSha256, ct);
            if (page is not null && Array.FindIndex(page.Entries, item => item.Entry.Id == target) >= 0)
            {
                matchedIdx = i;
                matchedPage = page;
                break;
            }
        }

        if (matchedIdx < 0 || matchedPage is null)
        {
            throw new KeyNotFoundException($"Conversation entry '{target}' was not found.");
        }

        var updatedPageEntries = ConversationLog.Replace(matchedPage.Entries, target, nextRevision, transform);
        var newPages = state.ArchivedPages.ToArray();
        var prevSha = matchedIdx > 0 ? newPages[matchedIdx - 1].CasSha256 : null;

        for (var i = matchedIdx; i < newPages.Length; i++)
        {
            var sourceEntries = i == matchedIdx
                ? updatedPageEntries
                : (await LoadPageAsync(brain, casStore, state.ArchivedPages[i].CasSha256, ct))?.Entries ?? [];
            var lastRev = i == matchedIdx ? Math.Max(matchedPage.LastRevision, nextRevision) : newPages[i].LastRevision;
            var rebuilt = new ConversationLogPage(
                PageIndex: i,
                PreviousPageSha256: prevSha,
                FirstRevision: newPages[i].FirstRevision,
                LastRevision: lastRev,
                Entries: sourceEntries);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(rebuilt, ConversationJsonContext.Default.ConversationLogPage);
            var sha = await casStore.PutContentAsync(brain, bytes, ct);
            newPages[i] = newPages[i] with
            {
                CasSha256 = sha,
                PreviousPageSha256 = prevSha,
                LastRevision = lastRev,
                EntryCount = sourceEntries.Length,
            };
            prevSha = sha;
        }

        return (state with { ArchivedPages = newPages }, true);
    }
}
