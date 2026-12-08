using System.Reflection;
using System.Text;
using DigitalBrain;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Social;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Keys;
using IntoChat.OS.Modules.Identity.Keys;

namespace IntoChat.OS.Tests.Unit.Modules.Catalog.Friends;

// Frozen stored state of what people share with each other: the roster, the profile with its posts, the post store, a room,
// the index of rooms a person was invited to, both sides of the file-share door, and the brain's sealed key pair. A neuron's state is written through
// RuntimeProtocol as JSON with no type name (KernelState.Write), so the JSON files pin what is in a brain. A record written
// by today's code has to read back after every later change to these records. UPDATE_GOLDEN=1 rewrites the files.
public sealed class FriendsStoredStateFacts
{
    private static readonly DateTimeOffset At = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    static FriendsStoredStateFacts()
    {
        // What AppsModule.ConfigureServices registers before a brain reads or writes these records.
        RuntimeProtocol.Register(CatalogContractsJson.Default);
        RuntimeProtocol.Register(FriendsJson.Default);
        // What the identity module registers (PlatformHosting).
        RuntimeProtocol.Register(BrainKeysJson.Default);
    }

    // The roster after its private keys moved to the identity module: the same record, the two fields null.
    private static FriendsRecord RosterWithoutKeys()
    {
        var roster = Roster();
        roster.SigningKeyPkcs8 = null;
        roster.ExchangeKeyPkcs8 = null;
        return roster;
    }

    // The brain's key pair as the identity module stores it: both private halves sealed, the public halves in the clear.
    private static BrainKeysState Keys() => new()
    {
        SigningKey = new() { KeyId = "brain:AAAA", Cipher = "BBBB" },
        ExchangeKey = new() { KeyId = "brain:CCCC", Cipher = "DDDD" },
        SigningPublicKey = [1, 2, 3],
        ExchangePublicKey = [4, 5, 6],
    };

    private static FriendsRecord Roster() => new()
    {
        Pending = [new PendingFriendCode("0A1B2C", At.AddHours(24))],
        Refused = 2,
        Friends =
        [
            new Friend(new AccountId("ben"), new BrainId("ben"), "Ben", At, new BrainPublicKeys([1, 2, 3], [4, 5, 6])),
            new Friend(new AccountId("eve"), new BrainId("eve-brain"), "Eve", At.AddDays(1)),
        ],
        Misses = 1,
        MissesSince = At.AddMinutes(5),
        Groups = [new GroupInvite(new BrainId("ben"), ConversationId.Parse("c-0123456789abcdef0123456789abcdef"), "Trip", new AccountId("ben"))],
        SigningKeyPkcs8 = [7, 8, 9],
        ExchangeKeyPkcs8 = [10, 11, 12],
    };

    private static ProfileState Profile() => new(
        "ada",
        "Builds things",
        ["calculator", "files"],
        [
            new ProfilePostItem(
                "post-2",
                "An app to fork",
                At.AddDays(2),
                "friends",
                "Notes",
                "customer-notes",
                "// template",
                [new PostEmbeddedApp("main", "customer-notes", "Customer Notes", "ada/app/customer-notes")],
                "post-1",
                new Dictionary<string, string> { ["App.cs"] = "// unit source" },
                "ada")
            { Audience = new Audience.Only([new AccountId("ben")]) },
            new ProfilePostItem("post-1", "Hello", At, "public") { Audience = new Audience.Friends() },
            new ProfilePostItem("post-0", "From before audiences", At.AddDays(-1), "family"),
        ],
        "Ada",
        "https://example.test/ada.png",
        [new ProfileFriend("ben", "ben", "Ben", "friends", At, "ben", true)],
        ["customer-notes"]);

    // The post store as its first version wrote it (pinned by 84b289787, kept as PostsState.before-audience.json): a post
    // had a frozen account list and nothing of what a profile post held.
    private static PostsState PostsBeforeAudience() => new(
        [
            new SocialPost("p1", "ada", "Hello Ben", ["ben"], [new PostReaction("ben", "like", At.AddMinutes(1))], [new PostComment("c1", "ben", "Nice", At.AddMinutes(2))], 1, At),
            new SocialPost("p2", "ada", "My app", ["ben", "eve"], [], [], 2, At.AddHours(1), new AppDefinitionShare("customer-notes", "Customer Notes", [new SharedSourceFile("App.cs", "// unit source")])),
        ],
        2);

    // The post store now: the same two posts, and posts that carry an audience rule and what a profile post held.
    private static PostsState Posts() => new(
        [
            .. PostsBeforeAudience().Posts,
            new SocialPost(
                "post-2",
                "ada",
                "An app to fork",
                ["ben"],
                [],
                [],
                3,
                At.AddDays(2),
                new AppDefinitionShare("customer-notes", "Notes", [new SharedSourceFile("App.cs", "// unit source")]),
                "Notes",
                new Audience.Only([new AccountId("ben")]),
                [new PostEmbeddedApp("main", "customer-notes", "Customer Notes", "ada/app/customer-notes")],
                "post-1",
                "// template"),
            new SocialPost("p4", "ada", "For my friends", [], [], [], 4, At.AddDays(3), Audience: new Audience.Friends()),
            new SocialPost("p5", "ada", "For everyone", [], [], [], 5, At.AddDays(3), Audience: new Audience.Public()),
        ],
        5,
        ProfileImported: true);

    // The roster after its invitations moved to the thread directory: the same record, the list empty.
    private static FriendsRecord RosterWithoutGroups()
    {
        var roster = RosterWithoutKeys();
        roster.Groups = [];
        return roster;
    }

    private static FileSharesRecord Door() => new()
    {
        Shares =
        [
            new WorkspaceShare("s1", "ben", "/work/trip", true, ShareRole.Editor, At),
            new WorkspaceShare("s2", "eve", "/work/notes.txt", false, ShareRole.Viewer, At.AddDays(1), Broken: true),
        ],
        Saves = [new FileShareSave("/work/trip/day1/b.txt", "ben", At.AddHours(2))],
    };

    private static SharedWithMeRecord SharedWithMe() => new()
    {
        Pointers = [new SharedPointer("ada", "ada", "s1", "/work/trip", true, ShareRole.Editor)],
    };

    private static readonly (string File, Func<object> Sample)[] Stored =
    [
        ("FriendsRecord.json", Roster),
        ("FriendsRecord.empty.json", static () => new FriendsRecord()),
        ("FriendsRecord.keys-moved.json", RosterWithoutKeys),
        ("FriendsRecord.groups-moved.json", RosterWithoutGroups),
        ("BrainKeysState.json", Keys),
        ("BrainKeysState.empty.json", static () => new BrainKeysState()),
        ("ProfileState.json", Profile),
        ("PostsState.json", Posts),
        ("FileSharesRecord.json", Door),
        ("SharedWithMeRecord.json", SharedWithMe),
    ];

    [Fact]
    public void AllStoredRecordsRoundTripAsFrozenJsonIgnoreUnknownFieldsAndNeverLeakClrNames()
    {
        foreach (var (file, sampleFactory) in Stored)
        {
            var sample = sampleFactory();
            Pin(file, RuntimeProtocol.SerializeToUtf8Bytes(sample, sample.GetType()));

            var storedBytes = File.ReadAllBytes(Golden(file));
            var stored = Encoding.UTF8.GetString(storedBytes);
            Assert.DoesNotContain("IntoChat", stored, StringComparison.Ordinal);

            var read = RuntimeProtocol.Deserialize(storedBytes, sample.GetType());
            Assert.Equivalent(sample, read, strict: true);

            Assert.StartsWith("{", stored, StringComparison.Ordinal);
            var widened = "{\"addedLater\":{\"any\":[1,2]}," + stored[1..];
            var widenedRead = RuntimeProtocol.Deserialize(Encoding.UTF8.GetBytes(widened), sample.GetType());
            Assert.Equivalent(sample, widenedRead, strict: true);
        }
    }

    // A post store written by the first version reads back with every later member at its default: no audience rule (the
    // frozen list is the audience), no title, no embedded apps, no fork trace, and the profile's posts not yet copied in
    // (which is what starts the one-time copy). The file is the one 84b289787 pinned, byte
    // for byte; it is read here and never rewritten.
    [Fact]
    public void APostStoreOfTheFirstVersionStillReads()
    {
        var stored = File.ReadAllBytes(Golden("PostsState.before-audience.json"));
        Assert.Equal(FirstVersionPosts, Encoding.UTF8.GetString(stored));

        var read = (PostsState)RuntimeProtocol.Deserialize(stored, typeof(PostsState))!;
        Assert.Equivalent(PostsBeforeAudience(), read, strict: true);
        Assert.False(read.ProfileImported);
        Assert.All(read.Posts, static post => Assert.Equal((null, null, null, null, null), ((object?)post.Audience, post.Title, post.EmbeddedApps, post.ForkedFrom, post.TemplateSource)));

        // What this version writes for those posts has the same members with the same values, and the new ones as null:
        // a brain that still runs the first version ignores them (ARecordWithAFieldThisVersionDoesNotKnowStillReads).
        var rewritten = Encoding.UTF8.GetString(RuntimeProtocol.SerializeToUtf8Bytes(read, typeof(PostsState)));
        Assert.Equal(
            FirstVersionPosts,
            rewritten
                .Replace(",\"title\":null,\"audience\":null,\"embeddedApps\":null,\"forkedFrom\":null,\"templateSource\":null", "", StringComparison.Ordinal)
                .Replace(",\"profileImported\":false", "", StringComparison.Ordinal));
    }

    private const string FirstVersionPosts = """{"posts":[{"id":"p1","author":"ada","text":"Hello Ben","audienceAccounts":["ben"],"reactions":[{"account":"ben","kind":"like","at":"2026-01-02T03:05:05+00:00"}],"comments":[{"id":"c1","author":"ben","text":"Nice","at":"2026-01-02T03:06:05+00:00"}],"sequence":1,"createdAt":"2026-01-02T03:04:05+00:00","sharedApp":null},{"id":"p2","author":"ada","text":"My app","audienceAccounts":["ben","eve"],"reactions":[],"comments":[],"sequence":2,"createdAt":"2026-01-02T04:04:05+00:00","sharedApp":{"appId":"customer-notes","title":"Customer Notes","files":[{"path":"App.cs","content":"// unit source"}]}}],"nextSequence":2}""";

    [Fact]
    public void NeuronsContractsKeyStoreAndSignalsKeepFrozenIdentifiersAndPrivacyRules()
    {
        var rosterBefore = (FriendsRecord)RuntimeProtocol.Deserialize(
            """{"pending":[{"hash":"0A1B","expiresAt":"2026-11-21T00:00:00+00:00"}],"refused":3}"""u8, typeof(FriendsRecord))!;
        Assert.Equal(("0A1B", 3), (rosterBefore.Pending.Single().Hash, rosterBefore.Refused));
        Assert.Null(rosterBefore.Friends);
        Assert.Empty(rosterBefore.Groups);
        Assert.Null(rosterBefore.SigningKeyPkcs8);
        Assert.Null(rosterBefore.ExchangeKeyPkcs8);

        Assert.Equal(
            [
                "files.shared-with-me|state",
                "files.shares|state",
                "friends.links|state",
                "identity.brain-keys|state",
                "os.profile|state",
                "social.posts|state",
            ],
            new[] { typeof(FriendsNeuron), typeof(ProfileNeuron), typeof(PostsNeuron), typeof(FileSharesNeuron), typeof(SharedWithMeNeuron), typeof(BrainKeysNeuron) }
                .Select(static type => type.GetCustomAttribute<NeuronAttribute>(false)!)
                .Select(static neuron => $"{neuron.Type}|{neuron.State ?? "state"}")
                .Order(StringComparer.Ordinal));

        Assert.Equal("owner/friends.links/friends", FriendsDefaults.Id("owner").ToString());
        Assert.Equal("owner/identity.brain-keys/keys", IBrainKeys.Id(new BrainId("owner")).ToString());
        Assert.Equal(FriendsDefaults.TypeName, IBrainKeys.RosterType);
        Assert.Equal("owner/files.shares/files/shares", FileSharesDefaults.Id("owner").ToString());
        Assert.Equal("owner/files.shared-with-me/files/shared-with-me", SharedWithMeDefaults.Id("owner").ToString());
        Assert.Equal("default", IPosts.DefaultKey);

        Assert.Equal(
            [
                "IntoChat.OS.Modules.Apps.IFileShares|files.shares|files.shares",
                "IntoChat.OS.Modules.Apps.IFriends|friends|friends.links",
                "IntoChat.OS.Modules.Apps.IProfile|os.profile|os.profile",
                "IntoChat.OS.Modules.Apps.ISharedWithMe|files.shared-with-me|files.shared-with-me",
                "IntoChat.OS.Modules.Apps.Social.IPosts|social.posts|social.posts",
                "IntoChat.OS.Modules.Identity.Contracts.Keys.IBrainKeys|identity.brain-keys|identity.brain-keys",
            ],
            new[] { typeof(IFriends), typeof(IProfile), typeof(IPosts), typeof(IFileShares), typeof(ISharedWithMe), typeof(IBrainKeys) }
                .Select(static contract => $"{contract.FullName}|{contract.GetCustomAttribute<NeuronAliasAttribute>(false)!.Alias}|{PlainNeuronContracts.TypeOf(contract)}")
                .Order(StringComparer.Ordinal));

        Assert.NotNull(typeof(IBrainKeys).GetCustomAttribute<DigitalBrain.Access.InternalAttribute>(false));
        Assert.Null(typeof(IBrainKeys).GetCustomAttribute<DigitalBrain.Access.ShareableAttribute>(false));
        Assert.Null(typeof(IBrainKeys).GetCustomAttribute<OfferedAttribute>(false));
        Assert.All(typeof(IBrainKeys).GetMethods().Where(static method => !method.IsStatic), static method => Assert.Empty(method.GetCustomAttributes<DigitalBrain.Access.AccessAttribute>(false)));
        Assert.All(typeof(IBrainKeys).GetMethods().Where(static method => !method.IsStatic), static method => Assert.Contains(method.ReturnType, new[] { typeof(Task<BrainPublicKeys>), typeof(Task<BrainPublicKeys?>) }));
        Assert.Null(typeof(BrainKeysState).GetCustomAttribute<DigitalBrain.State.ExportableStateAttribute>(false));

        Assert.Equal("os.profile.changed", typeof(ProfileChanged).GetCustomAttribute<SignalAttribute>(false)!.Alias);
        Assert.Equal("files.shares.changed", typeof(FileSharesChanged).GetCustomAttribute<SignalAttribute>(false)!.Alias);
        Assert.Equal("files.share.served", typeof(FileShareServed).GetCustomAttribute<SignalAttribute>(false)!.Alias);
    }

    private static string Golden(string name) => Path.Combine(AppContext.BaseDirectory, "FriendsGolden", name);

    private static void Pin(string name, byte[] actual)
    {
        Assert.NotEmpty(actual);
        if (Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1")
        {
            var source = Path.Combine(Path.GetDirectoryName(IntoChat.OS.Aspire.Hosting.Tests.Unit.DeploymentSnapshot.ProjectPath("IntoChat.OS.Tests.Unit"))!, "Modules", "Workspace", "Friends", "Golden", name);
            Directory.CreateDirectory(Path.GetDirectoryName(source)!);
            File.WriteAllBytes(source, actual);
            Directory.CreateDirectory(Path.GetDirectoryName(Golden(name))!);
            File.WriteAllBytes(Golden(name), actual);
            return;
        }
        Assert.True(File.Exists(Golden(name)), $"Golden file {name} is missing; run with UPDATE_GOLDEN=1 once.");
        Assert.Equal(Encoding.UTF8.GetString(File.ReadAllBytes(Golden(name))), Encoding.UTF8.GetString(actual));
    }
}
