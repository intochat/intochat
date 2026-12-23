using System.Text.Json;
using IntoChat.Chat;
using IntoChat.Modules.Apps;
using IntoChat.Testing;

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
        var ct = TestContext.Current.CancellationToken;
        var id = "c-" + new string('a', 32);

        Assert.Equal(id, (await UnitChatTestHelpers.OpenShelfAsync(os, Brain, id, ct)).Id);
        Assert.Equal(id, await UnitChatTestHelpers.CurrentShelfAsync(os, Brain, ct));
    }

    [Fact]
    public async Task TouchTitlesADefaultEntryFromTheFirstMessage()
    {
        await using var os = CreateOs();
        using var person = AsPerson(os);
        var ct = TestContext.Current.CancellationToken;
        var id = "c-" + new string('b', 32);
        await UnitChatTestHelpers.OpenShelfAsync(os, Brain, id, ct);
        await UnitChatTestHelpers.TouchShelfAsync(os, Brain, id, "Plan a trip to Bergen", ct);

        var entry = await UnitChatTestHelpers.GetShelfEntryAsync(os, Brain, id, ct);
        Assert.NotNull(entry);
        Assert.Equal("Plan a trip to Bergen", entry!.Title);
    }

    [Fact]
    public async Task AChangeCarriesTheLatestLineAsTheEntrysPreviewAndKeepsItWhenNoneComes()
    {
        await using var os = CreateOs();
        using var person = AsPerson(os);
        var ct = TestContext.Current.CancellationToken;
        var id = "c-" + new string('p', 32);
        await UnitChatTestHelpers.CreateDirectoryThreadAsync(os, Brain, id, "Marcus Reid", ThreadTrustPosture.OwnerTrusted, ThreadKind.DirectAssistant, ct);
        var thread = ChatDefaults.ThreadId(Brain, id);

        await UnitChatTestHelpers.ChangedShelfAsync(os, Brain, thread, 1, "sounds good,\n  send the deck", ct);
        Assert.Equal("sounds good, send the deck", (await UnitChatTestHelpers.GetShelfEntryAsync(os, Brain, id, ct))!.Preview);

        await UnitChatTestHelpers.ChangedShelfAsync(os, Brain, thread, 2, ct: ct);
        Assert.Equal("sounds good, send the deck", (await UnitChatTestHelpers.GetShelfEntryAsync(os, Brain, id, ct))!.Preview);

        await UnitChatTestHelpers.ChangedShelfAsync(os, Brain, thread, 3, "", ct);
        Assert.Null((await UnitChatTestHelpers.GetShelfEntryAsync(os, Brain, id, ct))!.Preview);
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
        var ct = TestContext.Current.CancellationToken;

        var id1 = "c-" + new string('1', 32);
        var id2 = "c-" + new string('2', 32);
        await UnitChatTestHelpers.CreateDirectoryThreadAsync(os, Brain, id1, "Squad Room", ThreadTrustPosture.OwnerTrusted, ThreadKind.Squad, ct);
        await UnitChatTestHelpers.CreateDirectoryThreadAsync(os, Brain, id2, "Design Notes", ThreadTrustPosture.OwnerTrusted, ThreadKind.DirectAssistant, ct);

        await UnitChatTestHelpers.ManageShelfAsync(os, Brain, id1, ChatThreadAction.SetFavourite, flag: true, ct: ct);
        await UnitChatTestHelpers.ManageShelfAsync(os, Brain, id2, ChatThreadAction.SetPinned, flag: true, ct: ct);
        await UnitChatTestHelpers.ManageShelfAsync(os, Brain, id1, ChatThreadAction.SetFolder, value: "Projects", ct: ct);
        await UnitChatTestHelpers.ManageShelfAsync(os, Brain, id2, ChatThreadAction.SetFolder, value: "Work", ct: ct);

        var thread1 = ChatDefaults.ThreadId(Brain, id1);
        await UnitChatTestHelpers.ChangedShelfAsync(os, Brain, thread1, 5, ct: ct);

        var shelf = await UnitChatTestHelpers.GetShelfAsync(os, Brain, ct: ct);
        Assert.Single(shelf.Favourites, e => e.Id == id1);
        Assert.Contains(shelf.Pinned, e => e.Id == id2);
        Assert.Equal(["Projects", "Work"], shelf.Folders);
        Assert.Equal(5, shelf.TotalUnread);

        await UnitChatTestHelpers.ManageShelfAsync(os, Brain, id1, ChatThreadAction.MarkRead, revision: 3, ct: ct);
        var updated = await UnitChatTestHelpers.GetShelfEntryAsync(os, Brain, id1, ct);
        Assert.NotNull(updated);
        Assert.Equal(3, updated!.LastReadRevision);
        Assert.Equal(2, updated.UnreadCount);

        await UnitChatTestHelpers.ManageShelfAsync(os, Brain, id1, ChatThreadAction.MarkRead, revision: 5, ct: ct);
        Assert.Equal(0, (await UnitChatTestHelpers.GetShelfAsync(os, Brain, ct: ct)).TotalUnread);
    }

    [Fact]
    public async Task CreateShared_ThrowsWhenThreadKeyAlreadyBelongsToOwnerTrustedEntry()
    {
        await using var os = CreateOs();
        using var person = AsPerson(os);
        var ct = TestContext.Current.CancellationToken;

        var id = "c-" + new string('9', 32);
        await UnitChatTestHelpers.CreateDirectoryThreadAsync(os, Brain, id, "Private Squad", ThreadTrustPosture.OwnerTrusted, ThreadKind.Squad, ct);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => UnitChatTestHelpers.CreateDirectoryThreadAsync(os, Brain, id, "Attempted Downgrade", ThreadTrustPosture.CrossBrainShared, ThreadKind.SharedRoom, ct));

        var entry = await UnitChatTestHelpers.GetShelfEntryAsync(os, Brain, id, ct);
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
        Assert.Equal("main", loaded.ActiveThreadId);
    }
}
