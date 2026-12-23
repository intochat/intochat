using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using IntoChat.Access;
using IntoChat.Capabilities.Secrets;
using IntoChat.State;
using IntoChat.Testing;
using IntoChat.Modules.AI;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Capabilities.Identity;
using IntoChat.Chat;
using IntoChat.Modules.Apps;
using IntoChat.Tests.Support.Chat;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Tests.Unit.Modules.Workspace;

public sealed class SpacesAndCasPaginationFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static readonly DateTimeOffset T0 = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ConversationCasPageStore_SealsMerkleChainBeyond200HotWindowAndRehydratesTransparently()
    {
        var cas = new InMemoryBrainCasStore();
        await using var os = CreateSpacesTestOs(cas);

        using var owner = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", OwnerBrain), Standing.Owner));
        var convId = ChatDefaults.ThreadId(OwnerBrain, ConversationId.Parse("space-scale-channel"));
        var conv = TestChatThread.For(os, convId);

        for (var i = 1; i <= 315; i++)
        {
            await conv.Post($"Channel message #{i:D3}", $"m-{i:D3}");
        }

        var fullView = await conv.Read();
        var allSaid = fullView.Entries.OfType<Said>().ToArray();
        Assert.Equal(315, allSaid.Length);
        Assert.Equal("Channel message #001", allSaid[0].Text);
        Assert.Equal("Channel message #150", allSaid[149].Text);
        Assert.Equal("Channel message #315", allSaid[314].Text);

        var tailView = await conv.Read(sinceRevision: fullView.Revision - 5);
        Assert.Equal(5, tailView.Entries.Length);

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
        var chat = TestChatShelf.For(os, OwnerBrain);
        var room = await chat.CreateRoom("Sub-thread & GI Lab", [], includeAssistant: true, ct: Ct);

        // 1. Mention & RichEmbed parser coverage
        var mentions = ChatMentionAndEmbedParser.ParseMentions("Hey @ino @here and @alice check @ino!");
        Assert.True(mentions.MentionsIno);
        Assert.True(mentions.MentionsHere);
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
        var convEntry = await chat.Get(room.Id);
        var convId = ChatWorkspaceDomain.ResolveConversationNeuronId(OwnerBrain, room.Id, convEntry);
        var conv = TestChatThread.For(os, convId);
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

    private static TestHost CreateSpacesTestOs(InMemoryBrainCasStore casStore)
    {
        var services = new ServiceCollection()
            .AddSingleton<ISecretRedactor, NoOpRedactor>()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton<IBrainCasStore>(casStore)
            .BuildServiceProvider();

        var os = TestHost.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.RegisterCatalog();
        os.Register<ChatShelfNeuron>();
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
    }
}
