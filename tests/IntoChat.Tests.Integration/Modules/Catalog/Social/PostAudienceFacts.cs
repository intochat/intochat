using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Modules.Apps.Social;
using IntoChat.Testing;
using IntoChat.Tests.Integration;
using IntoChat.Tests.Integration.Journeys;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.Apps.Tests.Integration.Social;

public sealed class PostAudienceFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static NeuronId PostsOf(Person author) => new(author.Brain, "social.posts", IPosts.DefaultKey);

    private static async Task<string[]> Texts(IPosts posts) => [.. (await posts.Since(0, Ct)).Posts.Select(static post => post.Text)];

    private static Task Eventually(JourneyOS os, Func<Task<bool>> holds, string what)
        => AsyncWait.EventuallyAsync(holds, timeout: TimeSpan.FromSeconds(10), message: $"Not within ten seconds: {what}", beforeCheck: os.Idle, ct: Ct);

    private static async Task<bool> Reads(IPosts posts, string text)
    {
        try { return (await Texts(posts)).Contains(text); }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static async Task PublishOneOfEach(Person alice, Person bob)
    {
        var posts = alice.Get<IPosts>(PostsOf(alice));
        await posts.Publish(new PostDraft("public", Audience: new Audience.Public()), Ct);
        await posts.Publish(new PostDraft("friends", Audience: new Audience.Friends()), Ct);
        await posts.Publish(new PostDraft("only bob", Audience: new Audience.Only([new AccountId(bob.Account)])), Ct);
        await posts.Publish(new PostDraft("owner only", Audience: new Audience.Only([])), Ct);
    }

    private static readonly string[] All = ["public", "friends", "only bob", "owner only"];

    [Fact]
    public async Task EachAudienceIsSeenByThoseItAdmitsAndByNoOneElse()
    {
        await using var os = await Journey.Start(NeuronRuntimeKind.TestOS, _ => { }, Ct);
        var (alice, bob, carol, dave, mallory) = (os.Person("alice"), os.Person("bob"), os.Person("carol"), os.Person("dave"), os.Person("mallory"));
        await alice.BefriendAsync(bob, Ct);
        await alice.BefriendAsync(carol, Ct);
        await alice.BefriendAsync(dave, Ct);
        await PublishOneOfEach(alice, bob);
        var store = PostsOf(alice);

        Assert.Equal(All, await Texts(alice.Get<IPosts>(store)));
        using (alice.EnterAsApp("notes")) { Assert.Equal(All, await Texts(alice.Get<IPosts>(store))); }
        using (os.Runtime.Edge.Enter(os.Runtime.Edge.Agent(new Actor.Person(alice.Name, alice.Account), alice.Brain)))
        {
            Assert.Equal(All, await Texts(os.Runtime.Get<IPosts>(store)));
        }

        await Eventually(os, () => Reads(bob.Get<IPosts>(store), "friends"), "Bob reads Alice's posts");
        Assert.Equal(["public", "friends", "only bob"], await Texts(bob.Get<IPosts>(store)));

        await Eventually(os, () => Reads(carol.Get<IPosts>(store), "friends"), "Carol reads Alice's posts");
        Assert.Equal(["public", "friends"], await Texts(carol.Get<IPosts>(store)));

        await Eventually(os, () => Reads(dave.Get<IPosts>(store), "friends"), "Dave reads Alice's posts");
        var friendsPost = (await alice.Get<IPosts>(store).Since(0, Ct)).Posts.Single(static post => post.Text == "friends").Id;
        await alice.UnfriendAsync(dave, Ct);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => dave.Get<IPosts>(store).Since(0, Ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => dave.Get<IPosts>(store).React(friendsPost, "like", Ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => dave.Get<IPosts>(store).Comment(friendsPost, "hi", Ct));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => mallory.Get<IPosts>(store).Since(0, Ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => mallory.Get<IPosts>(store).React(friendsPost, "like", Ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => mallory.Get<IPosts>(store).Comment(friendsPost, "hi", Ct));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => bob.Get<IPosts>(store).Publish(new PostDraft("mine now"), Ct));
        var seen = (await alice.Get<IPosts>(store).Since(0, Ct)).Posts;
        Assert.Equal(All, seen.Select(static post => post.Text));
        Assert.All(seen, static post => Assert.Empty(post.Reactions));
        Assert.All(seen, static post => Assert.Empty(post.Comments));
    }

    [Fact]
    public async Task APostForFriendsFollowsTheRosterAndAListIsFrozen()
    {
        await using var os = await Journey.Start(NeuronRuntimeKind.TestOS, _ => { }, Ct);
        var (alice, bob, carol) = (os.Person("alice"), os.Person("bob"), os.Person("carol"));
        await alice.BefriendAsync(bob, Ct);
        await PublishOneOfEach(alice, bob);
        var store = PostsOf(alice);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => carol.Get<IPosts>(store).Since(0, Ct));

        await alice.BefriendAsync(carol, Ct);
        await Eventually(os, () => Reads(carol.Get<IPosts>(store), "friends"), "Carol reads after befriending");
        Assert.Equal(["public", "friends"], await Texts(carol.Get<IPosts>(store)));

        await alice.UnfriendAsync(bob, Ct);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => bob.Get<IPosts>(store).Since(0, Ct));

        await bob.BefriendAsync(alice, Ct);
        await Eventually(os, () => Reads(bob.Get<IPosts>(store), "only bob"), "Bob reads after befriending again");
        Assert.Equal(["public", "friends", "only bob"], await Texts(bob.Get<IPosts>(store)));
    }

    [Theory, MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task AFriendsReadWakesASleepingStore(NeuronRuntimeKind kind)
    {
        await using var os = await Journey.Start(kind, _ => { }, Ct);
        var (alice, bob) = (os.Person("alice"), os.Person("bob"));
        await alice.BefriendAsync(bob, Ct);
        await PublishOneOfEach(alice, bob);
        var store = PostsOf(alice);
        await Eventually(os, () => Reads(bob.Get<IPosts>(store), "friends"), "Bob reads Alice's posts");

        await os.Runtime.Deactivate(store, TestContext.Current.CancellationToken);
        Assert.Equal(["public", "friends", "only bob"], await Texts(bob.Get<IPosts>(store)));
    }

    [Fact]
    public async Task AHiddenPostAnswersLikeAMissingOne()
    {
        await using var os = await Journey.Start(NeuronRuntimeKind.TestOS, _ => { }, Ct);
        var (alice, bob) = (os.Person("alice"), os.Person("bob"));
        await alice.BefriendAsync(bob, Ct);
        await PublishOneOfEach(alice, bob);
        var store = PostsOf(alice);
        var mine = (await alice.Get<IPosts>(store).Since(0, Ct)).Posts;
        var (hidden, shown) = (mine.Single(static post => post.Text == "owner only").Id, mine.Single(static post => post.Text == "only bob").Id);

        var visitor = bob.Get<IPosts>(store);
        await visitor.React(shown, "like", Ct);
        await visitor.Comment(shown, "nice", Ct);
        var missing = await Assert.ThrowsAsync<KeyNotFoundException>(() => visitor.React("no-such-post", "like", Ct));
        var refused = await Assert.ThrowsAsync<KeyNotFoundException>(() => visitor.React(hidden, "like", Ct));
        Assert.Equal(missing.Message.Replace("no-such-post", hidden, StringComparison.Ordinal), refused.Message);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => visitor.Comment(hidden, "let me in", Ct));

        var after = (await alice.Get<IPosts>(store).Since(0, Ct)).Posts;
        Assert.Equal(bob.Account, Assert.Single(after.Single(post => post.Id == shown).Reactions).Account);
        Assert.Equal("nice", Assert.Single(after.Single(post => post.Id == shown).Comments).Text);
        Assert.Empty(after.Single(post => post.Id == hidden).Reactions);
        Assert.Empty(after.Single(post => post.Id == hidden).Comments);
    }

    [Fact]
    public async Task APostHoldsMetadataAndIsReplacedByItsId()
    {
        await using var os = await Journey.Start(NeuronRuntimeKind.TestOS, _ => { }, Ct);
        var (alice, bob) = (os.Person("alice"), os.Person("bob"));
        await alice.BefriendAsync(bob, Ct);
        var posts = alice.Get<IPosts>(PostsOf(alice));
        var draft = new PostDraft(
            "An app to fork",
            Id: "post-notes",
            Title: "Notes",
            Audience: new Audience.Friends(),
            AttachmentCid: "cid:notes-1");

        Assert.Equal("post-notes", await posts.Publish(draft, Ct));
        await bob.Get<IPosts>(PostsOf(alice)).React("post-notes", "like", Ct);
        Assert.Equal("post-notes", await posts.Publish(draft with { Text = "An app to fork, again" }, Ct));

        var stored = Assert.Single((await posts.Since(0, Ct)).Posts);
        Assert.Equal(("post-notes", "An app to fork, again", "Notes", "cid:notes-1"), (stored.Id, stored.Text, stored.Title, stored.AttachmentCid));
        Assert.Equal(2, stored.Sequence);
        Assert.IsType<Audience.Friends>(stored.Audience);
        Assert.Equal(bob.Account, Assert.Single(stored.Reactions).Account);

        var seenByBob = Assert.Single((await bob.Get<IPosts>(PostsOf(alice)).Since(1, Ct)).Posts);
        Assert.Equal("An app to fork, again", seenByBob.Text);
    }
}
