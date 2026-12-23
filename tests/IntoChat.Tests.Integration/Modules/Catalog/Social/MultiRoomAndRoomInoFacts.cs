using IntoChat.Access;
using IntoChat.Testing;
using IntoChat.UI;
using IntoChat.Capabilities.Identity;
using IntoChat.Chat;
using IntoChat.Tests.Integration;
using IntoChat.Tests.Integration.Journeys;
using IntoChat.Tests.Integration.Social;
using IntoChat.Tests.Support.Fakes;
using IntoChat.Tests.Support.Fakes.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.Apps.Tests.Integration.Social;

public sealed class MultiRoomAndRoomInoFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task MultiRoomCreateListInviteLeaveAndReactiveSignalsWork()
    {
        await using var os = await Journey.Start(NeuronRuntimeKind.TestOS, _ => { }, Ct);
        var (alice, bob, carol) = (os.Person("alice"), os.Person("bob"), os.Person("carol"));
        await alice.BefriendAsync(bob, Ct);
        await alice.BefriendAsync(carol, Ct);

        var dmId = await IntegrationTestHelpers.CreateSharedRoomAsync(alice.Services, alice.Brain, "Bob", ThreadKind.DirectPerson, "dm-bob", caller: alice.Caller, ct: Ct);
        var groupId = await IntegrationTestHelpers.CreateSharedRoomAsync(alice.Services, alice.Brain, "Weekend Trip", ThreadKind.SharedRoom, "trip-group", caller: alice.Caller, ct: Ct);
        await IntegrationTestHelpers.ConfigureThreadAsync(alice.Services, dmId, ThreadTrustPosture.CrossBrainShared, ThreadKind.DirectPerson, "Bob", alice.Caller, Ct);
        await IntegrationTestHelpers.InviteMembersAsync(alice.Services, dmId, new AccountId(bob.Account), bob.Brain, Role.Editor, alice.Caller, Ct);
        await IntegrationTestHelpers.ConfigureThreadAsync(alice.Services, groupId, ThreadTrustPosture.CrossBrainShared, ThreadKind.SharedRoom, "Weekend Trip", alice.Caller, Ct);
        await IntegrationTestHelpers.InviteMembersAsync(alice.Services, groupId, new AccountId(bob.Account), bob.Brain, Role.Editor, alice.Caller, Ct);
        await IntegrationTestHelpers.InviteMembersAsync(alice.Services, groupId, new AccountId(carol.Account), carol.Brain, Role.Viewer, alice.Caller, Ct);

        var aliceRooms = (await IntegrationTestHelpers.ListShelfAsync(alice.Services, alice.Brain, archived: false, alice.Caller, Ct)).Entries
            .Where(static e => e.TrustPosture == ThreadTrustPosture.CrossBrainShared)
            .ToArray();
        Assert.Equal(2, aliceRooms.Length);
        Assert.Contains(aliceRooms, r => r.Thread == dmId && r.Kind == ThreadKind.DirectPerson && r.IsHost);
        Assert.Contains(aliceRooms, r => r.Thread == groupId && r.Kind == ThreadKind.SharedRoom && r.IsHost);

        var bobRooms = (await IntegrationTestHelpers.ListShelfAsync(bob.Services, bob.Brain, archived: false, bob.Caller, Ct)).Entries
            .Where(static e => e.TrustPosture == ThreadTrustPosture.CrossBrainShared)
            .ToArray();
        Assert.Equal(2, bobRooms.Length);
        Assert.All(bobRooms, r => Assert.False(r.IsHost));
        Assert.Contains(bobRooms, r => r.Thread == dmId && r.Kind == ThreadKind.DirectPerson && r.Title == "alice");
        Assert.Contains(bobRooms, r => r.Thread == groupId && r.Kind == ThreadKind.SharedRoom && r.Title == "Weekend Trip");

        await IntegrationTestHelpers.LeaveThreadAsync(bob.Services, groupId, bob.Caller, Ct);
        await IntegrationTestHelpers.LeaveShelfThreadAsync(bob.Services, bob.Brain, groupId, bob.Caller, Ct);
        var bobRoomsAfterLeave = (await IntegrationTestHelpers.ListShelfAsync(bob.Services, bob.Brain, archived: false, bob.Caller, Ct)).Entries
            .Where(static e => e.TrustPosture == ThreadTrustPosture.CrossBrainShared)
            .ToArray();
        Assert.Single(bobRoomsAfterLeave);
        Assert.DoesNotContain(bobRoomsAfterLeave, r => r.Thread == groupId);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => IntegrationTestHelpers.SayThreadAsync(bob.Services, groupId, "after leaving", bob.Caller, Ct));

        await using var checklist = await alice.Open<RoomChecklistApp>("collision-check", Ct);
        await checklist.Send(new AddChecklistItem("First"), Ct);
        await checklist.Send(new AddChecklistItem("Second"), Ct);
        await checklist.Send(new ToggleChecklistItem("i1", true), Ct);
        await checklist.Send(new ClearCompletedChecklistItems(), Ct);
        await checklist.Send(new AddChecklistItem("Third"), Ct);
        var checklistView = await alice.Get<IScreen>(new NeuronId(alice.Brain, "room.checklist", "collision-check")).Read();
        Assert.NotNull(checklistView);
        var raw = checklistView!.View.GetRawText();
        Assert.Contains("chk-i2", raw, StringComparison.Ordinal);
        Assert.Contains("chk-i3", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("chk-i1", raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NormalMessagesTriggerZeroAgentTurnsAndAtInoTriggersRoomScopedAgentWithSpeakerAttribution()
    {
        var recording = new RecordingChatClient("Room-only reply for Alice and Bob.");
        await using var os = await Journey.Start(
            NeuronRuntimeKind.TestOS,
            fakes => fakes.Llm(LlmScript.New()).Configure(services => services.AddSingleton<IChatClient>(recording)),
            Ct);
        var (alice, bob) = (os.Person("alice"), os.Person("bob"));
        await alice.BefriendAsync(bob, Ct);

        var roomId = await IntegrationTestHelpers.CreateSharedRoomAsync(alice.Services, alice.Brain, "Design Sync", ThreadKind.SharedRoom, "design-sync", caller: alice.Caller, ct: Ct);
        await IntegrationTestHelpers.ConfigureThreadAsync(alice.Services, roomId, ThreadTrustPosture.CrossBrainShared, ThreadKind.SharedRoom, "Design Sync", alice.Caller, Ct);
        await IntegrationTestHelpers.InviteMembersAsync(alice.Services, roomId, new AccountId(bob.Account), bob.Brain, Role.Editor, alice.Caller, Ct);

        _ = await IntegrationTestHelpers.SayThreadAsync(alice.Services, roomId, "Hey Bob, ready to review?", alice.Caller, Ct);
        _ = await IntegrationTestHelpers.SayThreadAsync(bob.Services, roomId, "Yep, let's go!", bob.Caller, Ct);
        await os.Idle();
        Assert.Equal(0, recording.CallCount);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => IntegrationTestHelpers.SayThreadAsync(alice.Services, roomId, new string('a', 32_001), alice.Caller, Ct));

        _ = await IntegrationTestHelpers.SayThreadAsync(bob.Services, roomId, "@Ino summarize our plan", bob.Caller, Ct);
        await AsyncWait.EventuallyAsync(
            async () => recording.CallCount == 1 && (await IntegrationTestHelpers.ReadThreadAsync(alice.Services, roomId, caller: alice.Caller, ct: Ct)).Entries.OfType<Said>().Count() == 4,
            timeout: TimeSpan.FromSeconds(10),
            beforeCheck: () => os.Elapse(TimeSpan.FromMilliseconds(250), Ct),
            ct: Ct);
        Assert.Equal(1, recording.CallCount);
        var lastRequest = Assert.Single(recording.Calls);
        Assert.Contains("@Ino · Room only", lastRequest.Instructions, StringComparison.Ordinal);
        Assert.Contains(lastRequest.Messages, m => m.AuthorName == alice.Account);
        Assert.Contains(lastRequest.Messages, m => m.AuthorName == bob.Account);

        var aliceView = await IntegrationTestHelpers.ReadThreadAsync(alice.Services, roomId, caller: alice.Caller, ct: Ct);
        var aliceMessages = aliceView.Entries.OfType<Said>().ToArray();
        Assert.Equal(4, aliceMessages.Length);
        Assert.Equal(SenderKind.Self, aliceMessages[0].Sender?.Kind);
        Assert.Equal(alice.Account, aliceMessages[0].Sender?.AccountId);
        Assert.Equal(SenderKind.Human, aliceMessages[1].Sender?.Kind);
        Assert.Equal(bob.Account, aliceMessages[1].Sender?.AccountId);
        Assert.Equal(SenderKind.Agent, aliceMessages[3].Sender?.Kind);
        Assert.Equal(SharedRoomAgentPolicy.DefaultRoomDisplayName, aliceMessages[3].Sender?.DisplayName);

        var bobView = await IntegrationTestHelpers.ReadThreadAsync(bob.Services, roomId, caller: bob.Caller, ct: Ct);
        var bobMessages = bobView.Entries.OfType<Said>().ToArray();
        Assert.Equal(SenderKind.Human, bobMessages[0].Sender?.Kind);
        Assert.Equal(SenderKind.Self, bobMessages[1].Sender?.Kind);
        Assert.Equal(SenderKind.Agent, bobMessages[3].Sender?.Kind);
    }

    [Theory, MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task RoomPinEnforcesShareableAndRoomActEnforcesEditorRoleWithCallerAttributionOnCheckBoxNeuron(NeuronRuntimeKind kind)
    {
        await using var os = await Journey.Start(kind, _ => { }, Ct);
        var (alice, bob, carol) = (os.Person("alice"), os.Person("bob"), os.Person("carol"));
        await alice.BefriendAsync(bob, Ct);
        await alice.BefriendAsync(carol, Ct);

        var roomId = ChatDefaults.ThreadId(alice.Brain, "conversations/checklist-room");
        await IntegrationTestHelpers.ConfigureThreadAsync(alice.Services, roomId, ThreadTrustPosture.CrossBrainShared, ThreadKind.SharedRoom, "Checklist Room", alice.Caller, Ct);
        await IntegrationTestHelpers.InviteMembersAsync(alice.Services, roomId, new AccountId(bob.Account), bob.Brain, Role.Editor, alice.Caller, Ct);
        await IntegrationTestHelpers.InviteMembersAsync(alice.Services, roomId, new AccountId(carol.Account), carol.Brain, Role.Viewer, alice.Caller, Ct);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => IntegrationTestHelpers.PinScreenAsync(alice.Services, roomId, "app.friends", "default", alice.Caller, Ct));

        const string checklistKey = "trip-checklist";
        await using var checklistSession = await alice.Open<RoomChecklistApp>(checklistKey, Ct);
        await IntegrationTestHelpers.PinScreenAsync(alice.Services, roomId, "room.checklist", checklistKey, alice.Caller, Ct);

        var hostAddCmd = new Command(".", "room-checklist.add", System.Text.Json.JsonSerializer.SerializeToElement(new { label = "Book flights" }));
        await IntegrationTestHelpers.ActScreenAsync(alice.Services, roomId, "room.checklist", checklistKey, hostAddCmd, alice.Caller, Ct);

        var addCmd = new Command(".", "room-checklist.add", System.Text.Json.JsonSerializer.SerializeToElement(new { label = "Reserve hotel" }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => IntegrationTestHelpers.ActScreenAsync(carol.Services, roomId, "room.checklist", checklistKey, addCmd, carol.Caller, Ct));

        var afterAdd = await IntegrationTestHelpers.ActScreenAsync(bob.Services, roomId, "room.checklist", checklistKey, addCmd, bob.Caller, Ct);
        Assert.Contains($"last updated by {bob.Account}", afterAdd.View.GetRawText(), StringComparison.Ordinal);

        var toggleHostCheckBox = new Command(
            ".",
            "room-checklist.toggle",
            System.Text.Json.JsonSerializer.SerializeToElement(new { itemId = "i1", @checked = true }));
        var afterCheck = await IntegrationTestHelpers.ActScreenAsync(alice.Services, roomId, "room.checklist", checklistKey, toggleHostCheckBox, alice.Caller, Ct);
        Assert.NotNull(afterCheck);
        await os.Idle();
        var latestView = await alice.Get<IScreen>(new NeuronId(alice.Brain, "room.checklist", checklistKey)).Read();
        Assert.NotNull(latestView);
        Assert.Contains("1/2 done", latestView!.View.GetRawText(), StringComparison.Ordinal);

        var toggleGuestCheckBox = new Command(
            ".",
            "room-checklist.toggle",
            System.Text.Json.JsonSerializer.SerializeToElement(new { itemId = "i2", @checked = true }));
        await IntegrationTestHelpers.ActScreenAsync(alice.Services, roomId, "room.checklist", checklistKey, toggleGuestCheckBox, alice.Caller, Ct);
        await os.Idle();
        var afterGuestToggle = await alice.Get<IScreen>(new NeuronId(alice.Brain, "room.checklist", checklistKey)).Read();
        Assert.NotNull(afterGuestToggle);
        Assert.Contains("2/2 done", afterGuestToggle!.View.GetRawText(), StringComparison.Ordinal);

        var clearCmd = new Command(".", "room-checklist.clear-completed");
        await IntegrationTestHelpers.ActScreenAsync(bob.Services, roomId, "room.checklist", checklistKey, clearCmd, bob.Caller, Ct);
        await os.Idle();
        var afterClear = await alice.Get<IScreen>(new NeuronId(alice.Brain, "room.checklist", checklistKey)).Read();
        Assert.NotNull(afterClear);
        Assert.Contains("0/0 done", afterClear!.View.GetRawText(), StringComparison.Ordinal);
    }
}
