using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Testing;
using IntoChat.OS.Apps;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.Workspace.Chat;

public sealed class ChatWorkspaceFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static readonly BrainId PeerBrain = new("peer");
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ── Pure ChatWorkspaceDomain Tests ──────────────────────────────────────

    [Fact]
    public void Domain_BuildShelf_PlacesMainOnlyInPinnedNeverInTodayAndPartitionsBuckets()
    {
        var main = new ThreadEntry("main", "Ino", T0, Archived: false, Preview: "Ready", Kind: ThreadKind.DirectAssistant, IsPinned: true);
        var today = new ThreadEntry("session-1", "Quick question", T0.AddMinutes(5), Archived: false, Preview: "Hi", Kind: ThreadKind.DirectAssistant);
        var fav = new ThreadEntry("session-fav", "Architecture", T0.AddMinutes(2), Archived: false, Kind: ThreadKind.DirectAssistant, IsFavourite: true);
        var foldered = new ThreadEntry("session-folder", "Roadmap", T0.AddMinutes(3), Archived: false, Kind: ThreadKind.DirectAssistant, Folder: "Projects");
        var dm = new ThreadEntry("dm-bob", "Bob", T0.AddMinutes(8), Archived: false, UnreadCount: 3, Kind: ThreadKind.DirectPerson, TrustPosture: ThreadTrustPosture.CrossBrainShared);
        var archived = new ThreadEntry("session-old", "Old chat", T0.AddHours(-2), Archived: true, Kind: ThreadKind.DirectAssistant);

        var models = new ChatModelCatalogDto("openai/gpt-5", []);
        var shelf = ChatWorkspaceDomain.BuildShelf(
            ownBrain: OwnerBrain,
            persistedActiveThreadId: "main",
            activeEntries: [main, today, fav, foldered, dm],
            archivedEntries: [archived],
            pendingFriendRequestCount: 2,
            models: models,
            activeCallRooms: null,
            now: T0);

        Assert.Equal("main", shelf.ActiveThreadId);
        Assert.Equal(3, shelf.TotalUnread);
        Assert.Equal(2, shelf.PendingFriendRequestCount);
        Assert.Equal(["Projects"], shelf.Folders);

        var pinnedMain = Assert.Single(shelf.Pinned);
        Assert.Equal("main", pinnedMain.Id);
        Assert.True(pinnedMain.IsMain);
        Assert.True(pinnedMain.IsPinned);
        Assert.True(pinnedMain.CanCall);

        Assert.DoesNotContain(shelf.Today, static t => t.Id == "main");
        Assert.DoesNotContain(shelf.Today, static t => t.Id == "session-fav");
        Assert.Contains(shelf.Today, static t => t.Id == "session-1");
        Assert.Single(shelf.Favourites, static t => t.Id == "session-fav");
        var friendDm = Assert.Single(shelf.FriendsAndRooms);
        Assert.Equal("dm-bob", friendDm.Id);
        Assert.True(friendDm.CanCall);

        var archivedSummary = Assert.Single(shelf.Archived);
        Assert.Equal("session-old", archivedSummary.Id);
        Assert.False(archivedSummary.CanCall);

        // Unpinning `main` ("Ino" / "Hey") moves it to Direct & Rooms (FriendsAndRooms), NEVER into disposable Today!
        var unpinnedMain = main with { IsPinned = false, Title = "Hey" };
        var unpinnedShelf = ChatWorkspaceDomain.BuildShelf(
            ownBrain: OwnerBrain,
            persistedActiveThreadId: "main",
            activeEntries: [unpinnedMain, today, dm],
            archivedEntries: [],
            pendingFriendRequestCount: 0,
            models: models,
            activeCallRooms: null,
            now: T0);
        Assert.DoesNotContain(unpinnedShelf.Today, static t => t.Id == "main");
        Assert.Contains(unpinnedShelf.FriendsAndRooms, static t => t.Id == "main");
        Assert.All(unpinnedShelf.Today, static t => Assert.True(ChatWorkspaceDomain.ShouldClearToday(
            new ThreadEntry(t.Id, t.Title, t.UpdatedAt, t.Archived, Kind: t.Kind, IsPinned: t.IsPinned, IsFavourite: t.IsFavourite, Folder: t.Folder))));
    }

    [Fact]
    public void Domain_ShouldClearToday_PreservesMainPinnedFavouritesFolderedAndSharedThreads()
    {
        var main = new ThreadEntry("main", "Ino", T0, Archived: false, Kind: ThreadKind.DirectAssistant);
        var pinned = new ThreadEntry("s-pin", "Pinned", T0, Archived: false, Kind: ThreadKind.DirectAssistant, IsPinned: true);
        var fav = new ThreadEntry("s-fav", "Fav", T0, Archived: false, Kind: ThreadKind.DirectAssistant, IsFavourite: true);
        var foldered = new ThreadEntry("s-folder", "Folder", T0, Archived: false, Kind: ThreadKind.DirectAssistant, Folder: "Work");
        var dm = new ThreadEntry("dm-1", "Bob", T0, Archived: false, Kind: ThreadKind.DirectPerson, TrustPosture: ThreadTrustPosture.CrossBrainShared);
        var archived = new ThreadEntry("s-arch", "Archived", T0, Archived: true, Kind: ThreadKind.DirectAssistant);
        var clearable = new ThreadEntry("s-today", "Ephemeral", T0, Archived: false, Kind: ThreadKind.DirectAssistant);

        Assert.False(ChatWorkspaceDomain.ShouldClearToday(main));
        Assert.False(ChatWorkspaceDomain.ShouldClearToday(pinned));
        Assert.False(ChatWorkspaceDomain.ShouldClearToday(fav));
        Assert.False(ChatWorkspaceDomain.ShouldClearToday(foldered));
        Assert.False(ChatWorkspaceDomain.ShouldClearToday(dm));
        Assert.False(ChatWorkspaceDomain.ShouldClearToday(archived));
        Assert.True(ChatWorkspaceDomain.ShouldClearToday(clearable));
    }

    [Fact]
    public void Domain_BuildModelCatalog_PrefersChatRoleAndMapsCapabilities()
    {
        var settings = new UserSettingsState(
            DisplayName: "Vlad",
            Theme: "dark",
            DefaultModel: "openai/gpt-4o",
            Variables: [],
            Roles: [new RoleChoice(ModelRole.Chat, new ModelId("anthropic/claude-sonnet-4"))]);

        ModelCard[] cards =
        [
            new(new ModelId("anthropic/claude-sonnet-4"), AiProvider.Anthropic, "Claude Sonnet 4", "Fast balanced model", Where.Cloud, Abilities.Text | Abilities.Tools | Abilities.Vision | Abilities.Reasoning, Tier.Balanced),
            new(new ModelId("ollama/gemma4:12b"), AiProvider.Ollama, "Gemma 4 12B", "Local model", Where.Device, Abilities.Text, Tier.Balanced),
            new(new ModelId("openai/text-embedding-3-large"), AiProvider.OpenAI, "Embed 3", "Embeddings", Where.Cloud, Abilities.Embed, Tier.Fast),
        ];
        ModelAvailability[] avail =
        [
            new(new ModelId("anthropic/claude-sonnet-4"), Ready: true, Reason: null),
            new(new ModelId("ollama/gemma4:12b"), Ready: false, Reason: "Not installed"),
        ];

        var catalog = ChatWorkspaceDomain.BuildModelCatalog(settings, cards, avail);

        Assert.Equal("anthropic/claude-sonnet-4", catalog.DefaultModelId);
        Assert.Equal(2, catalog.Options.Length);
        var claude = Assert.Single(catalog.Options, static o => o.Id == "anthropic/claude-sonnet-4");
        Assert.True(claude.IsDefault);
        Assert.True(claude.Ready);
        Assert.False(claude.IsLocal);
        Assert.True(claude.SupportsVision);
        Assert.True(claude.SupportsTools);
        Assert.True(claude.SupportsReasoning);

        var local = Assert.Single(catalog.Options, static o => o.Id == "ollama/gemma4:12b");
        Assert.False(local.IsDefault);
        Assert.False(local.Ready);
        Assert.True(local.IsLocal);
    }

    [Fact]
    public void Domain_ProjectMessages_MapsCallSummaryRoleAndOmitsEmoji()
    {
        var summary = new CallSummaryDto(
            RoomId: "room-42",
            Mode: "audio",
            DurationSeconds: 7,
            Participants: ["You", "Ino"],
            ToolsUsed: ["files.list"],
            Transcript: [new CallTranscriptLineDto("You", "Hello", T0)],
            StartedAt: T0,
            EndedAt: T0.AddSeconds(7));

        var view = new ConversationView(
            Id: ConversationId.Parse("main"),
            Revision: 2,
            Participants: [new Participant.Human(new AccountId("owner")), new Participant.Assistant("ino")],
            Entries:
            [
                new Said(EntryIds.Said("r1"), new Participant.Human(new AccountId("owner")), T0, "Hi Ino"),
                new Said(EntryIds.Post("call-room-42"), new Participant.Assistant("ino"), T0.AddSeconds(7), "Voice call · 7 s", CallSummary: summary),
            ],
            Active: null,
            Runs: [],
            Blocked: false,
            Contexts: []);

        var messages = ChatWorkspaceDomain.ProjectMessages(view);

        Assert.Equal(2, messages.Length);
        Assert.Equal("user", messages[0].Role);
        Assert.Null(messages[0].CallSummary);

        Assert.Equal("call_summary", messages[1].Role);
        Assert.Equal("Voice call · 7 s", messages[1].Text);
        Assert.DoesNotContain("📞", messages[1].Text, StringComparison.Ordinal);
        Assert.NotNull(messages[1].CallSummary);
        Assert.Equal("room-42", messages[1].CallSummary!.RoomId);
        Assert.Equal(7, messages[1].CallSummary!.DurationSeconds);
    }

    [Fact]
    public void JsonContext_SerializesCamelCaseWithStringEnumsAndOmitsNullCallSummary()
    {
        var summary = new ChatThreadSummaryDto(
            Id: "main",
            Title: "Ino",
            Kind: ThreadKind.DirectAssistant,
            TrustPosture: ThreadTrustPosture.OwnerTrusted,
            UpdatedAt: T0,
            Preview: "Hello",
            UnreadCount: 0,
            IsPinned: true,
            IsFavourite: false,
            Archived: false,
            Folder: null,
            IsHost: true,
            ModelChoice: "openai/gpt-5",
            HostBrainId: "owner",
            CanCall: true,
            ActiveCallRoomId: null,
            IsMain: true);

        var msg = new ChatMessageDto(
            EntryId: "r1/said",
            Role: "user",
            AuthorId: "owner",
            AuthorName: "You",
            Text: "Hello",
            At: T0,
            ModelId: null,
            ReplyToEntryId: null,
            Attachments: [],
            Reactions: [],
            EditedAt: null,
            Deleted: false,
            CallSummary: null);

        var summaryJson = JsonSerializer.Serialize(summary, ChatWorkspaceJsonContext.Default.ChatThreadSummaryDto);
        Assert.Contains("\"id\":\"main\"", summaryJson, StringComparison.Ordinal);
        Assert.Contains("\"kind\":\"DirectAssistant\"", summaryJson, StringComparison.Ordinal);
        Assert.Contains("\"trustPosture\":\"OwnerTrusted\"", summaryJson, StringComparison.Ordinal);
        Assert.Contains("\"canCall\":true", summaryJson, StringComparison.Ordinal);
        Assert.Contains("\"isMain\":true", summaryJson, StringComparison.Ordinal);
        Assert.Contains("\"includeIno\":false", summaryJson, StringComparison.Ordinal);

        var msgJson = JsonSerializer.Serialize(msg, ChatWorkspaceJsonContext.Default.ChatMessageDto);
        Assert.Contains("\"entryId\":\"r1/said\"", msgJson, StringComparison.Ordinal);
        Assert.Contains("\"role\":\"user\"", msgJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"callSummary\"", msgJson, StringComparison.Ordinal);
    }

    [Fact]
    public void StandaloneBundle_ClaimsInoDockSlot1_AndRetiredInoAppScreenIsGone()
    {
        var bundle = ChatWorkspaceNeuron.Bundle;
        Assert.Equal("ino", bundle.Name);
        Assert.Equal("Chat", bundle.Manifest.Title);
        Assert.Equal("message-square", bundle.Manifest.Icon);
        Assert.Equal("Social", bundle.Manifest.Category);
        Assert.Equal(1, bundle.Manifest.Dock);
        Assert.Equal(typeof(ChatWorkspaceNeuron).AssemblyQualifiedName, bundle.CompiledType);

        var retired = typeof(ShippedShellAppsModule).Assembly.GetTypes()
            .FirstOrDefault(static t => t.Name is "InoApp" or "RoomChecklistApp");
        Assert.Null(retired);
    }

    // ── ChatWorkspaceNeuron & ConversationNeuron Hardening Tests ────────────

    private static TestOS CreateChatTestOs()
    {
        var services = new ServiceCollection()
            .AddSingleton<ISecretRedactor, NoOpRedactor>()
            .BuildServiceProvider();
        var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.RegisterCatalog();
        os.Register<ThreadDirectoryNeuron>();
        os.Register(typeof(AIModule).Assembly);
        return os;
    }

    private sealed class NoOpRedactor : ISecretRedactor
    {
        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken) => ValueTask.FromResult(text);
        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }

    [Fact]
    public async Task ChatWorkspaceNeuron_EndToEndLifecycle_ModelsSessionsRoomsTypingAndCrossBrainRefusal()
    {
        await using var os = CreateChatTestOs();

        using (os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", OwnerBrain), Standing.Owner)))
        {
            var chat = os.Get<IChatWorkspace>(ChatWorkspaceDefaults.Id(OwnerBrain));

            // 1. Initial shelf seeds main pinned & never duplicates in Today.
            var shelf = await chat.GetShelf(ct: Ct);
            Assert.Equal("main", shelf.ActiveThreadId);
            Assert.Contains(shelf.Pinned, static t => t.Id == "main" && t.IsMain);
            Assert.DoesNotContain(shelf.Today, static t => t.Id == "main");

            // 2. Create Ino session, select model with makeDefault, send message with explicit model.
            var session = await chat.CreateInoSession("Design review", new ModelId("openai/gpt-5"), Ct);
            Assert.Equal("Design review", session.Title);
            Assert.Equal(ThreadKind.DirectAssistant, session.Kind);

            await chat.SelectModel(session.Id, new ModelId("anthropic/claude-sonnet-4"), makeDefault: true, Ct);
            var settings = await os.Brain.Get<IUserSettings>().Read();
            Assert.Contains(settings.Roles ?? [], static r => r.Role == ModelRole.Chat && r.Model.Value == "anthropic/claude-sonnet-4");

            var sent = await chat.SendMessage(
                session.Id,
                "Review the P2 architecture",
                model: new ModelId("anthropic/claude-sonnet-4"),
                attachments: null,
                ct: Ct);
            Assert.Equal(session.Id, sent.ThreadId);
            Assert.Equal("anthropic/claude-sonnet-4", sent.ModelId);
            Assert.True(sent.Revision > 0);

            var page = await chat.GetThread(session.Id, ct: Ct);
            Assert.Equal("anthropic/claude-sonnet-4", page.ActiveModelId);
            Assert.Contains(page.Messages, static m => m.Role == "user" && m.Text == "Review the P2 architecture");
            Assert.Contains(page.SeatedAgents, static a => a.AgentId == "ino" && a.Model?.Value == "anthropic/claude-sonnet-4");

            // 3. Typing & presence heartbeat.
            await chat.SetTyping(session.Id, true, Ct);
            await chat.HeartbeatPresence(session.Id, Ct);
            var presence = await chat.GetPresence(session.Id, Ct);
            Assert.Contains(presence, static p => p.Account == "owner" && p.IsTyping && p.IsOnline);

            // 4. ClearTodaySessions archives ephemeral session while preserving main & pinned.
            var pinnedSession = await chat.CreateInoSession("Keep me", ct: Ct);
            await chat.SetPinned(pinnedSession.Id, true, Ct);

            var cleared = await chat.ClearTodaySessions(Ct);
            Assert.True(cleared >= 1);

            var afterClear = await chat.GetShelf(includeArchived: true, ct: Ct);
            Assert.Contains(afterClear.Pinned, static t => t.Id == "main");
            Assert.Contains(afterClear.Pinned, t => t.Id == pinnedSession.Id);
            Assert.Contains(afterClear.Archived, t => t.Id == session.Id);
            Assert.NotNull(afterClear.Contacts);
            Assert.Contains(afterClear.Contacts!, static c => c.ContactId == "agent:ino" && c.IsAgent);

            // 4b. Unpinning "main" (e.g. after it is renamed or touched) moves it to Direct & Rooms (FriendsAndRooms), NEVER into disposable Today!
            await chat.SetPinned("main", false, Ct);
            var afterUnpinMain = await chat.GetShelf(ct: Ct);
            Assert.DoesNotContain(afterUnpinMain.Pinned, static t => t.Id == "main");
            Assert.DoesNotContain(afterUnpinMain.Today, static t => t.Id == "main");
            Assert.Contains(afterUnpinMain.FriendsAndRooms, static t => t.Id == "main" && !t.IsPinned);

            await chat.SetPinned("main", true, Ct);
            var afterRepinMain = await chat.GetShelf(ct: Ct);
            Assert.Contains(afterRepinMain.Pinned, static t => t.Id == "main" && t.IsPinned);
        }

        // 5. Cross-brain caller is strictly refused.
        using (os.Edge.Enter(TestCallers.Stand(os.Edge.Person("peer", "peer", PeerBrain), Standing.Owner)))
        {
            var foreignChat = os.Get<IChatWorkspace>(ChatWorkspaceDefaults.Id(OwnerBrain));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => foreignChat.GetShelf(ct: Ct));
        }
    }

    [Fact]
    public async Task ConversationNeuron_PostCallSummary_SetTyping_AndWriteGateSerializationWork()
    {
        await using var os = CreateChatTestOs();

        using var owner = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", OwnerBrain), Standing.Owner));
        var convId = new NeuronId(OwnerBrain, IConversation.Type, IConversation.KeyOf(ConversationId.Parse("call-hardening")));
        var conversation = os.Get<IConversation>(convId);

        // 1. PostCallSummary stores structured CallSummaryDto + plain fallback text with zero phone emoji.
        var summary = new CallSummaryDto(
            RoomId: "room-77",
            Mode: "video",
            DurationSeconds: 7,
            Participants: ["You", "Ino"],
            ToolsUsed: ["files.search"],
            Transcript:
            [
                new CallTranscriptLineDto("You", "Show my docs", T0),
                new CallTranscriptLineDto("Ino", "Found 3 docs", T0.AddSeconds(3)),
            ],
            StartedAt: T0,
            EndedAt: T0.AddSeconds(7));

        await conversation.PostCallSummary(summary, "call-room-77", Ct);

        var view = await conversation.Read();
        var posted = Assert.Single(view.Entries.OfType<Said>(), static s => s.Id == EntryIds.Post("call-room-77"));
        Assert.Equal("Video call · 7 s", posted.Text);
        Assert.DoesNotContain("📞", posted.Text, StringComparison.Ordinal);
        Assert.NotNull(posted.CallSummary);
        Assert.Equal("room-77", posted.CallSummary!.RoomId);
        Assert.Equal(2, posted.CallSummary!.Transcript.Length);

        // 2. SetTyping emits ephemeral signal without bumping conversation revision.
        var revBeforeTyping = view.Revision;
        await conversation.SetTyping(true, Ct);
        await conversation.SetTyping(false, Ct);
        var viewAfterTyping = await conversation.Read();
        Assert.Equal(revBeforeTyping, viewAfterTyping.Revision);

        // 3. Concurrent interleaved writes serialized by _writeGate without corruption.
        var writes = Enumerable.Range(0, 8)
            .Select(i => conversation.Post($"Concurrent note {i}", $"note-{i}"))
            .ToArray();
        await Task.WhenAll(writes);

        var finalView = await conversation.Read();
        Assert.Equal(9, finalView.Entries.OfType<Said>().Count());
    }

    [Fact]
    public async Task ThreadDirectory_UsesWindowOpenUri_AndStopsWritingLegacyConversationsList()
    {
        await using var os = CreateChatTestOs();

        using var owner = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", OwnerBrain), Standing.Owner));
        var directory = os.Brain.Get<IThreadDirectory>(IThreadDirectory.DefaultKey);

        var created = await directory.Create("arch-notes", "Architecture Notes");
        var entry = await directory.Get(created.Id);
        Assert.NotNull(entry);
        Assert.Equal("Architecture Notes", entry!.Title);

        // OpenThreadActionUrl must use os://window/open?app=ino&args=... (never legacy os://app/ino?conversation=...).
        var url = ThreadDirectoryNeuron.OpenThreadActionUrl(created.Id);
        Assert.StartsWith("os://window/open?app=ino&args=", url, StringComparison.Ordinal);
        Assert.DoesNotContain("os://app/ino", url, StringComparison.Ordinal);
    }

    [Fact]
    public void Domain_ToSummary_And_SynthesizeMainSummary_Propagate_IncludeIno()
    {
        var mainSummary = ChatWorkspaceDomain.SynthesizeMainSummary(OwnerBrain, T0);
        Assert.True(mainSummary.IncludeIno);

        var directAssistant = new ThreadEntry("s1", "Assistant", T0, Archived: false, Kind: ThreadKind.DirectAssistant);
        var squad = new ThreadEntry("s2", "Squad", T0, Archived: false, Kind: ThreadKind.Squad);
        var dm = new ThreadEntry("dm-1", "Bob", T0, Archived: false, Kind: ThreadKind.DirectPerson, TrustPosture: ThreadTrustPosture.CrossBrainShared);
        var roomDefault = new ThreadEntry("r1", "Room Default", T0, Archived: false, Kind: ThreadKind.SharedRoom, TrustPosture: ThreadTrustPosture.CrossBrainShared);
        var roomWithIno = new ThreadEntry("r2", "Room With Ino", T0, Archived: false, Kind: ThreadKind.SharedRoom, TrustPosture: ThreadTrustPosture.CrossBrainShared, IncludeIno: true);
        var roomWithoutIno = new ThreadEntry("r3", "Room Without Ino", T0, Archived: false, Kind: ThreadKind.SharedRoom, TrustPosture: ThreadTrustPosture.CrossBrainShared, IncludeIno: false);

        Assert.True(ChatWorkspaceDomain.ToSummary(OwnerBrain, directAssistant).IncludeIno);
        Assert.True(ChatWorkspaceDomain.ToSummary(OwnerBrain, squad).IncludeIno);
        Assert.False(ChatWorkspaceDomain.ToSummary(OwnerBrain, dm).IncludeIno);
        Assert.False(ChatWorkspaceDomain.ToSummary(OwnerBrain, roomDefault).IncludeIno);
        Assert.True(ChatWorkspaceDomain.ToSummary(OwnerBrain, roomWithIno).IncludeIno);
        Assert.False(ChatWorkspaceDomain.ToSummary(OwnerBrain, roomWithoutIno).IncludeIno);

        var jsonWithIno = JsonSerializer.Serialize(
            ChatWorkspaceDomain.ToSummary(OwnerBrain, roomWithIno),
            ChatWorkspaceJsonContext.Default.ChatThreadSummaryDto);
        Assert.Contains("\"includeIno\":true", jsonWithIno, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChatWorkspaceNeuron_CreateRoom_Persists_IncludeIno_On_Summary()
    {
        await using var os = CreateChatTestOs();
        using var owner = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", OwnerBrain), Standing.Owner));
        var chat = os.Get<IChatWorkspace>(ChatWorkspaceDefaults.Id(OwnerBrain));

        var withIno = await chat.CreateRoom("Design Room", [], includeAssistant: true, Ct);
        var withoutIno = await chat.CreateRoom("Human Room", [], includeAssistant: false, Ct);

        Assert.True(withIno.IncludeIno);
        Assert.False(withoutIno.IncludeIno);

        var shelf = await chat.GetShelf(ct: Ct);
        Assert.Contains(shelf.FriendsAndRooms, r => r.Id == withIno.Id && r.IncludeIno);
        Assert.Contains(shelf.FriendsAndRooms, r => r.Id == withoutIno.Id && !r.IncludeIno);
    }

    [Fact]
    public void Domain_ProjectMessages_AttachesToolNamesHidesReplacingAndProjectsFailedRuns()
    {
        var convId = ConversationId.Parse("main");
        var human = new Participant.Human(new AccountId("owner"));
        var assistant = new Participant.Assistant("ino");
        var oldReplyId = EntryIds.Reply("r-old");
        var activeReplyId = EntryIds.Reply("r-good");

        var entries = new ConversationEntry[]
        {
            new Said(EntryIds.Said("r-good"), human, T0, "Check memory"),
            new Called(EntryIds.Call("r-good", "c1"), assistant, T0.AddSeconds(1), "ai_memory_search", "{}"),
            new Called(EntryIds.Call("r-good", "c2"), assistant, T0.AddSeconds(2), "web_read", "{}"),
            new Said(activeReplyId, assistant, T0.AddSeconds(3), "Found it!", new ModelId("gpt-5.4")),
            new Said(oldReplyId, assistant, T0.AddSeconds(4), "Being regenerated..."),
        };

        var failedRun = new AgentRun("r-failed", AgentRunStatus.Failed, "Crash test", T0.AddSeconds(5))
        {
            EndedAt = T0.AddSeconds(6),
            Error = "Provider rate limit exceeded.",
            ToolCalls = [new AgentToolCall("c3", "files_read", "{}")],
        };

        var view = new ConversationView(
            convId,
            Revision: 7,
            Participants: [human, assistant],
            Entries: entries,
            Active: null,
            Runs: [failedRun],
            Blocked: false,
            Contexts: [])
        {
            Replacing = oldReplyId,
        };

        var projected = ChatWorkspaceDomain.ProjectMessages(view);
        Assert.Equal(3, projected.Length);
        Assert.DoesNotContain(projected, m => m.EntryId == oldReplyId.Value);

        var goodReply = Assert.Single(projected, m => m.EntryId == activeReplyId.Value);
        Assert.NotNull(goodReply.ToolNames);
        Assert.Equal(["ai_memory_search", "web_read"], goodReply.ToolNames!);
        Assert.Equal("gpt-5.4", goodReply.ModelId);

        var failedMsg = Assert.Single(projected, m => m.EntryId == EntryIds.Reply("r-failed").Value);
        Assert.Equal("Provider rate limit exceeded.", failedMsg.ErrorText);
        Assert.NotNull(failedMsg.ToolNames);
        Assert.Equal(["files_read"], failedMsg.ToolNames!);
    }

    [Fact]
    public void Domain_ProjectMessages_DistinguishesViewerSelfFromFriendAndPropagatesAvatars()
    {
        var alice = new Participant.Human(new AccountId("alice"));
        var bob = new Participant.Human(new AccountId("bob"));
        var view = new ConversationView(
            Id: ConversationId.Parse("dm-alice-bob"),
            Revision: 2,
            Participants: [alice, bob],
            Entries:
            [
                new Said(EntryIds.Said("m1"), alice, T0, "Hey Bob!"),
                new Said(EntryIds.Said("m2"), bob, T0.AddSeconds(2), "Hey Alice!"),
            ],
            Active: null,
            Runs: [],
            Blocked: false,
            Contexts: []);

        var bobFriends = new[]
        {
            new Friend(new AccountId("alice"), new BrainId("alice-brain"), "Alice Wonderland", T0, AvatarUrl: "https://lh3.googleusercontent.com/a/alice"),
        };

        var asBob = ChatWorkspaceDomain.ProjectMessages(
            view,
            viewerAccount: "bob",
            friends: bobFriends,
            viewerDisplayName: "Bob Builder",
            viewerAvatarUrl: "https://lh3.googleusercontent.com/a/bob");
        Assert.Equal(2, asBob.Length);

        Assert.False(asBob[0].IsSelf);
        Assert.Equal("Alice Wonderland", asBob[0].AuthorName);
        Assert.Equal("https://lh3.googleusercontent.com/a/alice", asBob[0].AuthorAvatarUrl);

        Assert.True(asBob[1].IsSelf);
        Assert.Equal("Bob Builder", asBob[1].AuthorName);
        Assert.Equal("https://lh3.googleusercontent.com/a/bob", asBob[1].AuthorAvatarUrl);
    }
}
