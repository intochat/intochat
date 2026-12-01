using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections.Sealing;
using DigitalBrain.Components;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.OS.Tests.Support.Fakes;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Apps.Social;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Host.Surface;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Social;
using IntoChat.OS.Modules.Flutter;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Modules.Notifications;
using IntoChat.OS.Modules.UI;
using IntoChat.OS.Apps.Tests.Unit;
using IntoChat.OS.Tests;
using IntoChat.Sdk;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Apps.Ino;

public sealed class ArcMessengerAndGuestMiniAppFacts
{
    private static readonly BrainId AliceBrain = new("alice");
    private static readonly BrainId BobBrain = new("bob");
    private static readonly BrainId EveBrain = new("eve");

    [Theory]
    [InlineData("alice", InoArcSidebar.AddFriendKey, "Share your friend code")]
    [InlineData("try-0123456789abcdef", InoArcSidebar.SaveBrainForFriendsKey, "Save yours to add friends")]
    public void FriendsAndRoomsShowsEvenWithNoFriendsYet(string hostBrainId, string actionKey, string hint)
    {
        var shelf = new ThreadShelf(Favourites: [], Pinned: [], Folders: [], Entries: [], TotalUnread: 0);

        var json = JsonSerializer.Serialize(
            InoArcSidebar.RenderSidebar(new InoAppState(), shelf, null, "main", hostBrainId),
            new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

        Assert.Contains(InoArcSidebar.FriendsSectionTitle, json, StringComparison.Ordinal);
        Assert.Contains(actionKey, json, StringComparison.Ordinal);
        Assert.Contains(hint, json, StringComparison.Ordinal);
    }

    [Fact]
    public void AFavouritedSessionStaysInTodayAndClearShowsOnlyWhenItHasSomethingToArchive()
    {
        ThreadEntry favourite = new("fav-1", "Starred Plan", DateTimeOffset.UtcNow, false, IsFavourite: true, Kind: ThreadKind.DirectAssistant);
        ThreadEntry plain = new("today-1", "Quick Question", DateTimeOffset.UtcNow, false, Kind: ThreadKind.DirectAssistant);
        var options = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        string Render(params ThreadEntry[] entries) => JsonSerializer.Serialize(
            InoArcSidebar.RenderSidebar(new InoAppState(), new ThreadShelf([.. entries.Where(static e => e.IsFavourite)], [], [], entries, 0), null, "main", "alice"),
            options);

        var onlyFavourite = Render(favourite);
        Assert.Contains("session-today-fav-1", onlyFavourite, StringComparison.Ordinal);
        Assert.DoesNotContain(InoArcSidebar.ClearTodayKey, onlyFavourite, StringComparison.Ordinal);

        var both = Render(favourite, plain);
        Assert.Contains("session-today-fav-1", both, StringComparison.Ordinal);
        Assert.Contains(InoArcSidebar.ClearTodayKey, both, StringComparison.Ordinal);
    }

    [Fact]
    public void ArcSidebarRenders264pxSplitPaneWithAllSectionsAndTrustHeaderBadges()
    {
        var entries = new ThreadEntry[]
        {
            new("fav-ino", "@Ino", DateTimeOffset.UtcNow, false, IsFavourite: true, Kind: ThreadKind.DirectAssistant),
            new("pin-1", "Pinned Brief", DateTimeOffset.UtcNow, false, IsPinned: true, Kind: ThreadKind.DirectAssistant, UnreadCount: 2),
            new("squad-1", "Release Squad", DateTimeOffset.UtcNow, false, Folder: "Projects", Kind: ThreadKind.Squad),
            new("room-1", "Design Sync", DateTimeOffset.UtcNow, false, Kind: ThreadKind.SharedRoom, TrustPosture: ThreadTrustPosture.CrossBrainShared, UnreadCount: 3),
            new("today-1", "Quick Question", DateTimeOffset.UtcNow, false, Kind: ThreadKind.DirectAssistant),
            new("fav-squad", "Starred Squad", DateTimeOffset.UtcNow, false, IsFavourite: true, Kind: ThreadKind.Squad),
            new("fav-pin", "Starred Pinned Agent", DateTimeOffset.UtcNow, false, IsFavourite: true, IsPinned: true, Kind: ThreadKind.DirectAssistant),
        };
        var shelf = new ThreadShelf(
            Favourites: [entries[0], entries[5], entries[6]],
            Pinned: [entries[1], entries[6]],
            Folders: ["Projects"],
            Entries: entries,
            TotalUnread: 5);
        var archived = new ThreadPage([new("old-1", "Archived Thread", DateTimeOffset.UtcNow.AddDays(-2), true)], 1);

        var sharedView = new ConversationView(
            ConversationId.Parse("room-1"),
            4,
            [],
            [],
            null,
            [],
            false,
            [])
        {
            TrustPosture = ThreadTrustPosture.CrossBrainShared,
            Kind = ThreadKind.SharedRoom,
            PinnedScreens = [new PinnedScreen("room.checklist", "default")],
        };

        var state = new InoAppState
        {
            ConversationId = "room-1",
            Title = "Design Sync",
            NewMenuOpen = true,
            HistoryOpen = true,
            DrawerOpen = true,
            DrawerTab = InoArcSidebar.DrawerTabPinnedApps,
        };

        var root = InoView.ScreenNode(
            state,
            VoiceAbilities.None,
            _ => new Text("thread"),
            view: sharedView,
            shelf: shelf,
            archivedSessions: archived,
            hostBrainId: "alice");

        var split = Assert.IsType<SplitPane>(root);
        Assert.Equal(264, split.LeadingExtent);

        var json = JsonSerializer.Serialize(root, new JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        });
        Assert.Contains(InoArcSidebar.InoRowKey, json, StringComparison.Ordinal);
        Assert.DoesNotContain("Favourites", json, StringComparison.Ordinal);
        // No Favourites grid, so a favourited session, squad or pinned thread stays in its own section.
        Assert.Contains("session-today-fav-ino", json, StringComparison.Ordinal);
        Assert.Contains("session-squad-fav-squad", json, StringComparison.Ordinal);
        Assert.Contains("session-pinned-fav-pin", json, StringComparison.Ordinal);
        Assert.Contains("Pinned", json, StringComparison.Ordinal);
        Assert.Contains("folder-Projects", json, StringComparison.Ordinal);
        Assert.Contains("Friends & Rooms", json, StringComparison.Ordinal);
        Assert.Contains(InoArcSidebar.AddFriendKey, json, StringComparison.Ordinal);
        Assert.Contains("Today", json, StringComparison.Ordinal);
        Assert.Contains("Earlier", json, StringComparison.Ordinal);
        Assert.Contains("New chat", json, StringComparison.Ordinal);
        Assert.Contains("New squad", json, StringComparison.Ordinal);
        Assert.Contains("New encrypted room", json, StringComparison.Ordinal);
        Assert.Contains("Invite / redeem friend code", json, StringComparison.Ordinal);
        Assert.Contains("New specialist", json, StringComparison.Ordinal);
        Assert.Contains("End-to-end encrypted", json, StringComparison.Ordinal);
        Assert.Contains("\"word\":true", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("statusWord", json, StringComparison.Ordinal);
        Assert.DoesNotContain("CrossBrainShared", json, StringComparison.Ordinal);
        Assert.Contains("Pinned Apps", json, StringComparison.Ordinal);
        Assert.Contains("alice/apps/room.checklist/view", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GuestAppsNodeAndActCapabilityMatrixEnforcesFailClosedSecurity()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var os = TestOS.Local()
            .RegisterCatalog()
            .Register<RoomChecklistApp>()
            .Register(typeof(UiModule).Assembly);

        var hostedNeurons = new StubHostedNeuronTypes(new Dictionary<string, Type>(StringComparer.Ordinal)
        {
            ["room.checklist"] = typeof(RoomChecklistApp),
            ["app.settings"] = typeof(SettingsApp),
            ["app.ino"] = typeof(InoApp),
            ["non.shareable"] = typeof(NonShareableDummyScreen),
        });

        var proxies = new TestOsNeuronProxies(os);
        var checklistId = new NeuronId(AliceBrain, "room.checklist", "default");
        var offers = os.Get<IOffers>(new NeuronId(AliceBrain, "component.offers", IOffers.DefaultKey));

        // Seed initial state on Alice's checklist as Alice
        using (TestEdge.Authority.Enter(TestEdge.Authority.Person("alice", "alice", AliceBrain)))
        {
            await os.Get<IScreen>(checklistId).Dispatch(new Command(".", "room-checklist.add", JsonSerializer.SerializeToElement(new { label = "Host item" })));
            await offers.Offer(checklistId, "bob", Role.Editor, ct);
            await offers.Offer(checklistId, "carol", Role.Viewer, ct);
        }

        // 1. Seated Editor (Bob) CAN read /apps/node and act via /act, preserving Caller.For.Account == "bob"
        var bobCaller = TestEdge.Authority.Person("bob", "bob", BobBrain);
        using (TestEdge.Authority.Enter(bobCaller))
        {
            var readResult = await AppUiEndpoints.ReadNode(
                UIVocabulary.ViewType,
                "alice/apps/room.checklist/view",
                proxies,
                BobBrain.Value,
                ct,
                caller: bobCaller,
                hostedNeurons: hostedNeurons,
                edge: TestEdge.Authority);
            Assert.NotNull(readResult);

            var actResult = await AppUiEndpoints.Act(
                new AppUiEndpoints.ActRequest(
                    "alice/apps/room.checklist",
                    ".",
                    "room-checklist.add",
                    JsonSerializer.SerializeToElement(new { label = "Bob item" })),
                proxies,
                BobBrain.Value,
                ct,
                bobCaller,
                hostedNeurons: hostedNeurons,
                edge: TestEdge.Authority);
            Assert.NotNull(actResult);
        }

        // Verify caller attribution was preserved (Bob, NEVER elevated to Alice!)
        using (TestEdge.Authority.Enter(TestEdge.Authority.Person("alice", "alice", AliceBrain)))
        {
            var view = await os.Get<IScreen>(checklistId).Read();
            var viewJson = JsonSerializer.Serialize(view);
            Assert.Contains("Bob item", viewJson, StringComparison.Ordinal);
            Assert.Contains("by bob", viewJson, StringComparison.Ordinal);
        }

        // 2. Seated Viewer (Carol) CAN read /apps/node, but is DENIED on /act
        var carolCaller = TestEdge.Authority.Person("carol", "carol", new BrainId("carol"));
        using (TestEdge.Authority.Enter(carolCaller))
        {
            var carolRead = await AppUiEndpoints.ReadNode(
                UIVocabulary.ViewType,
                "alice/apps/room.checklist/view",
                proxies,
                "carol",
                ct,
                caller: carolCaller,
                hostedNeurons: hostedNeurons,
                edge: TestEdge.Authority);
            Assert.NotNull(carolRead);

            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                AppUiEndpoints.Act(
                    new AppUiEndpoints.ActRequest("alice/apps/room.checklist", ".", "room-checklist.add", JsonSerializer.SerializeToElement(new { label = "Viewer hack" })),
                    proxies,
                    "carol",
                    ct,
                    carolCaller,
                    hostedNeurons: hostedNeurons,
                    edge: TestEdge.Authority));
        }

        // 3. Unseated caller (Eve) is DENIED on both /apps/node and /act
        var eveCaller = TestEdge.Authority.Person("eve", "eve", EveBrain);
        using (TestEdge.Authority.Enter(eveCaller))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                AppUiEndpoints.ReadNode(UIVocabulary.ViewType, "alice/apps/room.checklist/view", proxies, EveBrain.Value, ct, caller: eveCaller, hostedNeurons: hostedNeurons, edge: TestEdge.Authority));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                AppUiEndpoints.Act(new AppUiEndpoints.ActRequest("alice/apps/room.checklist", ".", "room-checklist.add"), proxies, EveBrain.Value, ct, eveCaller, hostedNeurons: hostedNeurons, edge: TestEdge.Authority));
        }

        // 4. Host-private apps & non-[Shareable] apps are ALWAYS DENIED fail-closed
        using (TestEdge.Authority.Enter(bobCaller))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                AppUiEndpoints.ReadNode(UIVocabulary.ViewType, "alice/apps/app.settings/view", proxies, BobBrain.Value, ct, caller: bobCaller, hostedNeurons: hostedNeurons, edge: TestEdge.Authority));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                AppUiEndpoints.ReadNode(UIVocabulary.ViewType, "alice/apps/app.ino/view", proxies, BobBrain.Value, ct, caller: bobCaller, hostedNeurons: hostedNeurons, edge: TestEdge.Authority));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                AppUiEndpoints.ReadNode(UIVocabulary.ViewType, "alice/apps/non.shareable/view", proxies, BobBrain.Value, ct, caller: bobCaller, hostedNeurons: hostedNeurons, edge: TestEdge.Authority));
        }

        // 5. Revoked/unfriended guest (Bob) is IMMEDIATELY DENIED
        using (TestEdge.Authority.Enter(TestEdge.Authority.Person("alice", "alice", AliceBrain)))
        {
            await offers.Revoke(checklistId, "bob", ct);
        }

        using (TestEdge.Authority.Enter(bobCaller))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                AppUiEndpoints.ReadNode(UIVocabulary.ViewType, "alice/apps/room.checklist/view", proxies, BobBrain.Value, ct, caller: bobCaller, hostedNeurons: hostedNeurons, edge: TestEdge.Authority));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                AppUiEndpoints.Act(new AppUiEndpoints.ActRequest("alice/apps/room.checklist", ".", "room-checklist.add"), proxies, BobBrain.Value, ct, bobCaller, hostedNeurons: hostedNeurons, edge: TestEdge.Authority));
        }
    }

    [Fact]
    public async Task RoomInoExecutesRoomSafeActToolOnPinnedChecklistAndBlocksPrivateTools()
    {
        var toolDriver = new ScriptedRoomToolChatClient();
        var services = new ServiceCollection()
            .AddSingleton<IChatClient>(toolDriver)
            .AddSingleton<IntoChat.OS.Modules.AI.IAiCredentials>(new NoProviders())
            .AddSingleton<ModelCatalog>();
        services.AddOptions<IntoChat.OS.Modules.AI.AIOptions>();
        var sp = services.BuildServiceProvider();
        await using var os = TestOS.Local(o => o.Services = sp)
            .RegisterCatalog()
            .Register<RoomChecklistApp>()
            .Register(typeof(UiModule).Assembly)
            .Register(typeof(IntoChat.OS.Modules.AI.AIModule).Assembly);

        var roomId = new NeuronId(AliceBrain, IConversation.Type, "conversations/room-tools");
        var checklistId = new NeuronId(AliceBrain, "room.checklist", "default");

        using (TestEdge.Authority.Enter(TestEdge.Authority.Person("alice", "alice", AliceBrain)))
        {
            var room = os.Get<IConversation>(roomId);
            await room.Configure(ThreadTrustPosture.CrossBrainShared, ThreadKind.SharedRoom, "Trip Planning");
            await room.Pin("room.checklist", "default");

            await room.Say("@Ino please add Pack passports to our checklist");
            await os.Idle();

            var view = await os.Get<IScreen>(checklistId).Read();
            var viewJson = JsonSerializer.Serialize(view);
            Assert.Contains("Pack passports", viewJson, StringComparison.Ordinal);

            // A tool outside the room-safe set is not offered and its call is refused; a screen that is not pinned is refused too.
            Assert.All(toolDriver.OfferedTools, names => Assert.Equal([SharedRoomAgentPolicy.RoomListPinnedAppsToolName, SharedRoomAgentPolicy.RoomActToolName], names));
            Assert.Contains(toolDriver.ObservedToolResults, r => r.Contains("tool_unavailable", StringComparison.Ordinal));
            Assert.Contains(toolDriver.ObservedToolResults, r => r.Contains("not pinned in this room", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task NotificationsInboxAndUnreadCountIncrementOnInviteAndChangeThenClearOnMarkRead()
    {
        var sp = new ServiceCollection()
            .AddSingleton(TestEdge.Authority)
            .AddSingleton<IntoChat.OS.Modules.Apps.IBrainOwners>(new StaticBrainOwners())
            .BuildServiceProvider();
        await using var os = TestOS.Local(o => o.Services = sp)
            .RegisterCatalog()
            .Register(typeof(ThreadDirectoryNeuron).Assembly)
            .Register(typeof(NotificationsModule).Assembly);

        var roomId = new NeuronId(BobBrain, IConversation.Type, "conversations/dm-bob");

        using (TestEdge.Authority.Enter(TestEdge.Authority.Person("bob", "bob", BobBrain)))
        {
            var bobDirectory = os.Get<IThreadDirectory>(new NeuronId(BobBrain, Threads.Type, IThreadDirectory.DefaultKey));
            var bobInbox = os.Get<INotificationsInbox>(INotificationsInbox.Key(BobBrain.Value));

            await bobDirectory.Invited(roomId, "Alice DM", ThreadKind.DirectPerson);
            await bobDirectory.Changed(roomId, 3);

            var shelf = await bobDirectory.Shelf();
            Assert.True(shelf.TotalUnread >= 3);
            var notifications = await bobInbox.ListAsync(limit: 10, unreadOnly: true, cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(notifications.Length >= 2);
            Assert.Contains(notifications, n => n.Category == "messenger.invite");
            Assert.Contains(notifications, n => n.Category == "messenger.dm");

            var entryId = Threads.EntryIdFor(BobBrain, roomId);
            await bobDirectory.MarkRead(entryId, 3);
            var afterRead = await bobDirectory.Shelf();
            Assert.Equal(0, afterRead.TotalUnread);
        }
    }

    [Fact]
    public async Task SocialFeedSyncRunsFriendsInParallelIsolatesErrorsAndPropagatesCancellation()
    {
        var ct = TestContext.Current.CancellationToken;
        var inFlight = 0;
        var maxConcurrent = 0;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var roster = new Friend[]
        {
            new(new AccountId("bob"), BobBrain, "Bob", DateTimeOffset.UtcNow),
            new(new AccountId("carol"), new BrainId("carol"), "Carol", DateTimeOffset.UtcNow),
            new(new AccountId("broken"), new BrainId("broken"), "Broken", DateTimeOffset.UtcNow),
        };

        var result = await SocialFeedSync.SyncAsync(
            AliceBrain,
            ownPosts: new StubPosts([MakePost("p-own", "alice", 2)], 2),
            roster: roster,
            resolveFriendPosts: brain =>
            {
                if (brain.Value == "broken")
                {
                    return new ThrowingPosts();
                }

                return new BarrierPosts(brain.Value, () =>
                {
                    var current = Interlocked.Increment(ref inFlight);
                    int prev;
                    do { prev = maxConcurrent; }
                    while (current > prev && Interlocked.CompareExchange(ref maxConcurrent, current, prev) != prev);
                    if (current >= 2) { gate.TrySetResult(); }
                    return gate.Task;
                });
            },
            cursors: new Dictionary<string, long>(StringComparer.Ordinal) { ["bob"] = 1 },
            ct: ct);

        Assert.True(maxConcurrent >= 2, $"Expected parallel Task.WhenAll fan-out, observed maxConcurrent={maxConcurrent}.");
        Assert.Contains("broken", result.FailedBrains);
        Assert.Equal(3, result.Posts.Length);
        Assert.Equal(2, result.NextCursors[AliceBrain.Value]);
        Assert.Equal(5, result.NextCursors["bob"]);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            SocialFeedSync.SyncAsync(AliceBrain, null, roster, _ => new StubPosts([], 0), ct: cts.Token));
    }

    [Fact]
    public async Task SettingsPeopleAndTeamHandlesFriendCodesRosterPermissionsAndUnfriend()
    {
        var sp = new ServiceCollection()
            .AddSingleton(TestEdge.Authority)
            .AddSingleton<IBrainSecretSealer, InMemoryBrainSecretSealer>()
            .AddSingleton<IntoChat.OS.Modules.Identity.Contracts.Codes.ICodeBook, TestCodeBook>()
            .AddSingleton<IntoChat.OS.Modules.Apps.IBrainOwners>(new StaticBrainOwners())
            .BuildServiceProvider();
        using var person = TestEdge.Authority.Enter(TestEdge.Authority.Person("local", "local", new BrainId("local")));
        await using var os = TestOS.Local(o => o.Services = sp)
            .RegisterCatalog()
            .Register<WorkspacePrivacySettings>()
            .Register<AppsSettings>()
            .Register(typeof(IntoChat.OS.Modules.Identity.Grants.GrantRules).Assembly);
        os.SeedStoredState(
            FriendsDefaults.Id("local"),
            """{"pending":[],"refused":0,"friends":[{"account":"grace","brain":"grace-brain","name":"Grace Hopper","since":"2026-01-01T00:00:00+00:00"}]}""");

        var settings = await os.Install<SettingsApp>();
        await settings.Request("navigate", new SettingsNavigate("team"));

        // Mint 24h friend code
        await settings.Request("mint-friend-code", new SettingsMintFriendCode());
        var afterMint = (await settings.Screen.ReadChild("workspace"))!.View.GetRawText();
        Assert.Contains("Active 24h friend code", afterMint, StringComparison.Ordinal);

        // @handle lookup falls back cleanly to roster
        await settings.Request("lookup-handle", new SettingsLookupHandle("@grace"));
        var afterLookup = (await settings.Screen.ReadChild("workspace"))!.View.GetRawText();
        Assert.Contains("@grace", afterLookup, StringComparison.Ordinal);

        // Grant and revoke connection permission
        await settings.Request("set-friend-permission", new SettingsSetFriendPermission("grace", "rooms.edit", Allowed: true));
        var storedGranted = await os.Get<IUserSettings>(new NeuronId(new BrainId("local"), "os.settings", "settings")).Read();
        Assert.Contains(storedGranted.Variables ?? [], v => v.Key == SettingsApp.FriendGrantsVariable && v.Value.Contains("grace:rooms.edit", StringComparison.Ordinal));
        await settings.Request("set-friend-permission", new SettingsSetFriendPermission("grace", "rooms.edit", Allowed: false));
        var storedRevoked = await os.Get<IUserSettings>(new NeuronId(new BrainId("local"), "os.settings", "settings")).Read();
        Assert.DoesNotContain(storedRevoked.Variables ?? [], v => v.Key == SettingsApp.FriendGrantsVariable && v.Value.Contains("grace:rooms.edit", StringComparison.Ordinal));

        // Unfriend removes from roster
        await settings.Request("unfriend", new SettingsUnfriend("grace"));
        var afterUnfriend = (await settings.Screen.ReadChild("workspace"))!.View.GetRawText();
        Assert.DoesNotContain("Grace Hopper (@grace)", afterUnfriend, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GuestMiniAppEndpointsFailClosedWhenHostedNeuronsIsNull()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var os = TestOS.Local();
        var proxies = new TestOsNeuronProxies(os);
        var bobCaller = TestEdge.Authority.Person("bob", "bob", BobBrain);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            AppUiEndpoints.ReadNode(
                UIVocabulary.ViewType,
                $"{AliceBrain.Value}/apps/room.checklist/view",
                proxies,
                BobBrain.Value,
                ct,
                caller: bobCaller,
                hostedNeurons: null,
                edge: TestEdge.Authority));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            AppUiEndpoints.ReadChild(
                "room.checklist",
                "chk-i1",
                proxies,
                AliceBrain.Value,
                ct,
                caller: bobCaller,
                hostedNeurons: null,
                edge: TestEdge.Authority));
    }

    [Fact]
    public void RoomSafeSignalValidationAllowsExplicitRoomSafeAndDeniesUnannotatedAndPersonOnly()
    {
        // Allowed: explicitly marked [RoomSafe] on RoomChecklistApp
        SharedRoomAgentPolicy.ValidateRoomSafeScreenSignal(typeof(RoomChecklistApp), "room-checklist.add");
        SharedRoomAgentPolicy.ValidateRoomSafeScreenSignal(typeof(RoomChecklistApp), "room-checklist.toggle");
        SharedRoomAgentPolicy.ValidateRoomSafeScreenSignal(typeof(RoomChecklistApp), "room-checklist.clear-completed");

        // Denied: declared [On] handler without [RoomSafe]
        Assert.Throws<UnauthorizedAccessException>(() =>
            SharedRoomAgentPolicy.ValidateRoomSafeScreenSignal(typeof(RoomChecklistApp), "room-checklist.edit-draft"));

        // Denied: [PersonOnly] handler even if [RoomSafe] were present
        Assert.Throws<UnauthorizedAccessException>(() =>
            SharedRoomAgentPolicy.ValidateRoomSafeScreenSignal(typeof(PersonOnlyRoomTestScreen), "test.person-only"));

        // Denied: unknown signal
        Assert.Throws<UnauthorizedAccessException>(() =>
            SharedRoomAgentPolicy.ValidateRoomSafeScreenSignal(typeof(RoomChecklistApp), "room-checklist.unknown"));
    }

    [Fact]
    public void ForeignRoomPinnedAppsDrawerTargetsHostBrainIdNotGuestBrainId()
    {
        var hostRoomId = new NeuronId(AliceBrain, IConversation.Type, "conversations/shared-trip");
        var entry = new ThreadEntry(
            Id: "shared-trip",
            Title: "Shared Trip",
            UpdatedAt: DateTimeOffset.UtcNow,
            Archived: false,
            Thread: hostRoomId,
            TrustPosture: ThreadTrustPosture.CrossBrainShared,
            Kind: ThreadKind.SharedRoom,
            IsHost: false);
        var shelf = new ThreadShelf(
            Entries: [entry],
            Favourites: [],
            Pinned: [],
            Folders: [],
            TotalUnread: 0);
        var view = new ConversationView(
            ConversationId.Parse("shared-trip"),
            1,
            [],
            [],
            null,
            [],
            false,
            [])
        {
            TrustPosture = ThreadTrustPosture.CrossBrainShared,
            Kind = ThreadKind.SharedRoom,
            PinnedScreens = [new PinnedScreen("room.checklist", "default")],
        };
        var state = new InoAppState
        {
            ConversationId = "shared-trip",
            DrawerOpen = true,
            DrawerTab = InoArcSidebar.DrawerTabPinnedApps,
        };

        var node = InoArcSidebar.RenderPinnedAppsDrawerBody(state, view, hostBrainId: entry.Thread!.Value.Brain.Value);
        var json = JsonSerializer.Serialize(node, JsonSerializerOptions.Web);
        Assert.Contains($"{AliceBrain.Value}/apps/room.checklist/view", json, StringComparison.Ordinal);
        Assert.DoesNotContain($"{BobBrain.Value}/apps/room.checklist/view", json, StringComparison.Ordinal);
        Assert.Equal(AliceBrain.Value, shelf.Entries[0].Thread!.Value.Brain.Value);
    }

    [Fact]
    public void SettingsTeamSignalsRoundTripThroughAotSettingsJsonContext()
    {
        var mint = JsonSerializer.Deserialize(
            JsonSerializer.Serialize(new SettingsMintFriendCode(), SettingsJson.Default.SettingsMintFriendCode),
            SettingsJson.Default.SettingsMintFriendCode);
        Assert.NotNull(mint);

        var redeem = JsonSerializer.Deserialize(
            JsonSerializer.Serialize(new SettingsRedeemFriendCode("ABCD-1234"), SettingsJson.Default.SettingsRedeemFriendCode),
            SettingsJson.Default.SettingsRedeemFriendCode);
        Assert.Equal("ABCD-1234", redeem?.Code);

        var unfriend = JsonSerializer.Deserialize(
            JsonSerializer.Serialize(new SettingsUnfriend("grace"), SettingsJson.Default.SettingsUnfriend),
            SettingsJson.Default.SettingsUnfriend);
        Assert.Equal("grace", unfriend?.Account);

        var lookup = JsonSerializer.Deserialize(
            JsonSerializer.Serialize(new SettingsLookupHandle("@grace"), SettingsJson.Default.SettingsLookupHandle),
            SettingsJson.Default.SettingsLookupHandle);
        Assert.Equal("@grace", lookup?.Handle);

        var perm = JsonSerializer.Deserialize(
            JsonSerializer.Serialize(new SettingsSetFriendPermission("grace", "rooms.edit", true), SettingsJson.Default.SettingsSetFriendPermission),
            SettingsJson.Default.SettingsSetFriendPermission);
        Assert.Equal(("grace", "rooms.edit", true), (perm?.Account, perm?.Permission, perm?.Allowed));
    }

    [Fact]
    public async Task InoAppSetFolderCommitsAndRendersUpdatedFolderInArcSidebar()
    {
        var brain = new BrainId("local");
        using var person = TestEdge.Authority.Enter(TestEdge.Authority.Person("local", "local", brain));
        await using var os = TestOS.Local()
            .RegisterCatalog()
            .Register(typeof(ThreadDirectoryNeuron).Assembly)
            .Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly);

        var ino = await os.Install<InoApp>();
        var screen = os.Get<IScreen>(new NeuronId(brain, "app.ino", "default"));
        var beforeGen = (await screen.Read())?.Generation ?? 0L;
        await ino.Request("set-folder", new InoSetFolder("main", "Work Projects"));
        var afterGen = (await screen.Read())?.Generation ?? 0L;

        Assert.True(afterGen > beforeGen);
        Assert.Contains("Work Projects", ino.App.CurrentShelf?.Folders ?? []);
        var rendered = JsonSerializer.Serialize(ino.App.Render(), JsonSerializerOptions.Web);
        Assert.Contains("Work Projects", rendered, StringComparison.Ordinal);
    }

    [Signal("test.person-only")]
    private sealed record PersonOnlyTestSignal : Signal;

    [Shareable]
    private sealed class PersonOnlyRoomTestScreen : Screen<DummyScreenState>
    {
        [On, PersonOnly, RoomSafe]
        public Task HandlePersonOnly(PersonOnlyTestSignal _) => Task.CompletedTask;

        protected override View Render(DummyScreenState state) => new("PersonOnly", new Text("ok"));
    }

    private static SocialPost MakePost(string id, string author, long seq)
        => new(id, author, $"Post {id}", [], [], [], seq, DateTimeOffset.UtcNow);

    private sealed record DummyScreenState;

    private sealed class NonShareableDummyScreen : Screen<DummyScreenState>
    {
        protected override View Render(DummyScreenState state) => new("Dummy", new Text("private"));
    }

    private sealed class TestOsNeuronProxies(TestOS os) : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class => os.Get<T>(id);
        public T Get<T>(string key) where T : class => os.Get<T>(NeuronId.Parse(key));
    }

#pragma warning disable IDE0060
    private sealed class StubHostedNeuronTypes(IReadOnlyDictionary<string, Type> map) : IHostedNeuronTypes
    {
        public bool IsHosted(string neuronType) => map.ContainsKey(neuronType);
        public bool IsContractHosted(string contractFullName) => true;
        public bool TryGetNeuronClass(string neuronType, out Type? neuronClass) => map.TryGetValue(neuronType, out neuronClass);
    }

    private sealed class NoProviders : IntoChat.OS.Modules.AI.IAiCredentials
    {
        public Task<DigitalBrain.Capabilities.Connections.Integrations.IntegrationSnapshot> StatusOf(string integrationId, CancellationToken cancellationToken = default)
            => Task.FromResult(new DigitalBrain.Capabilities.Connections.Integrations.IntegrationSnapshot { IntegrationId = integrationId, Status = DigitalBrain.Capabilities.Connections.Integrations.IntegrationStatus.Unconfigured });
        public Task<long> GenerationOf(string integrationId, CancellationToken cancellationToken = default) => Task.FromResult(0L);
        public Task<DigitalBrain.Capabilities.Connections.Integrations.ReleasedIntegration> MaterializeAsync(string integrationId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string> ReleaseSecretAsync(string integrationId, string field, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string?> BrainKey(string brainId, AiProvider provider, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }

    private sealed class ScriptedRoomToolChatClient : IChatClient
    {
        private int _step;
        public List<string> ObservedToolResults { get; } = [];
        public List<string[]> OfferedTools { get; } = [];

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            OfferedTools.Add([.. (options?.Tools ?? []).Select(static t => t.Name)]);
            foreach (var result in messages.Where(static m => m.Role == ChatRole.Tool).SelectMany(static m => m.Contents.OfType<FunctionResultContent>()))
            {
                ObservedToolResults.Add(JsonSerializer.Serialize(result.Result));
            }

            if (_step++ == 0)
            {
                return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant,
                [
                    new FunctionCallContent("c1", SharedRoomAgentPolicy.RoomActToolName, new Dictionary<string, object?>
                    {
                        ["screenType"] = "room.checklist",
                        ["screenKey"] = "default",
                        ["signal"] = "room-checklist.add",
                        ["args"] = new Dictionary<string, object?> { ["label"] = "Pack passports" },
                    }),
                    new FunctionCallContent("c2", "memory_recall", new Dictionary<string, object?> { ["query"] = "secrets" }),
                    new FunctionCallContent("c3", SharedRoomAgentPolicy.RoomActToolName, new Dictionary<string, object?>
                    {
                        ["screenType"] = "app.files",
                        ["screenKey"] = "default",
                        ["signal"] = "files.read",
                    }),
                ])));
            }

            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Added 'Pack passports' to the shared checklist!")));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var response = await GetResponseAsync(messages, options, cancellationToken);
            foreach (var update in response.ToChatResponseUpdates()) { yield return update; }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class StubPosts(SocialPost[] posts, long nextCursor) : IPosts
    {
        public Task<string> Publish(PostDraft draft, CancellationToken ct = default) => Task.FromResult("id");
        public Task<PostPage> Since(long cursor = 0, CancellationToken ct = default) => Task.FromResult(new PostPage(posts, nextCursor));
        public Task React(string postId, string reaction, CancellationToken ct = default) => Task.CompletedTask;
        public Task<string> Comment(string postId, string text, CancellationToken ct = default) => Task.FromResult("c1");
        public Task Delete(string postId, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class BarrierPosts(string brain, Func<Task> onEnter) : IPosts
    {
        public Task<string> Publish(PostDraft draft, CancellationToken ct = default) => Task.FromResult("id");
        public async Task<PostPage> Since(long cursor = 0, CancellationToken ct = default)
        {
            await onEnter().WaitAsync(TimeSpan.FromSeconds(5), ct);
            return new PostPage([MakePost($"p-{brain}", brain, 5)], 5);
        }
        public Task React(string postId, string reaction, CancellationToken ct = default) => Task.CompletedTask;
        public Task<string> Comment(string postId, string text, CancellationToken ct = default) => Task.FromResult("c1");
        public Task Delete(string postId, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class ThrowingPosts : IPosts
    {
        public Task<string> Publish(PostDraft draft, CancellationToken ct = default) => throw new InvalidOperationException("offline");
        public Task<PostPage> Since(long cursor = 0, CancellationToken ct = default) => throw new InvalidOperationException("offline");
        public Task React(string postId, string reaction, CancellationToken ct = default) => throw new InvalidOperationException("offline");
        public Task<string> Comment(string postId, string text, CancellationToken ct = default) => throw new InvalidOperationException("offline");
        public Task Delete(string postId, CancellationToken ct = default) => throw new InvalidOperationException("offline");
    }

    private sealed class TestCodeBook : IntoChat.OS.Modules.Identity.Contracts.Codes.ICodeBook
    {
        private readonly Dictionary<string, (IntoChat.OS.Modules.Identity.Contracts.Codes.CodePurpose Purpose, IntoChat.OS.Modules.Identity.Contracts.Codes.CodeTarget Target)> _targets = new(StringComparer.Ordinal);
        public Task<string> Bind(Code code, IntoChat.OS.Modules.Identity.Contracts.Codes.CodePurpose purpose, BrainId brain, string reference, DateTimeOffset expiresAt)
        {
            var hash = "h:" + code.Value;
            _targets[hash] = (purpose, new IntoChat.OS.Modules.Identity.Contracts.Codes.CodeTarget(brain, reference, expiresAt));
            return Task.FromResult(hash);
        }
        public Task<string> HashOf(Code code) => Task.FromResult("h:" + code.Value);
        public Task<IntoChat.OS.Modules.Identity.Contracts.Codes.CodeTarget?> Find(IntoChat.OS.Modules.Identity.Contracts.Codes.CodePurpose purpose, string hash)
            => Task.FromResult(_targets.TryGetValue(hash, out var entry) && entry.Purpose == purpose ? entry.Target : null);
        public Task<IntoChat.OS.Modules.Identity.Contracts.Codes.CodeTarget?> Lookup(IntoChat.OS.Modules.Identity.Contracts.Codes.CodePurpose purpose, string hash)
            => Find(purpose, hash);
        public Task Spend(string hash) { _targets.Remove(hash); return Task.CompletedTask; }
    }

    private sealed class StaticBrainOwners : IntoChat.OS.Modules.Apps.IBrainOwners
    {
        public Task<string?> OwnerAccount(BrainId brain, CancellationToken ct = default) => Task.FromResult<string?>(brain.Value);
    }
#pragma warning restore IDE0060
}
