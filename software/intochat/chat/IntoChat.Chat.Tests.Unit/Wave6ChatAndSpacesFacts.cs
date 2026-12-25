using DigitalBrain;
using IntoChat.Chat;
using IntoChat.Chat.Contracts;
using IntoChat.Neurons;
using IntoChat.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.Chat.Tests.Unit;

public sealed class Wave6ChatAndSpacesFacts
{
    [Fact]
    public async Task AllFiveChatModesCreateAndConfigureCleanly()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await SoftwareTestHarness<ChatSoftware>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: "alice",
            ct: ct);

        var shelf = harness.Brain.Get<IChatShelf>(new NeuronId(harness.Brain.Id, IChatShelf.TypeName, IChatShelf.DefaultKey));

        // 1. Main / DirectAssistant (@Ino)
        var initialShelf = await shelf.ReadShelfAsync(ct: ct);
        Assert.Contains(
            initialShelf.Pinned.Concat(initialShelf.Today),
            t => t.IsMain && t.Kind == ThreadKind.DirectAssistant);

        // 2. Session (DirectAssistant)
        var session = await shelf.CreateSessionAsync("Architecture Review", ct);
        Assert.Equal(ThreadKind.DirectAssistant, session.Kind);
        Assert.Equal(ThreadTrustPosture.OwnerTrusted, session.TrustPosture);

        // 3. Direct Person (DM)
        var dm = await shelf.CreateDmAsync("bob", ct);
        Assert.Equal(ThreadKind.DirectPerson, dm.Kind);
        Assert.Equal(ThreadTrustPosture.CrossBrainShared, dm.TrustPosture);

        // 4. Shared Room with Assistant
        var roomWithIno = await shelf.CreateRoomAsync("Design Sync", ["bob"], includeAssistant: true, ct: ct);
        Assert.Equal(ThreadKind.SharedRoom, roomWithIno.Kind);
        Assert.True(roomWithIno.IncludeIno);

        // 5. Shared Room without Assistant + ConfigureThread posture/kind
        var roomNoIno = await shelf.CreateRoomAsync("Humans Only", ["bob"], includeAssistant: false, ct: ct);
        Assert.Equal(ThreadKind.SharedRoom, roomNoIno.Kind);
        Assert.False(roomNoIno.IncludeIno);

        var configured = await shelf.ConfigureThreadAsync(
            roomNoIno.Id,
            (int)ThreadTrustPosture.CrossBrainShared,
            (int)ThreadKind.SharedRoom,
            title: "Humans Only v2",
            ct: ct);
        Assert.Equal("Humans Only v2", configured.Title);
        Assert.Equal(ThreadTrustPosture.CrossBrainShared, configured.TrustPosture);
    }

    [Fact]
    public async Task ReadChatShelfSignalProducesChatShelfSnapshot()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await SoftwareTestHarness<ChatSoftware>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: "alice",
            ct: ct);

        var services = new ServiceCollection();
        ChatSoftware.ConfigureServices(services, new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();
        var responder = Assert.Single(provider.GetServices<IBrainSignalResponder>(), r => r.CanHandle(new ReadChatShelf()));

        var response = await responder.HandleAsync(harness.Brain.Id, harness.Brain, new ReadChatShelf(), ct);
        var snapshot = Assert.IsType<ChatShelfSnapshot>(response);
        Assert.NotNull(snapshot.Shelf);
        Assert.NotEmpty(snapshot.Shelf.Pinned.Concat(snapshot.Shelf.Today));
    }

    [Fact]
    public async Task SharedRoomAgentPolicyIsolatesRoomsWithoutAssistant()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await SoftwareTestHarness<ChatSoftware>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: "alice",
            ct: ct);

        var shelf = harness.Brain.Get<IChatShelf>(new NeuronId(harness.Brain.Id, IChatShelf.TypeName, IChatShelf.DefaultKey));
        var humansRoom = await shelf.CreateRoomAsync("Private Sync", ["bob"], includeAssistant: false, ct: ct);

        await shelf.SendMessageAsync(humansRoom.Id, "No agent should reply here", ct);
        Assert.Empty(harness.EmittedSignals<AgentTurnRequested>());

        var dm = await shelf.CreateDmAsync("bob", ct);
        await shelf.SendMessageAsync(dm.Id, "Hey Bob", ct);
        Assert.Empty(harness.EmittedSignals<AgentTurnRequested>());

        var session = await shelf.CreateSessionAsync("Solo with Ino", ct);
        await shelf.SendMessageAsync(session.Id, "Summarize this", ct);
        var turn = Assert.Single(harness.EmittedSignals<AgentTurnRequested>());
        Assert.Equal("Summarize this", turn.UserMessage);
    }

    [Fact]
    public async Task SpacesDirectorySpaceAndSocialPostsWorkEndToEnd()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await SoftwareTestHarness<ChatSoftware>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: "alice",
            ct: ct);

        var dir = harness.Brain.Get<ISpacesDirectory>(
            new NeuronId(harness.Brain.Id, ISpacesDirectory.TypeName, ISpacesDirectory.DefaultKey));

        var created = await dir.CreateSpace("IntoChat Builders", icon: "rocket", accentHex: "#00AA88", ct: ct);
        Assert.Equal("IntoChat Builders", created.Title);
        Assert.Equal("rocket", created.Icon);
        Assert.NotNull(created.Channels);
        Assert.Equal(2, created.Channels.Length);

        var listed = await dir.ListSpaces(ct);
        Assert.Single(listed, s => s.SpaceId == created.SpaceId && s.Title == "IntoChat Builders");

        var space = harness.Brain.Get<ISpace>(new NeuronId(harness.Brain.Id, ISpace.TypeName, created.SpaceId));
        var opsChannel = await space.CreateChannel("agent-ops", kind: 3, topic: "Automation alerts", ct: ct);
        Assert.Equal("agent-ops", opsChannel.Name);
        Assert.Equal(3, opsChannel.Kind);

        var inviteUri = await space.CreateInviteUri(role: 2, ct: ct);
        Assert.StartsWith("intochat://space/", inviteUri, StringComparison.Ordinal);

        var joined = await dir.JoinByInvite(inviteUri, displayName: "Alice Display", ct: ct);
        Assert.Equal(created.SpaceId, joined.SpaceId);

        var skill = await space.CrystallizeThreadSkill(opsChannel.ChannelId, "Deploy Checklist", "Automated steps", ct: ct);
        Assert.StartsWith("skill-", skill.SkillId, StringComparison.Ordinal);
        Assert.Equal(64, skill.CasSha256.Length);
        Assert.True(skill.SizeBytes > 0);

        Assert.NotEmpty(harness.EmittedSignals<SpaceChangedSignal>());
    }
}
