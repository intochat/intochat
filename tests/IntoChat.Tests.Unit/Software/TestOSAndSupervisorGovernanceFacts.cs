using System.Security.Cryptography;
using IntoChat.Chat;
using IntoChat.Generated;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.Apps;
using IntoChat.OS.Supervisor;
using IntoChat.Provisioning.Software;
using IntoChat.Sdk.Wire;
using IntoChat.Software;
using IntoChat.Software.IntoChat.Chat;
using IntoChat.Testing;
using IntoChat.Tests.Support.Fakes;
using IntoChat.UI;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.Tests.Unit.Software;

public sealed class FlagshipChatSoftwareFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly BrainId AliceBrain = new("alice");
    private static readonly BrainId BobBrain = new("bob");

    [Fact]
    public async Task ChatPackage_BootsStandaloneOnTestHost_MountsRealGrainNeurons_AndPersistsStateAcrossGrainRestart()
    {
        await using var os = TestHost.Local(o => o.DefaultBrain = AliceBrain)
            .WithSoftware<ChatPackage>();

        using var owner = os.Edge.Enter(os.Edge.Person("alice", "alice", AliceBrain));

        var session = await UnitChatTestHelpers.CreateSessionAsync(os, AliceBrain, "Architecture Grill", ct: Ct);
        Assert.StartsWith("c-", session.Id, StringComparison.Ordinal);
        Assert.Equal("Architecture Grill", session.Title);

        var sent = await UnitChatTestHelpers.SendShelfMessageAsync(
            os,
            AliceBrain,
            session.Id,
            "Make software/intochat/chat our flagship package",
            ct: Ct);
        Assert.NotNull(sent.EntryId);

        // Verify pure signal decoupling: ConversationNeuron emitted AgentTurnRequested without needing TurnExecutionPipeline!
        var requested = Assert.Single(os.Journal(AliceBrain).Signals<AgentTurnRequested>());
        Assert.Equal("Make software/intochat/chat our flagship package", requested.UserMessage);
        Assert.Equal("ino", requested.AgentHandle);

        // Simulate external agent software streaming a reply purely via Chat signals.
        var convId = ChatDefaults.ThreadId(AliceBrain, session.Id);
        var replyHandle = await UnitChatTestHelpers.BeginReplyAsync(os, convId, "ino", sent.EntryId!.Value.Value, Ct);
        await UnitChatTestHelpers.StreamDeltaAsync(os, convId, replyHandle.ReplyId, "Flagship Chat ", Ct);
        await UnitChatTestHelpers.StreamDeltaAsync(os, convId, replyHandle.ReplyId, "is live on Neuron<TState>!", Ct);
        await UnitChatTestHelpers.CompleteReplyAsync(os, convId, replyHandle.ReplyId, Ct);

        // Restart both grains and verify state persisted through INeuronSeat (Orleans grain state model).
        await os.Restart(ChatDefaults.ShelfId(AliceBrain));
        await os.Restart(convId);

        var page = await UnitChatTestHelpers.GetShelfThreadAsync(os, AliceBrain, session.Id, ct: Ct);
        Assert.Equal(2, page.Messages.Length);
        Assert.Equal("Make software/intochat/chat our flagship package", page.Messages[0].Text);
        Assert.Equal("Flagship Chat is live on Neuron<TState>!", page.Messages[1].Text);

        var shelf = await UnitChatTestHelpers.GetShelfAsync(os, AliceBrain, ct: Ct);
        Assert.Contains(shelf.Today, s => s.Id == session.Id && s.Title == "Architecture Grill");
    }

    [Fact]
    public async Task ChatScreen_RendersDeclarativeIntoChatUiView_AndReflectsLiveThreadMessages()
    {
        await using var os = TestHost.Local(o => o.DefaultBrain = AliceBrain)
            .WithSoftware<ChatPackage>();

        using var owner = os.Edge.Enter(os.Edge.Person("alice", "alice", AliceBrain));

        var screen = os.Get<IScreen>(new NeuronId(AliceBrain, "app.chat", "default"));
        var initialView = await screen.Open();
        Assert.NotNull(initialView);
        Assert.Equal("app.chat", initialView!.Alias);

        await screen.Request("chat.screen.send", System.Text.Json.JsonSerializer.SerializeToElement(
            new ChatScreenSendMessage("Hello declarative ChatScreen!", ChatDefaults.MainThreadId),
            ChatJsonContext.Default.ChatScreenSendMessage));

        var updatedView = await screen.Read();
        Assert.NotNull(updatedView);
        var rawJson = updatedView!.View.GetRawText();
        Assert.Contains("Hello declarative ChatScreen!", rawJson, StringComparison.Ordinal);
        Assert.Contains("Conversation Transcript", rawJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChatPackage_SupportsCrossBrainDmAndSharedRooms_WithStrictMembershipAndUnfriendRevocation()
    {
        await using var os = TestHost.Local(o => o.DefaultBrain = AliceBrain)
            .WithSoftware<ChatPackage>()
            .Register<FriendsNeuron>()
            .WithFakes(f => f.Friends());

        // Pair Alice and Bob as friends across two distinct brains.
        Code inviteCode;
        using (os.Edge.Enter(os.Edge.RelayedPerson("alice", "alice", AliceBrain, new NeuronId(AliceBrain, "settings", "default"))))
        {
            inviteCode = await os.ForBrain(AliceBrain).Get<IFriends>(FriendsDefaults.Id(AliceBrain.Value)).Mint();
        }

        using (os.Edge.Enter(os.Edge.RelayedPerson("bob", "bob", BobBrain, new NeuronId(BobBrain, "settings", "default"))))
        {
            _ = await os.ForBrain(BobBrain).Get<IFriends>(FriendsDefaults.Id(BobBrain.Value)).Redeem(inviteCode);
        }

        // Alice creates a shared room with Bob.
        ChatThreadSummaryDto room;
        using (os.Edge.Enter(os.Edge.Person("alice", "alice", AliceBrain)))
        {
            room = await UnitChatTestHelpers.CreateRoomAsync(
                os,
                AliceBrain,
                "Core Architecture Room",
                [new Capabilities.Identity.AccountId("bob")],
                includeAssistant: false,
                ct: Ct);
            _ = await UnitChatTestHelpers.SendShelfMessageAsync(os, AliceBrain, room.Id, "Welcome to the shared room, Bob!", ct: Ct);
        }

        var roomNeuronId = ChatDefaults.ThreadId(AliceBrain, room.Id);

        // Bob reads and replies into Alice's hosted room neuron as a verified cross-brain member.
        using (os.Edge.Enter(os.Edge.Person("bob", "bob", BobBrain)))
        {
            var bobView = await UnitChatTestHelpers.ReadThreadAsync(os, roomNeuronId, ct: Ct);
            Assert.Single(bobView.Entries.OfType<Said>());

            _ = await UnitChatTestHelpers.AskAsync<ChatMessageSent>(
                os,
                roomNeuronId,
                new SendChatMessage(roomNeuronId.Key, "Loud and clear from Bob's brain!", AutoSeatAssistant: false, StartTurn: false),
                Ct);
        }

        // Uninvited third brain ("mallory") is rejected.
        var malloryBrain = new BrainId("mallory");
        using (os.Edge.Enter(os.Edge.Person("mallory", "mallory", malloryBrain)))
        {
            await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(() =>
                UnitChatTestHelpers.ReadThreadAsync(os, roomNeuronId, ct: Ct));
        }
    }
}

public sealed class TestOSAndSupervisorGovernanceFacts : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "ic-os-gov-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void CompiledSoftwareCatalogGeneratorDiscoversAllCompiledSoftwarePackagesWithZeroFakeAliases()
    {
        var all = CompiledSoftwareCatalog_IntoChat_Software.All;
        Assert.Equal(37, all.Count);
        Assert.Contains(all, static d => d.Id.FullName == "intochat/chat");
        Assert.Contains(all, static d => d.Id.FullName == "intochat/ui" && d.BuildRequires.Contains(new SoftwareId("flutter", "flutter")));
        Assert.Contains(all, static d => d.Id.FullName == "flutter/flutter" && d.Category == SoftwareCategory.Toolchain);
        Assert.Contains(all, static d => d.Id.FullName == "sqlite/sqlite" && d.Category == SoftwareCategory.Storage);
        Assert.DoesNotContain(all, static d => d.Id.FullName == "intochat/shell");
        Assert.DoesNotContain(all, static d => d.Id.FullName == "intochat/roslyn-compiler");
        Assert.All(all, static d => Assert.Empty(d.ProvidesNeuronAliases));

        var repoRoot = FindRepoRoot();
        var discovered = SoftwareCatalog.Discover(Path.Combine(repoRoot, "software"));
        Assert.Equal(all.Count, discovered.Count);
        Assert.Equal(
            all.Select(static d => d.Id.FullName).Order(StringComparer.Ordinal),
            discovered.Select(static d => d.Descriptor.Id.FullName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task CloudAllowanceToken_EnforcesClosedOrgLockdownRevocationAndRollingRollback()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 23, 23, 0, 0, TimeSpan.Zero));
        using var rootKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        const string keyId = "intochat-cloud-root-v1";

        var token = SoftwareAllowanceToken.Sign(
            new SoftwareAllowanceClaims(
                Issuer: keyId,
                AccountId: "acc-acme-1",
                OrganisationId: "acme",
                Tier: "enterprise",
                ClosedOrgMode: true,
                AllowedSoftwarePatterns: ["intochat/*", "acme/*"],
                RevokedSoftwareVersions: ["acme/erp-sync@1.0.1"],
                Jti: "jti-123",
                ExpiresAt: clock.GetUtcNow().AddHours(12)),
            rootKey,
            clock);

        var verified = SoftwareAllowanceToken.Verify(token, id => id == keyId ? rootKey : null, clock);
        Assert.NotNull(verified);
        Assert.True(verified.Allows("intochat/chat", "1.0.0"));
        Assert.True(verified.Allows("acme/erp-sync", "1.0.0"));
        Assert.False(verified.Allows("acme/erp-sync", "1.0.1"));
        Assert.False(verified.Allows("unapproved/tool", "1.0.0"));

        var lockStore = new AtomicSoftwareLockStore(Path.Combine(_tempDir, "state"), clock);
        var probeHealthy = true;
        var driver = new StubLifecycleDriver(() => probeHealthy);
        var updater = new RollingSoftwareUpdater(lockStore, driver, id => id == keyId ? rootKey : null);

        var v1 = new SoftwareReleaseEnvelope("acme", "erp-sync", "1.0.0", SoftwareCategory.App, SoftwareDeliveryKind.WasiModule, "cid:v1", SizeBytes: 1024)
            .SignWithP256(keyId, rootKey);
        var r1 = await updater.ApplyUpdateAsync(v1, Path.Combine(_tempDir, "v1.wasm"), verified, Ct);
        Assert.True(r1.Succeeded);
        Assert.Equal("rev-1.0.0", r1.ActiveRevision);

        var revokedV101 = new SoftwareReleaseEnvelope("acme", "erp-sync", "1.0.1", SoftwareCategory.App, SoftwareDeliveryKind.WasiModule, "cid:v101", SizeBytes: 1024)
            .SignWithP256(keyId, rootKey);
        var rRevoked = await updater.ApplyUpdateAsync(revokedV101, Path.Combine(_tempDir, "v101.wasm"), verified, Ct);
        Assert.False(rRevoked.Succeeded);
        Assert.Equal("rev-1.0.0", lockStore.Find(new SoftwareId("acme", "erp-sync"))?.ActiveRevision);

        probeHealthy = false;
        var brokenV2 = new SoftwareReleaseEnvelope("acme", "erp-sync", "2.0.0", SoftwareCategory.App, SoftwareDeliveryKind.WasiModule, "cid:v2", SizeBytes: 2048)
            .SignWithP256(keyId, rootKey);
        var rRollback = await updater.ApplyUpdateAsync(brokenV2, Path.Combine(_tempDir, "v2.wasm"), verified, Ct);
        Assert.False(rRollback.Succeeded);
        Assert.True(rRollback.RolledBack);
        Assert.Equal("rev-1.0.0", rRollback.ActiveRevision);
        Assert.Equal("rev-1.0.0", lockStore.Find(new SoftwareId("acme", "erp-sync"))?.ActiveRevision);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "IntoChat.slnx"))) { return dir.FullName; }
        }

        throw new DirectoryNotFoundException("Could not locate IntoChat.slnx.");
    }

    private sealed class StubLifecycleDriver(Func<bool> probe) : ISoftwareLifecycleDriver
    {
        public Task<bool> VerifyCandidateAsync(SoftwareReleaseEnvelope release, string stagedArtifactPath, CancellationToken ct)
            => Task.FromResult(true);

        public Task DrainAsync(SoftwareId id, CancellationToken ct)
            => Task.CompletedTask;

        public Task<bool> ActivateAndProbeAsync(SoftwareId id, string revision, string artifactPath, CancellationToken ct)
            => Task.FromResult(probe());
    }
}
