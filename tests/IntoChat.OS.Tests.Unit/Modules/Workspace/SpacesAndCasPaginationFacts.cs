using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.State;
using DigitalBrain.Testing;
using IntoChat.OS.Apps;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Social;
using IntoChat.OS.Modules.Apps.Spaces;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.Workspace;

public sealed class SpacesAndCasPaginationFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static readonly BrainId PeerBrain = new("peer");
    private static readonly BrainId OutsiderBrain = new("outsider");
    private static readonly DateTimeOffset T0 = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void SpaceAggregate_BootstrapChannelsBackingKeysAndRoleHierarchyHold()
    {
        var state = SpaceAggregate.EnsureBootstrapped(
            new SpaceState(),
            spaceId: "core-team",
            hostBrainId: "owner",
            ownerAccount: "owner",
            ownerDisplayName: "Owner",
            now: T0);

        Assert.True(state.Bootstrapped);
        Assert.Equal(["cat-general", "cat-engineering", "cat-voice"], state.Categories.Select(static c => c.CategoryId).ToArray());
        Assert.Equal(6, state.Channels.Length);

        var general = Assert.Single(state.Channels, static c => c.ChannelId == "general");
        Assert.Equal((SpaceChannelKind.Text, "conversations/space-core-team-general"), (general.Kind, general.BackingNeuronKey));

        var feed = Assert.Single(state.Channels, static c => c.ChannelId == "announcements");
        Assert.Equal((SpaceChannelKind.Feed, "social.posts/space-core-team-announcements"), (feed.Kind, feed.BackingNeuronKey));

        var agentOps = Assert.Single(state.Channels, static c => c.ChannelId == "agent-ops");
        Assert.Equal((SpaceChannelKind.AgentOps, "conversations/space-core-team-agent-ops-ops"), (agentOps.Kind, agentOps.BackingNeuronKey));

        var vault = Assert.Single(state.Channels, static c => c.ChannelId == "media-vault");
        Assert.Equal((SpaceChannelKind.MediaVault, "conversations/space-core-team-media-vault-vault"), (vault.Kind, vault.BackingNeuronKey));

        var lounge = Assert.Single(state.Channels, static c => c.ChannelId == "pairing-lounge");
        Assert.Equal((SpaceChannelKind.VoiceStage, "calls/space-core-team-pairing-lounge"), (lounge.Kind, lounge.BackingNeuronKey));

        Assert.Contains(state.Members, static m => m.Account.Value == "owner" && m.Role == SpaceRole.Owner && !m.IsAgent);
        Assert.Contains(state.Members, static m => m.Account.Value == "agent:ino" && m.Role == SpaceRole.Builder && m.IsAgent);

        // Role hierarchy: Owner > Admin > Builder > Member > Guest
        var (withGuest, _) = SpaceAggregate.UpsertMember(state, new AccountId("guest-1"), "Guest One", SpaceRole.Guest, false, SpaceRole.Owner, T0);
        var (withAdmin, _) = SpaceAggregate.UpsertMember(withGuest, new AccountId("admin-1"), "Admin One", SpaceRole.Admin, false, SpaceRole.Owner, T0);

        SpaceAggregate.RequirePermission(withAdmin, "guest-1", isHostOwner: false, SpaceRole.Guest, "GetSnapshot");
        Assert.Throws<UnauthorizedAccessException>(() =>
            SpaceAggregate.RequirePermission(withAdmin, "guest-1", isHostOwner: false, SpaceRole.Builder, "CreateChannel"));
        Assert.Throws<UnauthorizedAccessException>(() =>
            SpaceAggregate.RequirePermission(withAdmin, "outsider", isHostOwner: false, SpaceRole.Guest, "GetSnapshot"));

        // Admin cannot grant Owner or demote the sole Owner
        Assert.Throws<UnauthorizedAccessException>(() =>
            SpaceAggregate.UpsertMember(withAdmin, new AccountId("peer-2"), "Peer", SpaceRole.Owner, false, SpaceRole.Admin, T0));
        Assert.Throws<InvalidOperationException>(() =>
            SpaceAggregate.RemoveMember(withAdmin, new AccountId("owner"), SpaceRole.Owner));
    }

    [Fact]
    public void SpaceInviteUri_GenerateParseVerifyExpiredTamperedAndOwnerGrantGuardHold()
    {
        var secret = new byte[32];
        for (var i = 0; i < secret.Length; i++) { secret[i] = (byte)(i + 1); }

        Assert.Throws<ArgumentException>(() =>
            SpaceInviteUri.Generate("core-eng", OwnerBrain.Value, SpaceRole.Builder, T0, TimeSpan.FromHours(4)));

        var uri = SpaceInviteUri.Generate("core-eng", OwnerBrain.Value, SpaceRole.Builder, T0, TimeSpan.FromHours(4), secret);
        Assert.StartsWith("intochat://space/v1?", uri, StringComparison.Ordinal);

        var parsed = SpaceInviteUri.Parse(uri);
        Assert.Equal(("core-eng", "owner", SpaceRole.Builder), (parsed.SpaceId, parsed.HostBrainId, parsed.GrantedRole));
        Assert.True(SpaceInviteUri.Verify(parsed, T0.AddHours(1), secret));
        Assert.False(SpaceInviteUri.Verify(parsed, T0.AddHours(1))); // Empty secret fails closed
        Assert.False(SpaceInviteUri.Verify(parsed, T0.AddHours(5), secret)); // Expired

        var tampered = parsed with { Token = parsed.Token[..^2] + "ff" };
        Assert.False(SpaceInviteUri.Verify(tampered, T0.AddMinutes(5), secret));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SpaceInviteUri.Generate("core-eng", OwnerBrain.Value, SpaceRole.Owner, T0, TimeSpan.FromHours(1), secret));
    }

    [Fact]
    public async Task SpaceNeuronAndDirectory_BootstrapChannelsFeedsRoleChecksInviteAndCrystallizeSkillWork()
    {
        var cas = new InMemoryBrainCasStore();
        await using var os = CreateSpacesTestOs(cas);

        string inviteUri;
        using (os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", OwnerBrain), Standing.Owner)))
        {
            var directory = os.Brain.Get<ISpaceDirectory>(ISpaceDirectory.DefaultKey);
            var initialList = await directory.ListSpaces(Ct);
            Assert.Contains(initialList, static s => s.SpaceId == ISpace.DefaultKey);

            var created = await directory.CreateSpace("Core Engineering", spaceId: "core-eng", icon: "rocket", accentHex: "#7C5CFF", ct: Ct);
            Assert.Equal(("core-eng", "Core Engineering", 6), (created.SpaceId, created.Title, created.Channels.Length));

            var space = os.Get<ISpace>(new NeuronId(OwnerBrain, ISpace.TypeName, "core-eng"));
            var designCat = await space.UpsertCategory("Design Systems", ct: Ct);
            var releaseFeed = await space.CreateChannel("release-notes", SpaceChannelKind.Feed, designCat.CategoryId, "Shipped updates", Ct);
            Assert.Equal("social.posts/space-core-eng-release-notes", releaseFeed.BackingNeuronKey);

            // Feed channel is backed directly by PostsNeuron (IPosts) with seeded welcome post + live publish/react/comment
            var posts = os.Get<IPosts>(new NeuronId(OwnerBrain, "social.posts", "space-core-eng-release-notes"));
            var seededFeed = await posts.Since(0, Ct);
            Assert.NotEmpty(seededFeed.Posts);

            var publishedId = await posts.Publish(new PostDraft("v1.0 Spaces shipped!", [], Title: "v1.0 Release"), Ct);
            await posts.React(publishedId, "🚀", Ct);
            await posts.Comment(publishedId, "Zero warnings!", Ct);
            var updatedFeed = await posts.Since(0, Ct);
            var releasePost = Assert.Single(updatedFeed.Posts, p => p.Id == publishedId);
            Assert.Single(releasePost.Reactions, static r => r.Kind == "🚀");
            Assert.Single(releasePost.Comments, static c => c.Text == "Zero warnings!");

            // Seed messages in #general conversation and crystallize into a CAS-stored .intochatskill bundle
            var generalConv = os.Get<IConversation>(new NeuronId(OwnerBrain, IConversation.Type, "space-core-eng-general"));
            await generalConv.Post("Step 1: Verify Merkle CAS log pages.", "step-1");
            await generalConv.Post("Step 2: Crystallize reusable workflow card.", "step-2");

            var skill = await space.CrystallizeThreadSkill("general", title: "CAS Pagination Playbook", summary: "Merkle CAS paging", ct: Ct);
            Assert.NotEmpty(skill.CasSha256);
            var storedBytes = await cas.GetContentAsync(OwnerBrain, skill.CasSha256, Ct);
            Assert.NotNull(storedBytes);
            Assert.Contains("CAS Pagination Playbook", System.Text.Encoding.UTF8.GetString(storedBytes!), StringComparison.Ordinal);

            // Verify crystallization posted an inline [intochatskill:...] card into #general
            var generalView = await generalConv.Read();
            var projected = ChatWorkspaceDomain.ProjectMessages(generalView, "owner");
            Assert.Contains(projected, m => m.Embeds is { Length: > 0 } e && e.Any(x => x.Kind == RichEmbedKind.SkillBundle && x.CasSha256 == skill.CasSha256));

            // Grant PeerBrain Guest role via UpsertMember (syncs kernel Offer) and generate invite URI
            await space.UpsertMember(new AccountId("peer"), "Peer Guest", SpaceRole.Guest, isAgent: false, Ct);
            inviteUri = await space.CreateInviteUri(SpaceRole.Guest, ttl: TimeSpan.FromHours(12), ct: Ct);
        }

        // Cross-brain Guest member can read GetSnapshot via offered SpaceNeuron, and redeem valid invite into their own SpaceDirectory,
        // while CreateChannel/ConfigureSpace mutations are blocked by the cross-brain wall & role gate!
        using (os.Edge.Enter(TestCallers.Stand(os.Edge.Person("peer", "peer", PeerBrain), Standing.Owner)))
        {
            var offeredSpace = os.Get<ISpace>(new NeuronId(OwnerBrain, ISpace.TypeName, "core-eng"));
            var guestSnap = await offeredSpace.GetSnapshot(Ct);
            Assert.Equal("Core Engineering", guestSnap.Title);

            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                offeredSpace.CreateChannel("forbidden", SpaceChannelKind.Text, ct: Ct));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                offeredSpace.ConfigureSpace("Hijacked", ct: Ct));

            // Peer redeems valid invite URI into their own SpaceDirectory
            var peerDir = os.ForBrain(PeerBrain).Get<ISpaceDirectory>(ISpaceDirectory.DefaultKey);
            var joined = await peerDir.JoinByInvite(inviteUri, "Peer Member", Ct);
            Assert.Equal("core-eng", joined.SpaceId);
            var peerListed = await peerDir.ListSpaces(Ct);
            Assert.Contains(peerListed, static s => s.SpaceId == "core-eng" && s.Title == "Core Engineering");
        }

        // Non-member outsider brain without offer/membership is strictly refused
        using (os.Edge.Enter(TestCallers.Stand(os.Edge.Person("outsider", "outsider", OutsiderBrain), Standing.Owner)))
        {
            var foreignSpace = os.Get<ISpace>(new NeuronId(OwnerBrain, ISpace.TypeName, "core-eng"));
            await Assert.ThrowsAnyAsync<Exception>(() => foreignSpace.GetSnapshot(Ct));
        }
    }

    [Fact]
    public async Task ConversationCasPageStore_SealsMerkleChainBeyond200HotWindowAndRehydratesTransparently()
    {
        var cas = new InMemoryBrainCasStore();
        await using var os = CreateSpacesTestOs(cas);

        using var owner = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", OwnerBrain), Standing.Owner));
        var convId = new NeuronId(OwnerBrain, IConversation.Type, IConversation.KeyOf(ConversationId.Parse("space-scale-channel")));
        var conv = os.Get<IConversation>(convId);

        // Post 315 entries -> exceeds 200 hot window twice, sealing two 100-entry Merkle-chained CAS pages (Page 0 & Page 1)
        // and keeping 115 entries hot in grain RAM!
        for (var i = 1; i <= 315; i++)
        {
            await conv.Post($"Channel message #{i:D3}", $"m-{i:D3}");
        }

        Assert.True(cas.BlobCount >= 2);

        // Full Read() transparently re-hydrates both archived CAS pages + hot tail in exact order
        var fullView = await conv.Read();
        var allSaid = fullView.Entries.OfType<Said>().ToArray();
        Assert.Equal(315, allSaid.Length);
        Assert.Equal("Channel message #001", allSaid[0].Text);
        Assert.Equal("Channel message #150", allSaid[149].Text);
        Assert.Equal("Channel message #315", allSaid[314].Text);

        // Verify direct Merkle chain integrity on ConversationCasPageStore
        var blobs = cas.AllPages();
        Assert.Contains(blobs, static p => p.PageIndex == 0 && p.PreviousPageSha256 is null && p.Entries.Length == 100);
        var page0Sha = cas.FindShaForPage(0);
        Assert.Contains(blobs, p => p.PageIndex == 1 && p.PreviousPageSha256 == page0Sha && p.Entries.Length == 100);

        // Incremental Read(sinceRevision) within hot window returns tail revisions cleanly
        var tailView = await conv.Read(sinceRevision: fullView.Revision - 5);
        Assert.Equal(5, tailView.Entries.Length);

        // Reacting to an archived entry (#005 in Page 0) mutates Page 0 and re-chains Page 1 cleanly!
        await conv.React(EntryIds.Post("m-005"), "🔥");
        var afterArchivedReact = await conv.Read();
        var msg5 = afterArchivedReact.Entries.OfType<Said>().Single(s => s.Id == EntryIds.Post("m-005"));
        Assert.Contains(msg5.Reactions ?? [], static r => r.Emoji == "🔥");
    }

    [Fact]
    public async Task SubThreadsMentionsEmbedsAndKnotGiMemoryReactionsWorkEndToEnd()
    {
        var cas = new InMemoryBrainCasStore();
        await using var os = CreateSpacesTestOs(cas);

        using var owner = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", OwnerBrain), Standing.Owner));
        var chat = os.Get<IChatWorkspace>(ChatWorkspaceDefaults.Id(OwnerBrain));
        var room = await chat.CreateRoom("Sub-thread & GI Lab", [], includeAssistant: true, ct: Ct);

        // 1. Mention & RichEmbed parser coverage
        var mentions = ChatMentionAndEmbedParser.ParseMentions("Hey @ino @here @builder and @alice check @ino!");
        Assert.True(mentions.MentionsIno);
        Assert.True(mentions.MentionsHere);
        Assert.Contains(SpaceRole.Builder, mentions.MentionedRoles);
        Assert.Contains("alice", mentions.UserOrAgentHandles);

        var (_, embeds) = ChatMentionAndEmbedParser.ExtractEmbeds(
            "Shipped [intochatskill:skill-1|abcdef123456|512|Build Guard|Automated CI check] [poll:Ship v1?|Yes;No] [ci-run:run-7|build-core|Passed]");
        Assert.NotNull(embeds);
        Assert.Equal(3, embeds!.Length);
        Assert.Contains(embeds, static e => e.Kind == RichEmbedKind.SkillBundle && e.CasSha256 == "abcdef123456");
        Assert.Contains(embeds, static e => e.Kind == RichEmbedKind.Poll && e.Title == "Ship v1?");
        Assert.Contains(embeds, static e => e.Kind == RichEmbedKind.CiRun && e.TargetId == "run-7");

        // 2. Multi-level sub-thread replies resolve ThreadRootEntryId & ThreadReplyCount
        await chat.SendMessage(room.Id, "Root architectural proposal", clientMessageId: "root-msg", ct: Ct);
        var page1 = await chat.GetThread(room.Id, ct: Ct);
        var rootEntryId = Assert.Single(page1.Messages, static m => m.Text == "Root architectural proposal").EntryId;

        await chat.SendMessage(room.Id, "First thread reply", clientMessageId: "reply-msg-1", replyToEntryId: rootEntryId, ct: Ct);
        var page2 = await chat.GetThread(room.Id, ct: Ct);
        var reply1EntryId = Assert.Single(page2.Messages, static m => m.Text == "First thread reply").EntryId;

        await chat.SendMessage(room.Id, "Nested reply inside thread", clientMessageId: "reply-msg-2", replyToEntryId: reply1EntryId, ct: Ct);

        var threadPage = await chat.GetThread(room.Id, ct: Ct);
        var rootDto = Assert.Single(threadPage.Messages, m => m.EntryId == rootEntryId);
        var reply1Dto = Assert.Single(threadPage.Messages, m => m.EntryId == reply1EntryId);
        var reply2Dto = Assert.Single(threadPage.Messages, static m => m.Text == "Nested reply inside thread");

        Assert.Equal(2, rootDto.ThreadReplyCount);
        Assert.Equal(rootEntryId, reply1Dto.ThreadRootEntryId);
        Assert.Equal(rootEntryId, reply2Dto.ThreadRootEntryId);

        // 3. Seed an assistant turn with a GiTurnReceipt and verify 👍, ❌, and 🧠 reactions wire to GiTurnReceipt + IBrainMemory
        var convEntry = await os.Brain.Get<IThreadDirectory>(IThreadDirectory.DefaultKey).Get(room.Id);
        var convId = ChatWorkspaceDomain.ResolveConversationNeuronId(OwnerBrain, room.Id, convEntry);
        var conv = os.Get<IConversation>(convId);
        var assistantEntry = await conv.PostReply("ino", "CAS pages seal 100-entry Merkle chunks into SHA-256 storage.", cards: null, ct: Ct);
        var replyEntryId = assistantEntry.Id.Value;
        var turnRunId = EntryIds.RunOf(assistantEntry.Id) ?? replyEntryId;

        await conv.AttachGiReceipt(
            turnRunId,
            new GiTurnReceipt
            {
                TurnId = turnRunId,
                UsedSystemOneFastPath = true,
                WokenZettelIds = ["zettel:cas-merkle"],
                Confidence = 0.92,
                TimestampUtc = T0,
            },
            Ct);

        // 👍 marks OutcomeStatus = ConfirmedPositive and observes +1.0f in IResonanceField
        await chat.ReactMessage(room.Id, replyEntryId, "👍", remove: false, ct: Ct);
        var afterThumbsUp = await conv.Read();
        var assistantSaid = afterThumbsUp.Entries.OfType<Said>().Single(s => s.Id.Value == replyEntryId);
        Assert.Equal("ConfirmedPositive", assistantSaid.GiReceipt?.OutcomeStatus);

        // ❌ marks OutcomeStatus = InhibitedNegative and emits -1.0f inhibition in IResonanceField
        await chat.ReactMessage(room.Id, replyEntryId, "❌", remove: false, ct: Ct);
        var afterInhibit = await conv.Read();
        assistantSaid = afterInhibit.Entries.OfType<Said>().Single(s => s.Id.Value == replyEntryId);
        Assert.Equal("InhibitedNegative", assistantSaid.GiReceipt?.OutcomeStatus);

        // 🧠 pins message insight into IBrainMemory
        await chat.ReactMessage(room.Id, replyEntryId, "🧠", remove: false, ct: Ct);
        var memory = os.Brain.Get<IBrainMemory>(IBrainMemory.DefaultKey);
        var hits = await memory.SearchMemory("Merkle chunks", ct: Ct);
        Assert.Contains(hits, static h => h.Snippet.Contains("Merkle chunks", StringComparison.OrdinalIgnoreCase)
            || h.Title.Contains("chat:", StringComparison.OrdinalIgnoreCase));
    }

    private static TestOS CreateSpacesTestOs(InMemoryBrainCasStore casStore)
    {
        var services = new ServiceCollection()
            .AddSingleton<ISecretRedactor, NoOpRedactor>()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton<IBrainCasStore>(casStore)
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

    private sealed class InMemoryBrainCasStore : IBrainCasStore
    {
        private readonly ConcurrentDictionary<string, byte[]> _blobs = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, byte[]> _shards = new(StringComparer.OrdinalIgnoreCase);

        public int BlobCount => _blobs.Count;

        public ValueTask<string> PutContentAsync(BrainId brain, ReadOnlyMemory<byte> content, CancellationToken ct = default)
        {
            var bytes = content.ToArray();
            var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            _blobs[$"{brain.Value}:{sha}"] = bytes;
            return ValueTask.FromResult(sha);
        }

        public ValueTask<byte[]?> GetContentAsync(BrainId brain, string sha256Hex, CancellationToken ct = default)
        {
            _blobs.TryGetValue($"{brain.Value}:{sha256Hex}", out var bytes);
            return ValueTask.FromResult(bytes);
        }

        public ValueTask<bool> HasShardAsync(string shardCid, CancellationToken ct = default) =>
            ValueTask.FromResult(_shards.ContainsKey(shardCid));

        public ValueTask PutShardAsync(string shardCid, ReadOnlyMemory<byte> sealedBytes, CancellationToken ct = default)
        {
            _shards[shardCid] = sealedBytes.ToArray();
            return ValueTask.CompletedTask;
        }

        public ValueTask<byte[]?> GetShardAsync(string shardCid, CancellationToken ct = default)
        {
            _shards.TryGetValue(shardCid, out var bytes);
            return ValueTask.FromResult(bytes);
        }

        public ConversationLogPage[] AllPages() =>
            _blobs.Values
                .Select(static b =>
                {
                    try { return JsonSerializer.Deserialize(b, ConversationJsonContext.Default.ConversationLogPage); }
                    catch (JsonException) { return null; }
                })
                .Where(static p => p is not null)
                .Select(static p => p!)
                .OrderBy(static p => p.PageIndex)
                .ToArray();

        public string? FindShaForPage(int pageIndex)
        {
            foreach (var (key, bytes) in _blobs)
            {
                try
                {
                    var p = JsonSerializer.Deserialize(bytes, ConversationJsonContext.Default.ConversationLogPage);
                    if (p?.PageIndex == pageIndex)
                    {
                        return key[(key.IndexOf(':', StringComparison.Ordinal) + 1)..];
                    }
                }
                catch (JsonException)
                {
                    // Non-page CAS blob (e.g. .intochatskill bundle).
                }
            }
            return null;
        }
    }
}
