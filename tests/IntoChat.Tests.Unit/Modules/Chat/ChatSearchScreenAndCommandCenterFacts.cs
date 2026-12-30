using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Chat.Contracts;
using IntoChat.Software.Chat.Internal;
using IntoChat.Software.UI.Internal.Shell;

namespace IntoChat.Tests.Unit.Modules.Chat;

public sealed class ChatSearchScreenAndCommandCenterFacts
{
    [Fact]
    public async Task ChatScreenRendersSearchSnippetsArchivedBadgeScopeChipsAndFocusesMatchedMessage()
    {
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var searchCalls = new List<(string Query, ChatSearchScope Scope)>();

        var screen = new ChatScreen(new InMemoryPersistentState<ChatScreenState>())
        {
            SearchDebounceDelay = TimeSpan.Zero,
            SearchOverride = (query, scope, _) =>
            {
                searchCalls.Add((query, scope));
                ChatSearchHitDto[] hits = scope switch
                {
                    ChatSearchScope.Active =>
                    [
                        new ChatSearchHitDto("t-active", "Active Thread", "m-1", "assistant", "Found active keyword in reply", now, Archived: false, Score: 1.5),
                    ],
                    ChatSearchScope.Archived =>
                    [
                        new ChatSearchHitDto("t-arch", "Archived Thread", "m-9", "user", "Found archived keyword in old prompt", now.AddDays(-7), Archived: true, Score: 1.8),
                    ],
                    _ =>
                    [
                        new ChatSearchHitDto("t-active", "Active Thread", "m-1", "assistant", "Found active keyword in reply", now, Archived: false, Score: 1.5),
                        new ChatSearchHitDto("t-arch", "Archived Thread", "m-9", "user", "Found archived keyword in old prompt", now.AddDays(-7), Archived: true, Score: 1.8),
                    ],
                };
                return Task.FromResult(new ChatSearchResultDto(query, scope, hits, hits.Length));
            },
            ReadPageOverride = threadId => Task.FromResult(new ChatThreadPageDto(
                ThreadId: threadId,
                Title: "Archived Thread",
                Kind: ThreadKind.DirectAssistant,
                TrustPosture: ThreadTrustPosture.OwnerTrusted,
                Messages:
                [
                    new ChatMessageDto("m-8", "user", "owner", "Owner", "Earlier context", now.AddDays(-7)),
                    new ChatMessageDto("m-9", "user", "owner", "Owner", "Found archived keyword in old prompt", now.AddDays(-7).AddMinutes(1)),
                ],
                Revision: 2)),
        };

        await screen.On(new ChatScreenSearchThreads("keyword"));
        var activeView = (await screen.Read())!.View.GetRawText();
        Assert.Contains("\"key\":\"chips:chat-search-scope\"", activeView, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"search-hit:t-active:m-1\"", activeView, StringComparison.Ordinal);
        Assert.Contains("Found active keyword in reply", activeView, StringComparison.Ordinal);
        Assert.DoesNotContain("t-arch", activeView, StringComparison.Ordinal);

        await screen.On(new ChatScreenSetSearchScope("all"));
        var allView = (await screen.Read())!.View.GetRawText();
        Assert.Contains("\"key\":\"search-hit:t-arch:m-9\"", allView, StringComparison.Ordinal);
        Assert.Contains("\"trailingBadge\":\"Archived\"", allView, StringComparison.Ordinal);
        Assert.Contains("Found archived keyword in old prompt", allView, StringComparison.Ordinal);

        await screen.On(new ChatScreenSelectThread("t-arch|m-9"));
        var focusedView = (await screen.Read())!.View.GetRawText();
        Assert.Contains("\"key\":\"focused-msg:m-9\"", focusedView, StringComparison.Ordinal);
        Assert.Contains("\"title\":\"Matched message\"", focusedView, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChatScreenDebouncesRapidSearchTyping()
    {
        var calls = 0;
        string? lastQuery = null;
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        var screen = new ChatScreen(new InMemoryPersistentState<ChatScreenState>())
        {
            SearchDebounceDelay = TimeSpan.FromMilliseconds(150),
            SearchOverride = (query, scope, _) =>
            {
                Interlocked.Increment(ref calls);
                lastQuery = query;
                tcs.TrySetResult(query);
                return Task.FromResult(new ChatSearchResultDto(query, scope, [], 0));
            },
        };

        await screen.On(new ChatScreenSearchThreads("k"));
        await screen.On(new ChatScreenSearchThreads("ke"));
        await screen.On(new ChatScreenSearchThreads("key"));
        await screen.On(new ChatScreenSearchThreads("keyword"));

        var executed = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        Assert.Equal("keyword", executed);
        Assert.Equal("keyword", lastQuery);
        Assert.Equal(1, Volatile.Read(ref calls));
    }

    [Fact]
    public async Task CommandCenterListsMatchingChatsWithSnippetsAndJumpToMessageIntent()
    {
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var screen = new CommandCenterScreen
        {
            SearchDebounceDelay = TimeSpan.Zero,
            ChatSearchOverride = (query, _) => Task.FromResult(new ChatSearchResultDto(
                query,
                ChatSearchScope.All,
                [
                    new ChatSearchHitDto("t-42", "Release Checklist", "m-7", "assistant", "Verify release checklist before shipping.", now, Archived: false, Score: 2.0),
                    new ChatSearchHitDto("t-99", "Old Release", "m-3", "user", "Archived release notes draft.", now.AddDays(-30), Archived: true, Score: 1.2),
                ],
                2)),
        };

        await screen.OnActivateAsync(TestContext.Current.CancellationToken);
        await screen.OnSearch(new CommandCenterSearch("release"));

        var pub = await screen.Read();
        Assert.NotNull(pub);
        var json = pub!.View.GetRawText();

        Assert.Contains("CHATS", json, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"row:chat-t-42\"", json, StringComparison.Ordinal);
        Assert.Contains("\"title\":\"Release Checklist\"", json, StringComparison.Ordinal);
        Assert.Contains("Verify release checklist before shipping.", json, StringComparison.Ordinal);
        Assert.Contains("\"arg\":\"chat:t-42|m-7\"", json, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"row:chat-t-99\"", json, StringComparison.Ordinal);
        Assert.Contains("\"trailingBadge\":\"Archived\"", json, StringComparison.Ordinal);
        Assert.Contains("\"arg\":\"chat:t-99|m-3\"", json, StringComparison.Ordinal);
    }
}
