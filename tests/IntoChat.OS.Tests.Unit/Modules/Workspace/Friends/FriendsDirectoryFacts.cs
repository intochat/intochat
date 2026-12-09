using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections.Sealing;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity;
using IntoChat.OS.Modules.Identity.Codes;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Codes;
using IntoChat.OS.Modules.Identity.Contracts.Handles;
using IntoChat.OS.Modules.Identity.Contracts.Keys;
using IntoChat.OS.Modules.Identity.Keys;
using IntoChat.OS.Runtime;
using IntoChat.OS.Tests.Support.Fakes;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.Workspace.Friends;

public sealed class FriendsDirectoryFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SearchMapsPublicProfilesAndFlagsFriendsPendingAndShortPrefixes()
    {
        var at = new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
        var state = new FriendsRecord
        {
            Friends = [new Friend(new AccountId("ada"), new BrainId("ada-brain"), "Ada", at)],
            OutgoingRequests =
            [
                new FriendRequest(
                    RequestId: "r1",
                    FromAccount: new AccountId("me"),
                    FromBrain: new BrainId("me-brain"),
                    FromHandle: "me",
                    FromName: "Me",
                    ToAccount: new AccountId("eve"),
                    ToBrain: new BrainId("eve-brain"),
                    ToHandle: "eve",
                    CreatedAt: at),
            ],
        };
        var profiles = new[]
        {
            new PublicProfileMetadata("ada", "ada-brain", "Ada Lovelace", "bio", "https://ada.test/a.png", []),
            new PublicProfileMetadata("adele", "adele-brain", "", "", "", []),
            new PublicProfileMetadata("eve", "eve-brain", "Eve", "", "", []),
        };
        Task<PublicProfileMetadata[]> Search(string prefix, int take) => Task.FromResult(
            profiles.Where(p => p.Handle.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Take(take).ToArray());

        var found = (await FriendsQueryService.SearchHandlesAsync(
            state,
            "@ad",
            10,
            Search,
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance)).Results;

        Assert.Equal(["ada", "adele"], found.Select(static row => row.Handle));
        Assert.True(found[0].AlreadyFriend);
        Assert.False(found[1].AlreadyFriend);
        Assert.Equal("https://ada.test/a.png", found[0].AvatarUrl);
        Assert.Equal("adele", found[1].DisplayName);

        var pending = (await FriendsQueryService.SearchHandlesAsync(
            state,
            "eve",
            10,
            Search,
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance)).Results;
        Assert.True(Assert.Single(pending).HasPendingRequest);

        Assert.Empty((await FriendsQueryService.SearchHandlesAsync(
            state,
            "a",
            10,
            Search,
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance)).Results);
    }

    [Fact]
    public void ALinkedDirectThreadWinsOverATitleMatch()
    {
        var now = new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
        var friend = new Friend(
            new AccountId("ben"),
            new BrainId("ben"),
            "Ben",
            now,
            DirectThread: ThreadRef.Local(new BrainId("alice"), "dm-42").ToWire());
        var linked = new ThreadEntry("dm-42", "Weekend trip", now, false, Kind: ThreadKind.DirectPerson);
        var titled = new ThreadEntry("dm-99", "Ben", now, false, Kind: ThreadKind.DirectPerson);

        Assert.Equal("dm-42", FriendsDomain.ResolveDirectThreadId(new BrainId("alice"), friend, [linked, titled]));
    }

    [Fact]
    public void Domain_rules_normalize_handles_enforce_pinning_throttle_and_verify_signatures()
    {
        Assert.Equal("alice-1", FriendsDomain.ValidateHandle("  @Alice-1  ", "handle"));
        Assert.Throws<ArgumentException>(() => FriendsDomain.ValidateHandle("ab", "handle"));
        Assert.Throws<ArgumentException>(() => FriendsDomain.ValidateHandle("bad_handle!", "handle"));

        var now = new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
        var pending = new PendingFriendCode[]
        {
            new("h1", now.AddMinutes(-1), Code: "EXPD-1111-2222", IsShortCode: true),
            new("h2", now.AddMinutes(10), Code: null, IsShortCode: false),
            new("h3", now.AddMinutes(15), Code: "ABCD-EFGH-JKMN", IsShortCode: true),
            new("h4", now.AddHours(24), Code: "WXYZ-1234-5678", IsShortCode: false),
        };
        var active = FriendsDomain.ActiveCodes(pending, now);
        Assert.Equal(2, active.Length);
        Assert.Equal("WXYZ-1234-5678", active[0].Code);
        Assert.False(active[0].IsShortCode);
        Assert.Equal("ABCD-EFGH-JKMN", active[1].Code);
        Assert.True(active[1].IsShortCode);

        var (misses, since) = FriendsDomain.CalculateMissWindow(Code.MaxMisses, now.AddMinutes(-5), now);
        Assert.True(FriendsDomain.IsLockedOut(misses));
        Assert.Equal(now.AddMinutes(-5), since);
        var (resetMisses, resetSince) = FriendsDomain.CalculateMissWindow(Code.MaxMisses, now.AddDays(-2), now);
        Assert.Equal(0, resetMisses);
        Assert.Equal(now, resetSince);

        using var pairA = BrainKeyPair.Generate();
        using var pairB = BrainKeyPair.Generate();
        var keysA = pairA.ExportPublicKeys();
        var keysB = pairB.ExportPublicKeys();
        var initial = FriendsDomain.UpsertFriend([], new Friend(new AccountId("bob"), new BrainId("bob"), "Bob", now, keysA));
        Assert.Single(initial);
        Assert.Throws<CryptographicException>(() =>
            FriendsDomain.UpsertFriend(initial, new Friend(new AccountId("bob"), new BrainId("bob"), "Bob", now, keysB)));
        Assert.Throws<CryptographicException>(() =>
            FriendsDomain.UpsertFriend(initial, new Friend(new AccountId("eve"), new BrainId("bob"), "Eve", now, keysA)));

        // Direct thread matching resolves remote brain, deterministic DM id, and title without I/O.
        var bob = new Friend(new AccountId("bob"), new BrainId("bob-brain"), "Bob Builder", now, keysA);
        var remoteDm = new ThreadEntry("bob-brain/conversations/dm-1", "Anything", now, false,
            Thread: new NeuronId(new BrainId("bob-brain"), IConversation.Type, "conversations/dm-1"),
            Kind: ThreadKind.DirectPerson);
        Assert.Equal(remoteDm.Id, FriendsDomain.ResolveDirectThreadId(new BrainId("alice"), bob, [remoteDm]));

        var localDm = new ThreadEntry("dm-local-1", "Bob Builder", now, false,
            Thread: new NeuronId(new BrainId("alice"), IConversation.Type, "conversations/dm-local-1"),
            Kind: ThreadKind.DirectPerson);
        Assert.Equal(localDm.Id, FriendsDomain.ResolveDirectThreadId(new BrainId("alice"), bob, [localDm]));

        // Signature verification succeeds on valid request and throws on tampering.
        var payload = FriendsDomain.FriendRequestPayloadBytes("req-1", new BrainId("alice"), new BrainId("bob"), now);
        var sig = Convert.ToBase64String(pairA.SigningKey.SignData(payload, HashAlgorithmName.SHA256));
        var req = new FriendRequest("req-1", new AccountId("alice"), new BrainId("alice"), "alice", "Alice",
            new AccountId("bob"), new BrainId("bob"), "bob", now, FriendRequestStatus.Pending,
            FromPublicKeys: keysA, SignatureBase64: sig);
        FriendsDomain.VerifyFriendRequestSignature(req, keysA);
        Assert.Throws<CryptographicException>(() =>
            FriendsDomain.VerifyFriendRequestSignature(req with { RequestId = "req-tampered" }, keysA));
    }

    [Fact]
    public async Task GetDirectory_projects_snapshot_resolves_direct_threads_in_one_call_and_serializes_camel_case()
    {
        await using var env = await FriendsTestEnv.StartAsync();

        // Set profile & handles for Alice and Bob
        using (env.As("alice"))
        {
            await env.Profile("alice").UpdateProfile("alice", "Alice A.", "Builder", []);
            await env.Handle("alice").Claim("alice");
        }
        using (env.As("bob"))
        {
            await env.Profile("bob").UpdateProfile("bob", "Bob B.", "Designer", []);
            await env.Handle("bob").Claim("bob");
        }

        // Alice mints both a 15m short code and a 24h code, and Bob redeems the 24h one.
        Code longCode, shortCode;
        using (env.As("alice"))
        {
            longCode = await env.Friends("alice").Mint();
            shortCode = await env.Friends("alice").MintShortCode();
        }
        using (env.As("bob"))
        {
            await env.Friends("bob").Redeem(longCode);
        }

        // Create a DirectPerson thread on Alice's brain for Bob (no IConversation.State call needed).
        string dmEntryId;
        using (env.As("alice"))
        {
            var dmRoom = await env.Threads("alice").CreateShared("Bob B.", ThreadKind.DirectPerson);
            dmEntryId = Threads.EntryIdFor(new BrainId("alice"), dmRoom);
        }

        FriendsDirectoryDto dir;
        using (env.As("alice"))
        {
            dir = await env.Friends("alice").GetDirectory(Ct);
        }

        Assert.Equal("alice", dir.OwnHandle);
        Assert.Equal("Alice A.", dir.OwnDisplayName);
        var bobEntry = Assert.Single(dir.Friends);
        Assert.Equal("bob", bobEntry.Account.Value);
        Assert.Equal("bob", bobEntry.Brain.Value);
        Assert.Equal("Bob B.", bobEntry.DisplayName);
        Assert.Equal(dmEntryId, bobEntry.DirectThreadId);
        Assert.True(bobEntry.HasPublicKeys);
        var activeCode = Assert.Single(dir.ActiveCodes);
        Assert.Equal(shortCode.Value, activeCode.Code);
        Assert.True(activeCode.IsShortCode);

        // Verify exact camelCase JSON schema for Flutter FriendsClient parity.
        var json = JsonSerializer.Serialize(dir, FriendsJson.Default.FriendsDirectoryDto);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal("alice", root.GetProperty("ownHandle").GetString());
        Assert.Equal("Alice A.", root.GetProperty("ownDisplayName").GetString());
        var friendJson = root.GetProperty("friends")[0];
        Assert.Equal("bob", friendJson.GetProperty("account").GetString());
        Assert.Equal("bob", friendJson.GetProperty("brain").GetString());
        Assert.Equal("Bob B.", friendJson.GetProperty("displayName").GetString());
        Assert.Equal(dmEntryId, friendJson.GetProperty("directThreadId").GetString());
        Assert.True(friendJson.GetProperty("hasPublicKeys").GetBoolean());
        var codeJson = root.GetProperty("activeCodes")[0];
        Assert.Equal(shortCode.Value, codeJson.GetProperty("code").GetString());
        Assert.True(codeJson.GetProperty("isShortCode").GetBoolean());
    }

    [Fact]
    public async Task Friend_requests_pin_keys_only_on_accept_support_cancel_and_emit_friends_changed_for_all_mutations()
    {
        var keyDir = new RecordingKeyDirectory();
        await using var env = await FriendsTestEnv.StartAsync(keyDir);

        var aliceSignals = new ConcurrentQueue<FriendsChanged>();
        var bobSignals = new ConcurrentQueue<FriendsChanged>();
        await env.Os.ClusterListeners.Listen<FriendsChanged>("friends-unit-test", (publisher, signal, _) =>
        {
            if (publisher.Brain.Value == "alice") { aliceSignals.Enqueue(signal); }
            if (publisher.Brain.Value == "bob") { bobSignals.Enqueue(signal); }
            return Task.CompletedTask;
        });

        using (env.As("alice"))
        {
            await env.Profile("alice").UpdateProfile("alice", "Alice", "", []);
            await env.Handle("alice").Claim("alice");
        }
        using (env.As("bob"))
        {
            await env.Profile("bob").UpdateProfile("bob", "Bob", "", []);
            await env.Handle("bob").Claim("bob");
        }
        using (env.As("carol"))
        {
            await env.Profile("carol").UpdateProfile("carol", "Carol", "", []);
            await env.Handle("carol").Claim("carol");
        }

        // 1. Mint + Revoke -> emits "mint" and "revoke"
        using (env.As("alice"))
        {
            var code = await env.Friends("alice").MintShortCode();
            await env.Friends("alice").Revoke(code);
        }

        // 2. LookupHandle without Orleans.IGrainFactory registered in DI
        using (env.As("alice"))
        {
            var lookup = await env.Friends("alice").LookupHandle("@bob");
            Assert.True(lookup.Found);
            Assert.Equal("bob", lookup.Brain!.Value.Value);
            Assert.False(lookup.AlreadyFriend);
        }

        // 3. SendFriendRequest -> ReceiveFriendRequest MUST NOT pin keys!
        FriendRequest sentToBob;
        using (env.As("alice"))
        {
            sentToBob = await env.Friends("alice").SendFriendRequest("@bob", "hi bob");
        }
        await env.Os.Idle();
        Assert.Empty(keyDir.Pins);

        // 4. CancelFriendRequest transitions outgoing request to Cancelled and emits "request-cancelled"
        using (env.As("alice"))
        {
            await env.Friends("alice").CancelFriendRequest(sentToBob.RequestId, Ct);
            var outgoing = await env.Friends("alice").OutgoingRequests();
            Assert.Equal(FriendRequestStatus.Cancelled, Assert.Single(outgoing).Status);
        }
        await env.Os.Idle();
        Assert.Contains(aliceSignals, s => s.Action == "request-cancelled" && s.SubjectId == sentToBob.RequestId);

        // 5. Send again to Bob, then Bob accepts -> keys ARE pinned on both sides on accept!
        FriendRequest sentAgain;
        using (env.As("alice"))
        {
            sentAgain = await env.Friends("alice").SendFriendRequest("@bob", "second try");
        }
        Assert.Empty(keyDir.Pins);

        using (env.As("bob"))
        {
            var added = await env.Friends("bob").AcceptFriendRequest(sentAgain.RequestId);
            Assert.Equal("alice", added.Account.Value);
        }
        await env.Os.Idle();
        Assert.Contains(keyDir.Pins, p => p.Peer.Value == "alice");
        Assert.Contains(keyDir.Pins, p => p.Peer.Value == "bob");

        // 6. Send to Carol and Carol declines -> emits "request-declined"
        FriendRequest sentToCarol;
        using (env.As("alice"))
        {
            sentToCarol = await env.Friends("alice").SendFriendRequest("@carol", "hi carol");
        }
        using (env.As("carol"))
        {
            await env.Friends("carol").DeclineFriendRequest(sentToCarol.RequestId);
        }
        await env.Os.Idle();

        // 7. Unfriend Bob -> emits "unfriend"
        using (env.As("alice"))
        {
            await env.Friends("alice").Unfriend(new AccountId("bob"));
        }

        // 8. Code Redeem -> emits "redeem"
        Code redeemCode;
        using (env.As("carol")) { redeemCode = await env.Friends("carol").Mint(); }
        using (env.As("alice")) { await env.Friends("alice").Redeem(redeemCode); }
        await env.Os.Idle();

        var aliceActions = aliceSignals.Select(s => s.Action).ToHashSet(StringComparer.Ordinal);
        var bobActions = bobSignals.Select(s => s.Action).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("mint", aliceActions);
        Assert.Contains("revoke", aliceActions);
        Assert.Contains("request-sent", aliceActions);
        Assert.Contains("request-cancelled", aliceActions);
        Assert.Contains("request-accepted", aliceActions);
        Assert.Contains("request-declined", aliceActions);
        Assert.Contains("unfriend", aliceActions);
        Assert.Contains("redeem", aliceActions);
        Assert.Contains("request-received", bobActions);
        Assert.Contains("request-accepted", bobActions);
        Assert.Contains("unfriend", bobActions);
    }

    [Fact]
    public async Task Cross_brain_callers_are_refused_and_legacy_social_neurons_are_deleted()
    {
        await using var env = await FriendsTestEnv.StartAsync();

        using (env.As("bob"))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => env.Friends("alice").GetDirectory(Ct));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => env.Friends("alice").CancelFriendRequest("req-1", Ct));
        }

        var workspaceTypes = typeof(AppsModule).Assembly.GetTypes();
        Assert.DoesNotContain(workspaceTypes, t => t.GetCustomAttributes(typeof(NeuronAttribute), false).Cast<NeuronAttribute>().Any(n => n.Type is "roster" or "huddle.room"));
        Assert.DoesNotContain(typeof(IntoChat.OS.Apps.Settings.SettingsApp).Assembly.GetTypes(),
            t => t.GetCustomAttributes(typeof(NeuronAttribute), false).Cast<NeuronAttribute>().Any(n => n.Type == "app.friends"));
    }

    private sealed class RecordingKeyDirectory : IBrainKeyDirectory
    {
        public ConcurrentQueue<(BrainId Owner, BrainId Peer, BrainPublicKeys Keys)> Pins { get; } = new();

        public ValueTask<BrainPublicKeys?> GetPinnedKeysAsync(BrainId brainId, CancellationToken ct = default)
            => ValueTask.FromResult<BrainPublicKeys?>(Pins.LastOrDefault(p => p.Peer == brainId).Keys);

        public ValueTask PinAsync(BrainId brainId, BrainPublicKeys publicKeys, CancellationToken ct = default)
        {
            Pins.Enqueue((default, brainId, publicKeys));
            return ValueTask.CompletedTask;
        }

        public ValueTask PinForAsync(BrainId localBrain, BrainId remoteBrain, BrainPublicKeys publicKeys, CancellationToken ct = default)
        {
            _ = ct;
            Pins.Enqueue((localBrain, remoteBrain, publicKeys));
            return ValueTask.CompletedTask;
        }

        public ValueTask<IDisposable> BeginTransientHandshakeKeyAsync(BrainId localBrain, BrainId remoteBrain, BrainPublicKeys candidateKeys, CancellationToken ct = default)
            => ValueTask.FromResult<IDisposable>(new NoOpDisposable());

        public ValueTask RotateAsync(BrainKeyRotationProof proof, CancellationToken ct = default)
            => ValueTask.CompletedTask;

        private sealed class NoOpDisposable : IDisposable
        {
            public void Dispose() { }
        }
    }

    private sealed class InMemoryCodeBook : ICodeBook
    {
        private readonly ConcurrentDictionary<string, CodeTarget> _targets = new(StringComparer.Ordinal);

        public Task<string> HashOf(Code code)
            => Task.FromResult(Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(code.Value))));

        public async Task<string> Bind(Code code, CodePurpose purpose, BrainId brain, string reference, DateTimeOffset expiresAt)
        {
            var hash = await HashOf(code);
            _targets[hash] = new CodeTarget(brain, reference, expiresAt);
            return hash;
        }

        public Task<CodeTarget?> Find(CodePurpose purpose, string hash)
        {
            _ = purpose;
            return Task.FromResult(_targets.TryGetValue(hash, out var target) ? target : null);
        }

        public Task<CodeTarget?> Lookup(CodePurpose purpose, string hash) => Find(purpose, hash);

        public Task Spend(string hash)
        {
            _targets.TryRemove(hash, out _);
            return Task.CompletedTask;
        }
    }

    private sealed class StaticBrainOwners : IBrainOwners
    {
        public Task<string?> OwnerAccount(BrainId brain, CancellationToken cancellationToken = default)
            => Task.FromResult<string?>(brain.Value);
    }

    private sealed class FriendsTestEnv : IAsyncDisposable
    {
        public required TestOS Os { get; init; }
        public required ServiceProvider Services { get; init; }

        public static Task<FriendsTestEnv> StartAsync(IBrainKeyDirectory? keyDirectory = null)
        {
            TestOS? os = null;
            var sc = new ServiceCollection();
            sc.AddLogging();
            sc.AddSingleton(_ => os!.Edge);
            sc.AddSingleton(_ => os!.Callers);
            sc.AddSingleton(_ => os!.Proxies);
            sc.AddSingleton<IBrainSecretSealer, InMemoryBrainSecretSealer>();
            sc.AddSingleton<ICodeBook, InMemoryCodeBook>();
            sc.AddSingleton<IBrainOwners>(new StaticBrainOwners());
            if (keyDirectory is not null)
            {
                sc.AddSingleton(keyDirectory);
            }

            var sp = sc.BuildServiceProvider();
            os = TestOS.Local(o => o.Services = sp);
            os.RegisterCatalog();
            os.Register(typeof(IdentityModule).Assembly);
            os.Register(typeof(FlutterModule).Assembly);

            return Task.FromResult(new FriendsTestEnv { Os = os, Services = sp });
        }

        public IDisposable As(string brain)
            => Os.Edge.Enter(TestCallers.Stand(Os.Edge.Person(brain, brain, new BrainId(brain)), Standing.Owner));

        public IFriends Friends(string brain) => Os.Get<IFriends>(FriendsDefaults.Id(brain));
        public IProfile Profile(string brain) => Os.Get<IProfile>(new NeuronId(new BrainId(brain), "os.profile", "profile"));
        public IThreadDirectory Threads(string brain) => Os.Get<IThreadDirectory>(new NeuronId(new BrainId(brain), IntoChat.OS.Modules.Flutter.Conversations.Threads.Type, IThreadDirectory.DefaultKey));
        public IHandleDirectory Handle(string handle) => Os.Get<IHandleDirectory>(IHandleDirectory.IdOf(handle));

        public async ValueTask DisposeAsync()
        {
            await Os.DisposeAsync();
            await Services.DisposeAsync();
        }
    }
}
