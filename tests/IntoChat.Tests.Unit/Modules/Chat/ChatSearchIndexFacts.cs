using System.Diagnostics;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Software.Chat.Contracts;
using IntoChat.Software.Chat.Internal;
using IntoChat.Software.Chat.Options;

namespace IntoChat.Tests.Unit.Modules.Chat;

public sealed class ChatSearchIndexFacts
{
    private static ChatSearchIndex CreateInMemoryIndex()
        => new(Microsoft.Extensions.Options.Options.Create(new ChatOptions { SearchIndexDirectory = ":memory:" }));

    [Fact]
    public async Task IndexesUserPromptsAssistantRepliesAndThreadTitlesWithSnippets()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var index = CreateInMemoryIndex();
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

        await index.UpsertThreadAsync("brain-a", "t-1", "Quarterly Budget Review", archived: false, now, ct);
        await index.UpsertMessageAsync("brain-a", "t-1", "Quarterly Budget Review", "m-1", "user", "Can we compare the telemetry pipeline latency numbers?", now, ct);
        await index.UpsertMessageAsync("brain-a", "t-1", "Quarterly Budget Review", "m-2", "assistant", "Sure! The ingestion pipeline averaged 42ms p95 across all regions.", now.AddMinutes(1), ct);

        var bodyHit = await index.SearchAsync("brain-a", "ingestion", ChatSearchScope.Active, ct: ct);
        Assert.Single(bodyHit.Hits);
        Assert.Equal("t-1", bodyHit.Hits[0].ThreadId);
        Assert.Equal("m-2", bodyHit.Hits[0].EntryId);
        Assert.Equal("assistant", bodyHit.Hits[0].Role);
        Assert.Contains("ingestion", bodyHit.Hits[0].Snippet, StringComparison.OrdinalIgnoreCase);

        var titleHit = await index.SearchAsync("brain-a", "Quarterly", ChatSearchScope.Active, ct: ct);
        Assert.Single(titleHit.Hits);
        Assert.Equal("t-1", titleHit.Hits[0].ThreadId);
    }

    [Fact]
    public async Task ScopeFilteringRespectsActiveArchivedAndAll()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var index = CreateInMemoryIndex();
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

        await index.UpsertThreadAsync("brain-a", "t-active", "Active Project", archived: false, now, ct);
        await index.UpsertMessageAsync("brain-a", "t-active", "Active Project", "m-1", "user", "Discuss quantum annealing schedule.", now, ct);

        await index.UpsertThreadAsync("brain-a", "t-archived", "Old Archive", archived: false, now.AddHours(-2), ct);
        await index.UpsertMessageAsync("brain-a", "t-archived", "Old Archive", "m-2", "assistant", "Previous quantum annealing notes from last year.", now.AddHours(-2), ct);
        await index.SetArchivedAsync("brain-a", "t-archived", archived: true, ct);

        var activeOnly = await index.SearchAsync("brain-a", "quantum", ChatSearchScope.Active, ct: ct);
        Assert.Single(activeOnly.Hits);
        Assert.Equal("t-active", activeOnly.Hits[0].ThreadId);
        Assert.False(activeOnly.Hits[0].Archived);

        var archivedOnly = await index.SearchAsync("brain-a", "quantum", ChatSearchScope.Archived, ct: ct);
        Assert.Single(archivedOnly.Hits);
        Assert.Equal("t-archived", archivedOnly.Hits[0].ThreadId);
        Assert.True(archivedOnly.Hits[0].Archived);

        var all = await index.SearchAsync("brain-a", "quantum", ChatSearchScope.All, ct: ct);
        Assert.Equal(2, all.Hits.Length);
        Assert.Contains(all.Hits, static h => h.ThreadId == "t-active" && !h.Archived);
        Assert.Contains(all.Hits, static h => h.ThreadId == "t-archived" && h.Archived);
    }

    [Fact]
    public async Task EditDeleteRenameAndThreadDeleteSyncImmediately()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var index = CreateInMemoryIndex();
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

        await index.UpsertThreadAsync("brain-a", "t-1", "Initial Title", archived: false, now, ct);
        await index.UpsertMessageAsync("brain-a", "t-1", "Initial Title", "m-1", "user", "Original sapphire keyword", now, ct);
        await index.UpsertMessageAsync("brain-a", "t-1", "Initial Title", "m-2", "assistant", "Reply mentioning emerald stone", now.AddMinutes(1), ct);

        // Edit message m-1: old keyword gone, new keyword searchable.
        await index.UpsertMessageAsync("brain-a", "t-1", "Initial Title", "m-1", "user", "Updated obsidian keyword", now, ct);
        Assert.Empty((await index.SearchAsync("brain-a", "sapphire", ChatSearchScope.All, ct: ct)).Hits);
        Assert.Single((await index.SearchAsync("brain-a", "obsidian", ChatSearchScope.All, ct: ct)).Hits);

        // Delete message m-2: deleted text no longer matches.
        await index.DeleteMessageAsync("brain-a", "t-1", "m-2", ct);
        Assert.Empty((await index.SearchAsync("brain-a", "emerald", ChatSearchScope.All, ct: ct)).Hits);

        // Rename thread: old title gone, new title searchable.
        await index.RenameThreadAsync("brain-a", "t-1", "Renamed Titanium Thread", ct);
        Assert.Empty((await index.SearchAsync("brain-a", "Initial", ChatSearchScope.All, ct: ct)).Hits);
        var renamedHit = await index.SearchAsync("brain-a", "Titanium", ChatSearchScope.All, ct: ct);
        Assert.Single(renamedHit.Hits);
        Assert.Equal("Renamed Titanium Thread", renamedHit.Hits[0].ThreadTitle);

        // Delete thread: all messages and title removed.
        await index.DeleteThreadAsync("brain-a", "t-1", ct);
        Assert.Empty((await index.SearchAsync("brain-a", "obsidian", ChatSearchScope.All, ct: ct)).Hits);
        Assert.Empty((await index.SearchAsync("brain-a", "Titanium", ChatSearchScope.All, ct: ct)).Hits);
    }

    [Fact]
    public async Task EnforcesPerBrainIsolationAndSanitizesFtsSyntax()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var index = CreateInMemoryIndex();
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

        await index.UpsertThreadAsync("brain-alpha", "t-1", "Alpha Secrets", archived: false, now, ct);
        await index.UpsertMessageAsync("brain-alpha", "t-1", "Alpha Secrets", "m-1", "user", "Confidential nebula blueprint", now, ct);

        await index.UpsertThreadAsync("brain-beta", "t-2", "Beta Notes", archived: false, now, ct);
        await index.UpsertMessageAsync("brain-beta", "t-2", "Beta Notes", "m-2", "user", "Public garden checklist", now, ct);

        Assert.Single((await index.SearchAsync("brain-alpha", "nebula", ChatSearchScope.All, ct: ct)).Hits);
        Assert.Empty((await index.SearchAsync("brain-beta", "nebula", ChatSearchScope.All, ct: ct)).Hits);

        // Special FTS5 syntax characters and operators must not throw.
        var tricky = await index.SearchAsync("brain-alpha", "\"nebula\" (OR) NOT: ^blueprint*", ChatSearchScope.All, ct: ct);
        Assert.NotNull(tricky);
        Assert.Empty((await index.SearchAsync("brain-alpha", "!!! --- ***", ChatSearchScope.All, ct: ct)).Hits);
    }

    [Fact]
    public async Task SearchesTenThousandMessagesWithin150Ms()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var index = CreateInMemoryIndex();
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

        var seeds = new List<ChatSearchThreadSeed>(100);
        for (var t = 0; t < 100; t++)
        {
            var messages = new List<ChatMessageDto>(100);
            for (var m = 0; m < 100; m++)
            {
                var body = t == 73 && m == 42
                    ? "The hyperdrive calibration needle was found in sector seven."
                    : $"Routine engineering update number {t}-{m} discussing deployment metrics and notes.";
                messages.Add(new ChatMessageDto(
                    EntryId: $"m-{t}-{m}",
                    Role: m % 2 == 0 ? "user" : "assistant",
                    AuthorId: "owner",
                    AuthorName: "Owner",
                    Text: body,
                    At: now.AddSeconds(t * 100 + m)));
            }

            seeds.Add(new ChatSearchThreadSeed(
                ThreadId: $"t-{t}",
                Title: $"Thread {t}",
                Archived: t % 5 == 0,
                UpdatedAt: now.AddSeconds(t * 100),
                Messages: messages));
        }

        await index.BackfillThreadsAsync("brain-perf", seeds, ct);

        var sw = Stopwatch.StartNew();
        var result = await index.SearchAsync("brain-perf", "hyperdrive calibration", ChatSearchScope.All, limit: 10, ct: ct);
        sw.Stop();

        Assert.Single(result.Hits);
        Assert.Equal("t-73", result.Hits[0].ThreadId);
        Assert.Equal("m-73-42", result.Hits[0].EntryId);
        Assert.True(sw.ElapsedMilliseconds < 150, $"Expected FTS5 search under 150ms for 10,000 messages, took {sw.ElapsedMilliseconds}ms.");
    }
}
