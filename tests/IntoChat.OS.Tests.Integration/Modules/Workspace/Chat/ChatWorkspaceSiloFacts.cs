using System.Collections.Concurrent;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Signalling;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Tests.Integration.Ino;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Handles;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Integration.Modules.Workspace.Chat;

// Real Orleans Silo end-to-end verification of headless ChatWorkspaceNeuron (chat.workspace / default):
// proves NeuronSurface.Call (exact Flutter callNeuron('chat.workspace', 'default', ...) path),
// GetShelf, GetThread, SendMessage with explicit ModelId, CreateInoSession, CreateDm, CreateRoom,
// ClearTodaySessions (preserving main), SelectModel, SetTyping, HeartbeatPresence, PostCallSummary / CallSummaryDto,
// SignalLog.Live watch on ChatShelfChanged, and cross-brain AccessGate isolation.
[Collection(nameof(InoSiloCollection))]
public sealed class ChatWorkspaceSiloFacts(InoSiloFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ChatWorkspace_shelf_thread_send_rooms_models_call_summary_signals_and_access_gate_work_on_real_silo()
    {
        const string chatAlias = ChatWorkspaceDefaults.TypeName;
        var alice = fixture.NewBrain("chat-alice");
        var bob = fixture.NewBrain("chat-bob");
        var carol = fixture.NewBrain("chat-carol");
        var surface = fixture.Services.GetRequiredService<NeuronSurface>();
        var aliceKey = $"{alice}/{ChatWorkspaceDefaults.DefaultKey}";

        fixture.Model.ClearRequests();
        fixture.Model.Reply("Silo Ino reply!");

        // Claim handles and set profiles on the silo.
        foreach (var (brain, name) in new[] { (alice, "Alice Chat"), (bob, "Bob Chat"), (carol, "Carol Chat") })
        {
            using var person = fixture.AsPerson(brain);
            await SiloNeurons.Get<IProfile>(fixture.Services, new NeuronId(new BrainId(brain), "os.profile", "profile"))
                .UpdateProfile(brain, name, "", []);
            Assert.True(await SiloNeurons.Get<IHandleDirectory>(fixture.Services, IHandleDirectory.IdOf(brain)).Claim(brain));
        }

        // Befriend Alice <-> Bob, and Alice <-> Carol, on the real silo.
        Code shortCode;
        using (fixture.AsPerson(alice))
        {
            shortCode = await SiloNeurons.Get<IFriends>(fixture.Services, FriendsDefaults.Id(alice)).MintShortCode();
        }
        using (fixture.AsPerson(bob))
        {
            await SiloNeurons.Get<IFriends>(fixture.Services, FriendsDefaults.Id(bob)).Redeem(shortCode);
        }
        Code carolCode;
        using (fixture.AsPerson(alice))
        {
            carolCode = await SiloNeurons.Get<IFriends>(fixture.Services, FriendsDefaults.Id(alice)).MintShortCode();
        }
        using (fixture.AsPerson(carol))
        {
            await SiloNeurons.Get<IFriends>(fixture.Services, FriendsDefaults.Id(carol)).Redeem(carolCode);
        }

        // Watch ChatShelfChanged signals on Alice's brain via SignalLog.Live (exact gRPC Watch path).
        var watched = new ConcurrentQueue<ChatShelfChanged>();
        using var watchCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var watchReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var watchTask = Task.Run(async () =>
        {
            using var watcher = fixture.AsPerson(alice);
            await foreach (var entry in SignalLog.Live(
                fixture.Services,
                ChatWorkspaceDefaults.Id(alice),
                [SignalLog.Alias(typeof(ChatShelfChanged))],
                "watch/chat-silo-" + Guid.NewGuid().ToString("N"),
                () =>
                {
                    watchReady.TrySetResult();
                    return Task.CompletedTask;
                },
                watchCts.Token))
            {
                if (!SignalLog.IsGap(entry))
                {
                    var changed = JsonSerializer.Deserialize(entry.Payload.GetRawText(), ChatWorkspaceJsonContext.Default.ChatShelfChanged);
                    if (changed is not null)
                    {
                        watched.Enqueue(changed);
                    }
                }
            }
        }, watchCts.Token);
        await watchReady.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);

        // 1. GetShelf via NeuronSurface.Call initializes "main" in Pinned and NEVER duplicates in Today.
        using (fixture.AsPerson(alice))
        {
            var shelfJson = await surface.Call(chatAlias, aliceKey, nameof(IChatWorkspace.GetShelf), "[false]", Ct);
            Assert.NotNull(shelfJson);
            var shelf = JsonSerializer.Deserialize(shelfJson!.Value.GetRawText(), ChatWorkspaceJsonContext.Default.ChatShelfDto)!;
            Assert.Equal("main", shelf.ActiveThreadId);
            Assert.Contains(shelf.Pinned, static t => t.Id == "main" && t.IsMain && t.CanCall);
            Assert.DoesNotContain(shelf.Today, static t => t.Id == "main");

            // 2. CreateInoSession, SelectModel(makeDefault=true), and SendMessage with explicit ModelId via NeuronSurface.Call.
            var sessionJson = await surface.Call(
                chatAlias,
                aliceKey,
                nameof(IChatWorkspace.CreateInoSession),
                JsonSerializer.Serialize(new object?[] { "Silo Sprint", "openai/gpt-5" }),
                Ct);
            var session = JsonSerializer.Deserialize(sessionJson!.Value.GetRawText(), ChatWorkspaceJsonContext.Default.ChatThreadSummaryDto)!;
            Assert.Equal("Silo Sprint", session.Title);

            await surface.Call(
                chatAlias,
                aliceKey,
                nameof(IChatWorkspace.SelectModel),
                JsonSerializer.Serialize(new object[] { session.Id, "anthropic/claude-sonnet-4", true }),
                Ct);

            var persistedSettings = await SiloNeurons.Get<IUserSettings>(fixture.Services, $"{alice}/settings").Read();
            Assert.Contains(persistedSettings.Roles ?? [], static r => r.Role == ModelRole.Chat && r.Model.Value == "anthropic/claude-sonnet-4");

            var sendJson = await surface.Call(
                chatAlias,
                aliceKey,
                nameof(IChatWorkspace.SendMessage),
                JsonSerializer.Serialize(new object?[] { session.Id, "Hello from Silo!", "anthropic/claude-sonnet-4", null, "client-1", null }),
                Ct);
            var sent = JsonSerializer.Deserialize(sendJson!.Value.GetRawText(), ChatWorkspaceJsonContext.Default.ChatSendResultDto)!;
            Assert.Equal(session.Id, sent.ThreadId);
            Assert.Equal("anthropic/claude-sonnet-4", sent.ModelId);

            // 3. SetTyping + HeartbeatPresence + GetPresence via NeuronSurface.Call.
            await surface.Call(chatAlias, aliceKey, nameof(IChatWorkspace.SetTyping), JsonSerializer.Serialize(new object[] { session.Id, true }), Ct);
            await surface.Call(chatAlias, aliceKey, nameof(IChatWorkspace.HeartbeatPresence), JsonSerializer.Serialize(new object[] { session.Id }), Ct);
            var presenceJson = await surface.Call(chatAlias, aliceKey, nameof(IChatWorkspace.GetPresence), JsonSerializer.Serialize(new object[] { session.Id }), Ct);
            var presence = JsonSerializer.Deserialize(presenceJson!.Value.GetRawText(), ChatWorkspaceJsonContext.Default.ChatPresenceMemberDtoArray)!;
            Assert.Contains(presence, p => p.Account == alice && p.IsTyping && p.IsOnline);

            // 4. PostCallSummary directly on IConversation -> GetThread projects Role = "call_summary" + CallSummaryDto + zero emoji.
            var sessionConv = SiloNeurons.Get<IConversation>(
                fixture.Services,
                new NeuronId(new BrainId(alice), IConversation.Type, IConversation.KeyOf(ConversationId.Parse(session.Id))));
            var endedAt = DateTimeOffset.UtcNow;
            await sessionConv.PostCallSummary(
                new CallSummaryDto(
                    RoomId: "silo-room-1",
                    Mode: "audio",
                    DurationSeconds: 14,
                    Participants: ["You", "Ino"],
                    ToolsUsed: ["files.list"],
                    Transcript: [new CallTranscriptLineDto("You", "Check files", endedAt.AddSeconds(-10))],
                    StartedAt: endedAt.AddSeconds(-14),
                    EndedAt: endedAt),
                "silo-call-1",
                Ct);

            var pageJson = await surface.Call(chatAlias, aliceKey, nameof(IChatWorkspace.GetThread), JsonSerializer.Serialize(new object[] { session.Id, 0L }), Ct);
            var page = JsonSerializer.Deserialize(pageJson!.Value.GetRawText(), ChatWorkspaceJsonContext.Default.ChatThreadPageDto)!;
            var callMsg = Assert.Single(page.Messages, static m => m.Role == "call_summary");
            Assert.Equal("Voice call · 14 s", callMsg.Text);
            Assert.DoesNotContain("📞", callMsg.Text, StringComparison.Ordinal);
            Assert.NotNull(callMsg.CallSummary);
            Assert.Equal("silo-room-1", callMsg.CallSummary!.RoomId);

            // 5. CreateDm and CreateRoom with Bob on real Silo.
            var dmJson = await surface.Call(chatAlias, aliceKey, nameof(IChatWorkspace.CreateDm), JsonSerializer.Serialize(new object[] { bob }), Ct);
            var dm = JsonSerializer.Deserialize(dmJson!.Value.GetRawText(), ChatWorkspaceJsonContext.Default.ChatThreadSummaryDto)!;
            Assert.Equal(ThreadKind.DirectPerson, dm.Kind);
            Assert.Equal(ThreadTrustPosture.CrossBrainShared, dm.TrustPosture);

            var roomJson = await surface.Call(chatAlias, aliceKey, nameof(IChatWorkspace.CreateRoom), JsonSerializer.Serialize(new object[] { "Design Sync", new[] { bob }, true }), Ct);
            var room = JsonSerializer.Deserialize(roomJson!.Value.GetRawText(), ChatWorkspaceJsonContext.Default.ChatThreadSummaryDto)!;
            Assert.Equal(ThreadKind.SharedRoom, room.Kind);
            Assert.Equal("Design Sync", room.Title);

            // 5b. Add Carol to the room: she sees it and the thread counts her; removing her drops it from her directory.
            var roomThread = new NeuronId(new BrainId(alice), IConversation.Type, IConversation.KeyOf(ConversationId.Parse(room.Id)));
            await surface.Call(chatAlias, aliceKey, nameof(IChatWorkspace.AddMembers), JsonSerializer.Serialize(new object[] { room.Id, new[] { carol } }), Ct);

            var memberPageJson = await surface.Call(chatAlias, aliceKey, nameof(IChatWorkspace.GetThread), JsonSerializer.Serialize(new object[] { room.Id, 0L }), Ct);
            var memberPage = JsonSerializer.Deserialize(memberPageJson!.Value.GetRawText(), ChatWorkspaceJsonContext.Default.ChatThreadPageDto)!;
            Assert.True(memberPage.Thread.MemberCount >= 2);

            using (fixture.AsPerson(carol))
            {
                var carolDirectory = SiloNeurons.Get<IThreadDirectory>(fixture.Services, new NeuronId(new BrainId(carol), Threads.Type, IThreadDirectory.DefaultKey));
                Assert.Contains((await carolDirectory.List()).Entries, entry => entry.Thread == roomThread);
            }

            await surface.Call(chatAlias, aliceKey, nameof(IChatWorkspace.RemoveMember), JsonSerializer.Serialize(new object[] { room.Id, carol }), Ct);
            await AsyncWait.EventuallyAsync(async () =>
            {
                using var carolScope = fixture.AsPerson(carol);
                var carolDirectory = SiloNeurons.Get<IThreadDirectory>(fixture.Services, new NeuronId(new BrainId(carol), Threads.Type, IThreadDirectory.DefaultKey));
                return (await carolDirectory.List()).Entries.All(entry => entry.Thread != roomThread);
            }, timeout: TimeSpan.FromSeconds(10), ct: Ct);

            // 6. ClearTodaySessions clears ephemeral session while preserving main, DM, and Room.
            var clearedJson = await surface.Call(chatAlias, aliceKey, nameof(IChatWorkspace.ClearTodaySessions), "[]", Ct);
            Assert.True(clearedJson!.Value.GetInt32() >= 1);

            var afterClearJson = await surface.Call(chatAlias, aliceKey, nameof(IChatWorkspace.GetShelf), "[true]", Ct);
            var afterClear = JsonSerializer.Deserialize(afterClearJson!.Value.GetRawText(), ChatWorkspaceJsonContext.Default.ChatShelfDto)!;
            Assert.Contains(afterClear.Pinned, static t => t.Id == "main");
            Assert.Contains(afterClear.FriendsAndRooms, t => t.Id == dm.Id);
            Assert.Contains(afterClear.FriendsAndRooms, t => t.Id == room.Id);
            Assert.Contains(afterClear.Archived, t => t.Id == session.Id);
        }

        // 7. Verify ChatShelfChanged live watch received events on the Silo.
        await AsyncWait.EventuallyAsync(() => !watched.IsEmpty, timeout: TimeSpan.FromSeconds(5), ct: Ct);
        Assert.NotEmpty(watched);

        watchCts.Cancel();
        try { await watchTask; } catch (OperationCanceledException) { }

        // 8. Cross-brain AccessGate blocks Carol from calling Alice's chat.workspace.
        using (fixture.AsPerson(carol))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                surface.Call(chatAlias, aliceKey, nameof(IChatWorkspace.GetShelf), "[false]", Ct));
        }
    }
}
