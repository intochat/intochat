using System.Text.Json;
using IntoChat.Chat;
using IntoChat.Modules.Apps;
using IntoChat.Testing;
using IntoChat.Tests.Support.Chat;

namespace IntoChat.Tests.Unit.Modules.Shell.Conversations;

public sealed class SessionListFacts
{
    private static readonly BrainId Brain = new("owner");

    private static TestHost CreateOs() => TestHost.Local(o => o.DefaultBrain = Brain)
        .Register(typeof(WorkspaceModule).Assembly);

    private static IDisposable AsPerson(TestHost os)
        => os.Edge.Enter(os.Edge.Person("person", "person", Brain));

    [Fact]
    public async Task OpenCreatesAndMakesCurrent()
    {
        await using var os = CreateOs();
        using var person = AsPerson(os);
        var directory = TestChatShelf.For(os, Brain);
        var id = "c-" + new string('a', 32);

        Assert.Equal(id, (await directory.Open(id)).Id);
        Assert.Equal(id, await directory.Current());
    }

    [Fact]
    public async Task TouchTitlesADefaultEntryFromTheFirstMessage()
    {
        await using var os = CreateOs();
        using var person = AsPerson(os);
        var directory = TestChatShelf.For(os, Brain);
        var id = "c-" + new string('b', 32);
        await directory.Open(id);
        await directory.Touch(id, "Plan a trip to Bergen");

        var entry = await directory.Get(id);
        Assert.NotNull(entry);
        Assert.Equal("Plan a trip to Bergen", entry!.Title);
    }

    [Fact]
    public async Task AChangeCarriesTheLatestLineAsTheEntrysPreviewAndKeepsItWhenNoneComes()
    {
        await using var os = CreateOs();
        using var person = AsPerson(os);
        var directory = TestChatShelf.For(os, Brain);
        var id = "c-" + new string('p', 32);
        await directory.Create(id, "Marcus Reid", ThreadTrustPosture.OwnerTrusted, ThreadKind.DirectAssistant);
        var thread = ChatDefaults.ThreadId(Brain, id);

        await directory.Changed(thread, 1, "sounds good,\n  send the deck");
        Assert.Equal("sounds good, send the deck", (await directory.Get(id))!.Preview);

        await directory.Changed(thread, 2);
        Assert.Equal("sounds good, send the deck", (await directory.Get(id))!.Preview);

        await directory.Changed(thread, 3, "");
        Assert.Null((await directory.Get(id))!.Preview);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("   ", null)]
    [InlineData("a\tb\r\nc", "a b c")]
    public void PreviewFoldsWhitespaceAndSaysNothingForBlank(string? message, string? preview)
        => Assert.Equal(preview, Threads.PreviewFrom(message));

    [Fact]
    public void APreviewIsClipped()
        => Assert.True(Threads.PreviewFrom(new string('x', 500))!.Length <= Threads.PreviewClip + 1);

    [Fact]
    public async Task ShelfTracksFavouritesPinnedFoldersAndUnreadCounts()
    {
        await using var os = CreateOs();
        using var person = AsPerson(os);
        var directory = TestChatShelf.For(os, Brain);

        var id1 = "c-" + new string('1', 32);
        var id2 = "c-" + new string('2', 32);
        await directory.Create(id1, "Squad Room", ThreadTrustPosture.OwnerTrusted, ThreadKind.Squad);
        await directory.Create(id2, "Design Notes", ThreadTrustPosture.OwnerTrusted, ThreadKind.DirectAssistant);

        await directory.SetFavourite(id1, true);
        await directory.SetPinned(id2, true);
        await directory.SetFolder(id1, "Projects");
        await directory.SetFolder(id2, "Work");

        var thread1 = ChatDefaults.ThreadId(Brain, id1);
        await directory.Changed(thread1, 5);

        var shelf = await directory.GetShelf();
        Assert.Single(shelf.Favourites, e => e.Id == id1);
        Assert.Contains(shelf.Pinned, e => e.Id == id2);
        Assert.Equal(["Projects", "Work"], shelf.Folders);
        Assert.Equal(5, shelf.TotalUnread);

        await directory.MarkRead(id1, 3);
        var updated = await directory.Get(id1);
        Assert.NotNull(updated);
        Assert.Equal(3, updated!.LastReadRevision);
        Assert.Equal(2, updated.UnreadCount);

        await directory.MarkRead(id1, 5);
        Assert.Equal(0, (await directory.GetShelf()).TotalUnread);
    }

    [Fact]
    public async Task CreateShared_ThrowsWhenThreadKeyAlreadyBelongsToOwnerTrustedEntry()
    {
        await using var os = CreateOs();
        using var person = AsPerson(os);
        var directory = TestChatShelf.For(os, Brain);

        var id = "c-" + new string('9', 32);
        await directory.Create(id, "Private Squad", ThreadTrustPosture.OwnerTrusted, ThreadKind.Squad);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => directory.CreateShared("Attempted Downgrade", ThreadKind.SharedRoom, threadKey: id));

        var entry = await directory.Get(id);
        Assert.NotNull(entry);
        Assert.Equal(ThreadTrustPosture.OwnerTrusted, entry!.TrustPosture);
        Assert.Equal("Private Squad", entry.Title);
    }

    [Fact]
    public void ChatShelfStateDeserializesCleanly()
    {
        var loaded = JsonSerializer.Deserialize<ChatShelfState>(
            """{"revision":3,"entries":[{"id":"main","title":"Trip","updatedAt":"2026-11-01T00:00:00+00:00","archived":false}]}"""u8,
            JsonSerializerOptions.Web)!;
        Assert.Equal(3, loaded.Revision);
        Assert.Equal("Trip", Assert.Single(loaded.Entries).Title);
        Assert.Null(loaded.ActiveThreadId);
    }
}
