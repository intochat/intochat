using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.AgentApp;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.AI;

// Recall in three rungs: Search (snippets) → Expand (the whole item and its links) → ReadTranscript (the exact turn).
public sealed class MemoryRecallLadderFacts
{
    private static readonly BrainId Brain = new("owner");
    private static readonly BrainId Friend = new("friend-brain");

    private sealed class NoOpSecretRedactor : ISecretRedactor
    {
        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken) => ValueTask.FromResult(text);
        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }

    private sealed class NoOpAiCredentials : IAiCredentials
    {
        public Task<IntegrationSnapshot> StatusOf(string integrationId, CancellationToken cancellationToken = default)
            => Task.FromResult(new IntegrationSnapshot { IntegrationId = integrationId, Status = IntegrationStatus.Unconfigured });
        public Task<long> GenerationOf(string integrationId, CancellationToken cancellationToken = default) => Task.FromResult(0L);
        public Task<ReleasedIntegration> MaterializeAsync(string integrationId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string> ReleaseSecretAsync(string integrationId, string field, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string?> BrainKey(string brainId, AiProvider provider, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }

    private sealed class EchoChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Noted the ladder.")));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, "Noted the ladder.");
            await Task.CompletedTask;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private static TestOS Os()
    {
        var sc = new ServiceCollection()
            .AddSingleton<ISecretRedactor>(new NoOpSecretRedactor())
            .AddSingleton<IAiCredentials>(new NoOpAiCredentials())
            .AddSingleton(new NeuronSurface())
            .AddSingleton<IChatClient>(new EchoChatClient())
            .AddSingleton<ModelCatalog>()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System);
        sc.AddOptions<AIOptions>();
        var services = sc.BuildServiceProvider();
        return TestOS.Local(options => options.Services = services).Register(typeof(ConversationNeuron).Assembly);
    }

    private static IMemory Memory(TestOS os, string scope, BrainId? brain = null) => os.Get<IMemory>(new NeuronId(brain ?? Brain, "ai.memory", scope));

    [Fact]
    public void RankingFavoursOwnerAuthorityAndRecentItemsWithAFloor()
    {
        var now = DateTimeOffset.Parse("2026-11-28T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(1.0, MemoryNeuron.Ranked(1.0, owner: false, now, now), 6);
        Assert.Equal(1.2, MemoryNeuron.Ranked(1.0, owner: true, now, now), 6);
        Assert.Equal(0.675, MemoryNeuron.Ranked(1.0, owner: false, now - MemoryNeuron.RecencyHalfLife, now), 6);
        Assert.InRange(MemoryNeuron.Ranked(1.0, owner: false, now.AddYears(-5), now), 0.35, 0.351);
    }

    [Fact]
    public async Task RepeatedFactsAndEpisodesConsolidateIntoOneContentAddressedItem()
    {
        await using var os = Os();
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", Brain));
        var memory = Memory(os, "memory/bots/alpha");
        var first = await memory.CaptureEpisode("agent-alpha", "User: ship it | Reply: shipped");
        var again = await memory.CaptureEpisode("agent-alpha", "User: ship it | Reply: shipped");
        var fact = await memory.RememberFact("deploy", "Deploys go out on Tuesdays.");
        var sameFact = await memory.RememberFact("Deploy", "deploys go out on tuesdays.");

        Assert.Equal(first.Id, again.Id);
        Assert.Equal(fact.Id, sameFact.Id);
        var snapshot = await memory.Read();
        Assert.Single(snapshot.Episodes);
        Assert.Single(snapshot.Facts);
    }

    [Fact]
    public async Task SearchThenExpandReturnsTheWholeItemAndWhatIsLinkedToIt()
    {
        await using var os = Os();
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", Brain));
        var memory = Memory(os, "memory");
        await memory.RememberPreference("repo:os", "branch-policy", "Pull requests target master and never push to it directly. " + new string('x', 400));
        await memory.RememberPreference("repo:os", "ci-policy", "CI must be green before merge.");
        await memory.LinkEntities("branch-policy", "relates_to", "ci-policy");

        var hits = await memory.Search("pull requests target master");
        var hit = Assert.Single(hits, static h => h.Snippet.Contains("branch-policy", StringComparison.Ordinal));
        Assert.True(hit.Snippet.Length <= 241, "Rung 1 returns a snippet, not the item.");

        var expanded = await memory.Expand(hit.Ref);
        Assert.Contains(new string('x', 400), expanded.Text, StringComparison.Ordinal);
        Assert.Contains(expanded.Neighbors, static n => n.Snippet.Contains("ci-policy", StringComparison.Ordinal));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => memory.Expand("memory#missing"));
    }

    [Fact]
    public async Task ReadTranscriptReturnsTheExactTurnOnlyToScopesThatBelongToTheThread()
    {
        await using var os = Os();
        var room = new NeuronId(Brain, IConversation.Type, "conversations/squad-ladder");
        var alpha = AgentAppPolicy.Definition(
            new AppManifest("Alpha", "Alpha bot", [], [], [], Agent: new AppAgent("ALPHA_BOT", Handle: "@alpha", MemoryScope: MemoryScope.IsolatedBotScope)),
            null,
            "alpha",
            Brain.Value) with { Contracts = [], ToolSources = null };

        string runId;
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", Brain)))
        {
            var conversation = os.Get<IConversation>(room);
            await conversation.Configure(ThreadTrustPosture.OwnerTrusted, ThreadKind.Squad, "Ladder", leadAgentId: "agent-alpha");
            await conversation.Seat("agent-alpha", alpha);
            await conversation.Say("Remember the LADDER_TOKEN for later.");
            await os.Idle();
            var view = await conversation.Read();
            runId = EntryIds.RunOf(view.Entries.OfType<Said>().First(static s => s.Text.Contains("LADDER_TOKEN", StringComparison.Ordinal)).Id)!;

            var transcript = await Memory(os, "memory/bots/alpha").ReadTranscript("squad-ladder", runId);
            Assert.Equal("squad-ladder", transcript.ConversationId);
            Assert.Contains(transcript.Entries, static e => e.Text.Contains("LADDER_TOKEN", StringComparison.Ordinal));
            Assert.Contains(transcript.Entries, static e => e.Text.Contains("Noted the ladder.", StringComparison.Ordinal) && e.Speaker == "agent-alpha");
            Assert.False(transcript.Truncated);

            Assert.NotEmpty((await Memory(os, "memory/squads/squad-ladder").ReadTranscript("squad-ladder", runId)).Entries);
            Assert.NotEmpty((await Memory(os, "memory").ReadTranscript("squad-ladder", runId)).Entries);

            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Memory(os, "memory/bots/beta").ReadTranscript("squad-ladder", runId));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Memory(os, "memory/squads/other-room").ReadTranscript("squad-ladder", runId));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Memory(os, "memory/apps/weather").ReadTranscript("squad-ladder", runId));
            await Assert.ThrowsAsync<KeyNotFoundException>(() => Memory(os, "memory").ReadTranscript("squad-ladder", "no-such-turn"));
            await Assert.ThrowsAsync<ArgumentException>(() => Memory(os, "memory").ReadTranscript("../squad-ladder", runId));

            // Post-turn consolidation ran off the reply path: the episode is in the agent's own scope and the room's, never the baseline.
            Assert.Contains((await Memory(os, "memory/bots/alpha").Read()).Episodes, static e => e.Summary.Contains("LADDER_TOKEN", StringComparison.Ordinal));
            Assert.Contains((await Memory(os, "memory/squads/squad-ladder").Read()).Episodes, static e => e.Summary.Contains("LADDER_TOKEN", StringComparison.Ordinal));
            Assert.Empty((await Memory(os, "memory").Read()).Episodes);
        }

        using (os.Edge.Enter(os.Edge.Person("friend", "friend", Friend)))
        {
            await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(() => Memory(os, "memory").ReadTranscript("squad-ladder", runId));
        }
    }

    [Fact]
    public async Task ReadTranscriptRefusesACrossBrainSharedThread()
    {
        await using var os = Os();
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", Brain));
        var room = os.Get<IConversation>(new NeuronId(Brain, IConversation.Type, "conversations/room-shared"));
        await room.Configure(ThreadTrustPosture.CrossBrainShared, ThreadKind.SharedRoom, "Friends");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Memory(os, "memory").ReadTranscript("room-shared", "any-turn"));
    }
}
