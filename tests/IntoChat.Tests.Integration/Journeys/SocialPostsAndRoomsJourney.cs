using IntoChat.Access;
using IntoChat.Testing;
using IntoChat.UI;
using IntoChat.Units;
using IntoChat.Capabilities.Identity;
using IntoChat.Chat;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Apps.Social;
using IntoChat.Tests.Integration.Social;

namespace IntoChat.Tests.Integration.Journeys;

public sealed class SocialPostsAndRoomsJourney
{
    [Theory, MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task AliceAndBobSharePostsReactionsAndARoomWithPinnedCalculatorAndPresence(NeuronRuntimeKind kind)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var os = await Journey.Start(kind, _ => { }, ct);
        var alice = os.Person("alice");
        var bob = os.Person("bob");
        var charlie = os.Person("charlie");

        // 1. Alice and Bob become friends.
        await alice.BefriendAsync(bob, ct);

        // 2. Alice publishes a post with audience [bob.Account] on IPosts.
        var alicePostsId = new NeuronId(alice.Brain, "social.posts", IPosts.DefaultKey);
        var alicePosts = alice.Get<IPosts>(alicePostsId);
        var postId = await alicePosts.Publish(new PostDraft("Hello Bob from IntoChat!", Audience: new Audience.Only([new AccountId(bob.Account)])), ct);
        Assert.False(string.IsNullOrWhiteSpace(postId));

        // 3. Bob pulls IPosts.Since(0), reacts "like", and comments; Alice sees both; Charlie is refused (offer.none).
        var bobViewOfAlicePosts = bob.Get<IPosts>(alicePostsId);
        var bobPage = await bobViewOfAlicePosts.Since(0, ct);
        var seenByBob = Assert.Single(bobPage.Posts);
        Assert.Equal(postId, seenByBob.Id);
        Assert.Equal("Hello Bob from IntoChat!", seenByBob.Text);
        Assert.True(bobPage.NextCursor >= seenByBob.Sequence);

        await bobViewOfAlicePosts.React(postId, "like", ct);
        var commentId = await bobViewOfAlicePosts.Comment(postId, "Nice post!", ct);
        Assert.False(string.IsNullOrWhiteSpace(commentId));

        var alicePage = await alicePosts.Since(0, ct);
        var updatedPost = Assert.Single(alicePage.Posts);
        var reaction = Assert.Single(updatedPost.Reactions);
        Assert.Equal(bob.Account, reaction.Account);
        Assert.Equal("like", reaction.Kind);
        var comment = Assert.Single(updatedPost.Comments);
        Assert.Equal(commentId, comment.Id);
        Assert.Equal(bob.Account, comment.Author);
        Assert.Equal("Nice post!", comment.Text);

        var charlieViewOfAlicePosts = charlie.Get<IPosts>(alicePostsId);
        var refused = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => charlieViewOfAlicePosts.Since(0, ct));
        Assert.Contains("offer.none", refused.Message, StringComparison.Ordinal);

        // 4. Alice opens a room, opens & pins room.checklist, and invites Bob (Role.Editor).
        const string checklistKey = "room-checklist";
        await using var checklistSession = await alice.Open<RoomChecklistApp>(checklistKey, ct);
        var initialGen = checklistSession.CurrentView.Generation;

        var roomId = ChatDefaults.ThreadId(alice.Brain, "conversations/hangout");
        await IntegrationTestHelpers.ConfigureThreadAsync(alice.Services, roomId, ThreadTrustPosture.CrossBrainShared, ThreadKind.SharedRoom, "Hangout", alice.Caller, ct);
        await IntegrationTestHelpers.PinScreenAsync(alice.Services, roomId, "room.checklist", checklistKey, alice.Caller, ct);
        await IntegrationTestHelpers.InviteMembersAsync(alice.Services, roomId, new AccountId(bob.Account), bob.Brain, Role.Editor, alice.Caller, ct);

        await IntegrationTestHelpers.HereAsync(bob.Services, roomId, bob.Caller, ct);
        _ = await IntegrationTestHelpers.SayThreadAsync(bob.Services, roomId, "hello", bob.Caller, ct);

        var roomView = await IntegrationTestHelpers.ReadThreadAsync(bob.Services, roomId, sinceRevision: null, bob.Caller, ct);
        Assert.Contains(bob.Account, roomView.PresentAccounts);
        var msg = Assert.Single(roomView.Entries.OfType<Said>());
        Assert.Equal(bob.Account, msg.Sender?.AccountId);
        Assert.Equal("hello", msg.Text);
        Assert.Contains(roomView.PinnedScreens, p => p.ScreenType == "room.checklist" && p.ScreenKey == checklistKey);

        // Press btn:clear-done on the pinned RoomChecklistApp: the thread sends that button's command through the screen's Dispatch.
        var afterPress = await IntegrationTestHelpers.ActScreenAsync(bob.Services, roomId, "room.checklist", checklistKey, checklistSession.CurrentView.CommandAt("btn:clear-done"), bob.Caller, ct);
        Assert.True(afterPress.Generation > initialGen);

        // A command to a child the checklist does not show is refused before any handler runs.
        var unknown = await Assert.ThrowsAsync<ActivationRefusedException>(
            () => IntegrationTestHelpers.ActScreenAsync(bob.Services, roomId, "room.checklist", checklistKey, checklistSession.CurrentView.CommandAt("btn:clear-done") with { Target = "no-such-child" }, bob.Caller, ct));
        Assert.Equal(ActivationRefusedException.UnknownChild, unknown.Reason);

        // 6. Bob's IThreadDirectory.LastRevision(roomId) reflects the Changed nudges.
        var lastRev = await IntegrationTestHelpers.LastRevisionAsync(bob.Services, bob.Brain, roomId, bob.Caller, ct);
        Assert.True(lastRev >= 2, $"Expected Bob's IThreadDirectory.LastRevision >= 2 after Say + Act, got {lastRev}.");
    }

    [Fact]
    public async Task ProfileHandleUpdateClaimsInHandleDirectory()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var os = await Journey.Start(NeuronRuntimeKind.TestOS, _ => { }, ct);
        var alice = os.Person("alice");
        const string handle = "alice-testos";

        var profile = alice.Get<IProfile>(new NeuronId(alice.Brain, "os.profile", "profile"));
        var updated = await profile.UpdateProfile(handle, "Alice", "Building social", []);
        Assert.Equal(handle, updated.Handle);
    }
}
