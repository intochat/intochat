using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Testing;
using IntoChat.OS.Apps;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Prompts;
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
    public void ChatWorkspaceDomain_ShelfClearTodayModelCatalogProjectMessagesJsonAndBundleInvariantsHold()
    {
        var bundle = ChatWorkspaceNeuron.Bundle;
        Assert.Equal(("ino", "Chat", 1), (bundle.Name, bundle.Manifest.Title, bundle.Manifest.Dock));
        Assert.Null(typeof(ShippedShellAppsModule).Assembly.GetTypes().FirstOrDefault(static t => t.Name is "InoApp" or "RoomChecklistApp"));

        var main = new ThreadEntry("main", "Ino", T0, Archived: false, Preview: "Ready", Kind: ThreadKind.DirectAssistant, IsPinned: true);
        var today = new ThreadEntry("session-1", "Quick question", T0.AddMinutes(5), Archived: false, Preview: "Hi", Kind: ThreadKind.DirectAssistant);
        var fav = new ThreadEntry("session-fav", "Architecture", T0.AddMinutes(2), Archived: false, Kind: ThreadKind.DirectAssistant, IsFavourite: true);
        var foldered = new ThreadEntry("session-folder", "Roadmap", T0.AddMinutes(3), Archived: false, Kind: ThreadKind.DirectAssistant, Folder: "Projects");
        var dm = new ThreadEntry("dm-bob", "Bob", T0.AddMinutes(8), Archived: false, UnreadCount: 3, Kind: ThreadKind.DirectPerson, TrustPosture: ThreadTrustPosture.CrossBrainShared);
        var archived = new ThreadEntry("session-old", "Old chat", T0.AddHours(-2), Archived: true, Kind: ThreadKind.DirectAssistant);

        var models = new ChatModelCatalogDto("openai/gpt-5", []);
        var shelf = ChatWorkspaceDomain.BuildShelf(OwnerBrain, "main", [main, today, fav, foldered, dm], [archived], 2, models, T0);
        Assert.Equal(("main", 3, 2), (shelf.ActiveThreadId, shelf.TotalUnread, shelf.PendingFriendRequestCount));
        Assert.Equal(["Projects"], shelf.Folders);
        Assert.True(Assert.Single(shelf.Pinned).IsMain);
        Assert.DoesNotContain(shelf.Today, static t => t.Id is "main" or "session-fav");
        Assert.Contains(shelf.Today, static t => t.Id == "session-1");
        Assert.Single(shelf.FriendsAndRooms, static t => t.Id == "dm-bob" && t.CanCall);
        Assert.False(Assert.Single(shelf.Archived).CanCall);

        var unpinnedShelf = ChatWorkspaceDomain.BuildShelf(OwnerBrain, "main", [main with { IsPinned = false, Title = "Hey" }, today, dm], [], 0, models, T0);
        Assert.DoesNotContain(unpinnedShelf.Today, static t => t.Id == "main");
        Assert.Contains(unpinnedShelf.FriendsAndRooms, static t => t.Id == "main");

        Assert.False(ChatWorkspaceDomain.ShouldClearToday(main));
        Assert.False(ChatWorkspaceDomain.ShouldClearToday(fav));
        Assert.False(ChatWorkspaceDomain.ShouldClearToday(foldered));
        Assert.False(ChatWorkspaceDomain.ShouldClearToday(dm));
        Assert.False(ChatWorkspaceDomain.ShouldClearToday(archived));
        Assert.True(ChatWorkspaceDomain.ShouldClearToday(today));

        // IncludeIno summary mapping
        Assert.True(ChatWorkspaceDomain.SynthesizeMainSummary(OwnerBrain, T0).IncludeIno);
        Assert.False(ChatWorkspaceDomain.ToSummary(OwnerBrain, dm).IncludeIno);
        var roomWithIno = new ThreadEntry("r2", "Room", T0, false, Kind: ThreadKind.SharedRoom, TrustPosture: ThreadTrustPosture.CrossBrainShared, IncludeIno: true);
        Assert.Contains("\"includeIno\":true", JsonSerializer.Serialize(ChatWorkspaceDomain.ToSummary(OwnerBrain, roomWithIno), ChatWorkspaceJsonContext.Default.ChatThreadSummaryDto), StringComparison.Ordinal);

        // Model catalog
        var settings = new UserSettingsState("Vlad", "dark", "openai/gpt-4o", [], Roles: [new RoleChoice(ModelRole.Chat, new ModelId("anthropic/claude-sonnet-4"))]);
        ModelCard[] cards =
        [
            new(new ModelId("anthropic/claude-sonnet-4"), AiProvider.Anthropic, "Claude Sonnet 4", "Fast", Where.Cloud, Abilities.Text | Abilities.Tools | Abilities.Vision | Abilities.Reasoning, Tier.Balanced),
            new(new ModelId("ollama/gemma4:12b"), AiProvider.Ollama, "Gemma 4 12B", "Local", Where.Device, Abilities.Text, Tier.Balanced),
            new(new ModelId("openai/text-embedding-3-large"), AiProvider.OpenAI, "Embed 3", "Embed", Where.Cloud, Abilities.Embed, Tier.Fast),
        ];
        var catalog = ChatWorkspaceDomain.BuildModelCatalog(settings, cards, [new(new ModelId("anthropic/claude-sonnet-4"), true, null), new(new ModelId("ollama/gemma4:12b"), false, "Not installed")]);
        Assert.Equal(("anthropic/claude-sonnet-4", 2), (catalog.DefaultModelId, catalog.Options.Length));

        // ProjectMessages: call summary, tool names, replacing filter, failed runs, self vs friend avatars
        var summary = new CallSummaryDto("room-42", "audio", 7, ["You", "Ino"], ["files.list"], [new CallTranscriptLineDto("You", "Hello", T0)], T0, T0.AddSeconds(7));
        var oldReplyId = EntryIds.Reply("r-old");
        var activeReplyId = EntryIds.Reply("r-good");
        var failedRun = new AgentRun("r-failed", AgentRunStatus.Failed, "Crash test", T0.AddSeconds(5)) { EndedAt = T0.AddSeconds(6), Error = "Provider rate limit exceeded.", ToolCalls = [new AgentToolCall("c3", "files_read", "{}")] };
        var convView = new ConversationView(
            ConversationId.Parse("main"), 7, [new Participant.Human(new AccountId("owner")), new Participant.Assistant("ino")],
            [
                new Said(EntryIds.Said("r-good"), new Participant.Human(new AccountId("owner")), T0, "Check memory"),
                new Called(EntryIds.Call("r-good", "c1"), new Participant.Assistant("ino"), T0.AddSeconds(1), "ai_memory_search", "{}"),
                new Said(activeReplyId, new Participant.Assistant("ino"), T0.AddSeconds(3), "Found it!", new ModelId("gpt-5.4")),
                new Said(oldReplyId, new Participant.Assistant("ino"), T0.AddSeconds(4), "Being regenerated..."),
                new Said(EntryIds.Post("call-room-42"), new Participant.Assistant("ino"), T0.AddSeconds(7), "Voice call · 7 s", CallSummary: summary),
            ],
            null, [failedRun], false, [])
        { Replacing = oldReplyId };

        var projected = ChatWorkspaceDomain.ProjectMessages(convView);
        Assert.DoesNotContain(projected, m => m.EntryId == oldReplyId.Value);
        Assert.Contains(projected, m => m.Role == "call_summary" && m.CallSummary?.RoomId == "room-42" && !m.Text.Contains("📞", StringComparison.Ordinal));
        Assert.Equal(["ai_memory_search"], projected.Single(m => m.EntryId == activeReplyId.Value).ToolNames!);
        Assert.Equal("Provider rate limit exceeded.", projected.Single(m => m.EntryId == EntryIds.Reply("r-failed").Value).ErrorText);

        var dmView = new ConversationView(ConversationId.Parse("dm-alice-bob"), 2, [new Participant.Human(new AccountId("alice")), new Participant.Human(new AccountId("bob"))],
            [new Said(EntryIds.Said("m1"), new Participant.Human(new AccountId("alice")), T0, "Hey Bob!"), new Said(EntryIds.Said("m2"), new Participant.Human(new AccountId("bob")), T0.AddSeconds(2), "Hey Alice!")],
            null, [], false, []);
        var asBob = ChatWorkspaceDomain.ProjectMessages(dmView, "bob", [new Friend(new AccountId("alice"), new BrainId("alice-brain"), "Alice Wonderland", T0, AvatarUrl: "https://a/alice")], "Bob Builder", "https://a/bob");
        Assert.Equal((false, "Alice Wonderland", true, "Bob Builder"), (asBob[0].IsSelf, asBob[0].AuthorName, asBob[1].IsSelf, asBob[1].AuthorName));

        var msgJson = JsonSerializer.Serialize(projected[0], ChatWorkspaceJsonContext.Default.ChatMessageDto);
        Assert.DoesNotContain("\"callSummary\"", msgJson, StringComparison.Ordinal);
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
    public async Task ThreadDirectoryAndCreateRoom_UseWindowOpenUriAndPersistIncludeIno()
    {
        await using var os = CreateChatTestOs();
        using var owner = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", OwnerBrain), Standing.Owner));
        var directory = os.Brain.Get<IThreadDirectory>(IThreadDirectory.DefaultKey);

        var created = await directory.Create("arch-notes", "Architecture Notes");
        Assert.Equal("Architecture Notes", (await directory.Get(created.Id))!.Title);
        var url = ThreadDirectoryNeuron.OpenThreadActionUrl(created.Id);
        Assert.StartsWith("os://window/open?app=ino&args=", url, StringComparison.Ordinal);
        Assert.DoesNotContain("os://app/ino", url, StringComparison.Ordinal);

        var chat = os.Get<IChatWorkspace>(ChatWorkspaceDefaults.Id(OwnerBrain));
        var withIno = await chat.CreateRoom("Design Room", [], includeAssistant: true, Ct);
        var withoutIno = await chat.CreateRoom("Human Room", [], includeAssistant: false, Ct);
        Assert.Equal((true, false), (withIno.IncludeIno, withoutIno.IncludeIno));

        var shelf = await chat.GetShelf(ct: Ct);
        Assert.Contains(shelf.FriendsAndRooms, r => r.Id == withIno.Id && r.IncludeIno);
        Assert.Contains(shelf.FriendsAndRooms, r => r.Id == withoutIno.Id && !r.IncludeIno);
    }

    [Fact]
    public async Task SendMessage_AutoRefreshesStaleSeatedPersonaWhilePreservingModel()
    {
        await using var os = CreateChatTestOs();
        using var owner = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", OwnerBrain), Standing.Owner));

        var chat = os.Get<IChatWorkspace>(ChatWorkspaceDefaults.Id(OwnerBrain));
        var session = await chat.CreateInoSession("Legacy Thread", new ModelId("llamacpp/qwen2.5-coder-14b-uncensored"), Ct);

        // Simulate a stale persisted persona from an older conversation state.
        var convId = new NeuronId(OwnerBrain, IConversation.Type, IConversation.KeyOf(ConversationId.Parse(session.Id)));
        var conv = os.Get<IConversation>(convId);
        var staleDef = InoAssistantDefinition.For(settings: null, new ModelId("llamacpp/qwen2.5-coder-14b-uncensored")) with
        {
            Instructions = "You are Knot-GI Jarvis and Principal Software Engineer/Designer.",
        };
        await conv.Seat(InoAssistantDefinition.DefaultAgentId, staleDef);

        // Sending a message with explicitModel == null should auto-refresh Instructions while preserving the seated Model.
        await chat.SendMessage(session.Id, "vibe me a calculator", model: null, attachments: null, ct: Ct);

        var refreshed = await conv.ReadSeatedAgent(InoAssistantDefinition.DefaultAgentId, Ct);
        Assert.NotNull(refreshed);
        Assert.Equal("llamacpp/qwen2.5-coder-14b-uncensored", refreshed!.Model?.Model);
        Assert.DoesNotContain("Principal Software Engineer", refreshed.Instructions, StringComparison.Ordinal);
        Assert.Contains("screen_compose", refreshed.Instructions, StringComparison.Ordinal);
    }
}
