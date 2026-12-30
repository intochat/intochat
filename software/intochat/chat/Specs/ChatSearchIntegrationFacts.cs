using IntoChat.Sdk.AI.Agents;
using IntoChat.Software.Chat.Contracts;
using IntoChat.Software.Chat.Internal;
using IntoChat.Software.Chat.Options;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.Software.Chat.Specs;

public sealed class ChatSearchIntegrationFacts
{
    [Fact]
    public async Task EndToEndIndexingEditDeleteArchiveRenameAndThreadDeleteWorkAcrossOrleansGrains()
    {
        var ct = TestContext.Current.CancellationToken;
        var searchIndex = new ChatSearchIndex(
            Microsoft.Extensions.Options.Options.Create(new ChatOptions { SearchIndexDirectory = ":memory:" }));

        await using var host = await SoftwareTestHarness<ChatSoftware>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services =>
            {
                services.AddSingleton<IChatSearchIndex>(searchIndex);
            },
            ct: ct);

        var brain = new BrainId("owner");
        var history = host.Brain.Get<IChatHistory>(ChatDefaults.HistoryId(brain));
        var search = host.Brain.Get<IChatSearch>(ChatDefaults.HistoryId(brain));

        var thread = await history.CreateAssistantThreadAsync("Deployment Plan", ct: ct);
        var conv = host.Brain.Get<IConversation>(new NeuronId(brain, IConversation.TypeName, thread.Id));

        var userMsg = await conv.PostUserMessageAsync(new PostMessageCommand("Explain canary rollout steps", TriggerAssistant: false), ct);
        var replyId = await conv.BeginReplyAsync("assistant", userMsg.EntryId, ct);
        await conv.StreamDeltaAsync(replyId, "Start with 5% traffic and monitor cobalt metrics.", ct);
        await conv.CompleteReplyAsync(replyId, ct: ct);

        // Search matches assistant message body via shared IChatSearch contract.
        var initialHit = await search.SearchAsync("cobalt", ChatSearchScope.Active, ct: ct);
        Assert.Single(initialHit.Hits);
        Assert.Equal(thread.Id, initialHit.Hits[0].ThreadId);
        Assert.Equal(replyId, initialHit.Hits[0].EntryId);
        Assert.Contains("cobalt", initialHit.Hits[0].Snippet, StringComparison.OrdinalIgnoreCase);

        // Edit user message (which truncates trailing assistant reply since it's the latest user message).
        await conv.EditMessageAsync(userMsg.EntryId, "Explain blue-green deployment strategy", ct);
        Assert.Empty((await search.SearchAsync("canary", ChatSearchScope.All, ct: ct)).Hits);
        Assert.Empty((await search.SearchAsync("cobalt", ChatSearchScope.All, ct: ct)).Hits);
        var editedHit = await search.SearchAsync("blue-green", ChatSearchScope.Active, ct: ct);
        Assert.Single(editedHit.Hits);
        Assert.Equal(userMsg.EntryId, editedHit.Hits[0].EntryId);

        // Archive thread: excluded from Active, included in Archived and All.
        await history.ArchiveAsync(thread.Id, archived: true, ct);
        Assert.Empty((await search.SearchAsync("blue-green", ChatSearchScope.Active, ct: ct)).Hits);
        var archivedHit = await search.SearchAsync("blue-green", ChatSearchScope.Archived, ct: ct);
        Assert.Single(archivedHit.Hits);
        Assert.True(archivedHit.Hits[0].Archived);

        // Delete message: deleted text no longer matches.
        await conv.DeleteMessageAsync(userMsg.EntryId, ct);
        Assert.Empty((await search.SearchAsync("blue-green", ChatSearchScope.All, ct: ct)).Hits);

        // Rename thread: new title searchable, then delete thread removes it.
        await history.RenameThreadAsync(thread.Id, "Finalized Cutover Runbook", ct);
        var titleHit = await search.SearchAsync("Cutover", ChatSearchScope.All, ct: ct);
        Assert.Single(titleHit.Hits);

        await history.DeleteThreadAsync(thread.Id, ct);
        Assert.Empty((await search.SearchAsync("Cutover", ChatSearchScope.All, ct: ct)).Hits);

        await searchIndex.DisposeAsync();
    }

    [Fact]
    public async Task LazyBackfillIndexesPreExistingConversationsOnFirstSearch()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempDir = Path.Combine(Path.GetTempPath(), $"intochat-fts-backfill-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var backingIndex = new ChatSearchIndex(
                Microsoft.Extensions.Options.Options.Create(new ChatOptions { SearchIndexDirectory = tempDir }));
            var proxy = new SwappableSearchIndex(backingIndex);

            await using var host = await SoftwareTestHarness<ChatSoftware>.StartAsync(
                mode: SoftwareRuntimeMode.OrleansTestCluster,
                defaultBrain: "owner",
                configureFakes: services =>
                {
                    services.AddSingleton<IChatSearchIndex>(proxy);
                },
                ct: ct);

            var brain = new BrainId("owner");
            var history = host.Brain.Get<IChatHistory>(ChatDefaults.HistoryId(brain));
            var t1 = await history.CreateAssistantThreadAsync("Legacy Thread", ct: ct);
            var conv1 = host.Brain.Get<IConversation>(new NeuronId(brain, IConversation.TypeName, t1.Id));
            var msg1 = await conv1.PostUserMessageAsync(new PostMessageCommand("Remember the persimmon recipe from 2025", TriggerAssistant: false), ct);
            await history.ArchiveAsync(t1.Id, archived: true, ct);

            // Swap in a brand-new empty index to simulate existing Orleans history with no FTS5 index yet.
            var freshIndex = new ChatSearchIndex(
                Microsoft.Extensions.Options.Options.Create(new ChatOptions { SearchIndexDirectory = ":memory:" }));
            proxy.Swap(freshIndex);

            var search = host.Brain.Get<IChatSearch>(ChatDefaults.HistoryId(brain));
            var result = await search.SearchAsync("persimmon", ChatSearchScope.All, ct: ct);

            Assert.Single(result.Hits);
            Assert.Equal(t1.Id, result.Hits[0].ThreadId);
            Assert.Equal(msg1.EntryId, result.Hits[0].EntryId);
            Assert.True(result.Hits[0].Archived);

            await freshIndex.DisposeAsync();
            await backingIndex.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private sealed class SwappableSearchIndex(IChatSearchIndex inner) : IChatSearchIndex
    {
        private IChatSearchIndex _inner = inner;

        public void Swap(IChatSearchIndex next) => _inner = next;

        public Task UpsertThreadAsync(string brainId, string threadId, string title, bool archived, DateTimeOffset updatedAt, CancellationToken ct = default)
            => _inner.UpsertThreadAsync(brainId, threadId, title, archived, updatedAt, ct);

        public Task RenameThreadAsync(string brainId, string threadId, string newTitle, CancellationToken ct = default)
            => _inner.RenameThreadAsync(brainId, threadId, newTitle, ct);

        public Task SetArchivedAsync(string brainId, string threadId, bool archived, CancellationToken ct = default)
            => _inner.SetArchivedAsync(brainId, threadId, archived, ct);

        public Task DeleteThreadAsync(string brainId, string threadId, CancellationToken ct = default)
            => _inner.DeleteThreadAsync(brainId, threadId, ct);

        public Task UpsertMessageAsync(string brainId, string threadId, string threadTitle, string entryId, string role, string body, DateTimeOffset at, CancellationToken ct = default)
            => _inner.UpsertMessageAsync(brainId, threadId, threadTitle, entryId, role, body, at, ct);

        public Task DeleteMessageAsync(string brainId, string threadId, string entryId, CancellationToken ct = default)
            => _inner.DeleteMessageAsync(brainId, threadId, entryId, ct);

        public Task DeleteMessagesAsync(string brainId, string threadId, IReadOnlyList<string> entryIds, CancellationToken ct = default)
            => _inner.DeleteMessagesAsync(brainId, threadId, entryIds, ct);

        public Task<bool> HasCompletedBackfillAsync(string brainId, CancellationToken ct = default)
            => _inner.HasCompletedBackfillAsync(brainId, ct);

        public Task<HashSet<string>> GetIndexedThreadIdsAsync(string brainId, CancellationToken ct = default)
            => _inner.GetIndexedThreadIdsAsync(brainId, ct);

        public Task BackfillThreadsAsync(string brainId, IReadOnlyList<ChatSearchThreadSeed> threads, CancellationToken ct = default)
            => _inner.BackfillThreadsAsync(brainId, threads, ct);

        public Task<ChatSearchResultDto> SearchAsync(string brainId, string query, ChatSearchScope scope = ChatSearchScope.Active, int limit = 20, CancellationToken ct = default)
            => _inner.SearchAsync(brainId, query, scope, limit, ct);
    }
}
