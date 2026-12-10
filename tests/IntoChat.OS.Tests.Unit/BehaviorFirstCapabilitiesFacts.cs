using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents.Signals;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.Modules.Linear.Signals;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Microsoft.GitHub.Signals;
using IntoChat.OS.Modules.RelateDb;
using IntoChat.OS.Tests.Support.Fakes.GitHub;
using IntoChat.OS.Tests.Support.Fakes.Linear;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit;

public sealed class BehaviorFirstCapabilitiesFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task BrainHandleStreamsSignalsDeliveriesAndActivityTapEvents()
    {
        var tap = new RecordingActivityTap();
        await using var services = new ServiceCollection()
            .AddSingleton<IBrainActivityTap>(tap)
            .AddSingleton(TimeProvider.System)
            .AddSingleton(new InMemoryLinearBackend())
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<LinearTeamNeuron>();
        os.Register<LinearProjectNeuron>();
        os.Register<LinearIssueNeuron>();
        os.Register<FakeLinearCatalog>();
        os.Register<FakeLinearInbound>();
        os.Register<LinearCreatedProbeNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        await using var signalStream = os.Brain.On<LinearIssueCreated>(ct: Ct).GetAsyncEnumerator(Ct);
        var nextSignal = signalStream.MoveNextAsync().AsTask();

        await using var deliveryStream = os.Deliveries(Ct).GetAsyncEnumerator(Ct);
        var nextDelivery = deliveryStream.MoveNextAsync().AsTask();

        var team = os.Brain.Get<ILinearTeam>("ACME");
        var created = await team.CreateIssue("Ship unified brain handle", "Verify live signal streaming", ct: Ct);
        await os.Idle();

        Assert.Equal("ACME-1", created.Identifier);
        Assert.True(await nextSignal.WaitAsync(Ct));
        Assert.Equal("ACME-1", signalStream.Current.Signal.Identifier);

        Assert.True(await nextDelivery.WaitAsync(Ct));
        Assert.Equal("linear.issue.created", deliveryStream.Current.Signal);

        Assert.Contains(tap.Events, static e => e.Kind == BrainActivityKind.NeuronInvoke);
        Assert.Contains(tap.Events, static e => e.Kind == BrainActivityKind.SignalPublished && e.ContractOrSignal == "linear.issue.created");
        Assert.Contains(tap.Events, static e => e.Kind == BrainActivityKind.SignalDelivered && e.ContractOrSignal == "linear.issue.created");
    }

    [Fact]
    public async Task GitHubAggregateTwinsEmitSignalsDeduplicateWebhooksAndEnforcePersonOnlyMerge()
    {
        await using var services = new ServiceCollection()
            .AddSingleton(new InMemoryGitHubInboundState())
            .BuildServiceProvider();
        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<GitHubRepoNeuron>();
        os.Register<GitHubIssueNeuron>();
        os.Register<GitHubPullRequestNeuron>();
        os.Register<GitHubRepositoryIndex>();
        os.Register<FakeGitHubInbound>();

        using var streamCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await using var openedStream = os.Brain.On<GitHubIssueOpened>(ct: streamCts.Token).GetAsyncEnumerator(streamCts.Token);
        await using var commentedStream = os.Brain.On<GitHubIssueCommented>(ct: streamCts.Token).GetAsyncEnumerator(streamCts.Token);

        using (os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain)))
        {
            var repo = os.Brain.Get<IGitHubRepo>("intochat/os");
            var issueSummary = await repo.CreateIssue("Twin aggregate issue", "Created via repo twin", ["architecture"], ct: Ct);
            Assert.Equal(42, issueSummary.Number);

            var repoState = await repo.State(Ct);
            Assert.Contains(repoState.OpenIssues, static i => i.Number == 42 && i.Title == "Twin aggregate issue");

            Assert.True(await openedStream.MoveNextAsync().AsTask().WaitAsync(Ct));
            Assert.Equal(42, openedStream.Current.Signal.Number);

            var issue = os.Brain.Get<IGitHubIssue>("intochat/os#42");
            var comment = await issue.Comment("Looks clean.", Ct);
            Assert.Equal("Looks clean.", comment.Body);

            Assert.True(await commentedStream.MoveNextAsync().AsTask().WaitAsync(Ct));
            Assert.Equal(comment.Id, commentedStream.Current.Signal.CommentId);

            var prSummary = await repo.CreatePullRequest("Add behavior scripts", "feat/behaviors", "main", "Ready", draft: false, ct: Ct);
            Assert.Equal(7, prSummary.Number);
        }

        // Duplicate webhook eventId on IGitHubIssueSync is idempotently deduplicated via SeenEventIds.
        using (os.Edge.Enter(os.Edge.Module("github", OwnerBrain)))
        {
            var issueSync = os.Brain.Get<IGitHubIssueSync>("intochat/os#42");
            var inboundComment = new GitHubComment(9002, "octocat", "Webhook note", "Webhook note", "https://github.com/intochat/os/issues/42#issuecomment-9002", DateTimeOffset.UtcNow);
            var snapshot = await os.Brain.Get<IGitHubIssue>("intochat/os#42").State(Ct);

            await issueSync.ApplyInbound(snapshot, "delivery-dup-1", "commented", "octocat", inboundComment, null, null, Ct);
            Assert.True(await commentedStream.MoveNextAsync().AsTask().WaitAsync(Ct));
            Assert.Equal(9002, commentedStream.Current.Signal.CommentId);

            await issueSync.ApplyInbound(snapshot, "delivery-dup-1", "commented", "octocat", inboundComment, null, null, Ct);
            var duplicateNext = commentedStream.MoveNextAsync().AsTask();
            await os.Idle();
            Assert.False(duplicateNext.IsCompleted);
            await streamCts.CancelAsync();
            try { await duplicateNext; } catch (OperationCanceledException) { }
        }

        // IGitHubPullRequest.Merge carries [PersonOnly]: Actor.Agent is rejected, Actor.Person succeeds.
        using (os.Edge.Enter(os.Edge.Agent(new Actor.Person("owner", "owner"), OwnerBrain, "ino")))
        {
            var prAsAgent = os.Brain.Get<IGitHubPullRequest>("intochat/os#7");
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => prAsAgent.Merge(GitHubMergeMethod.Squash, "head-sha-7", Ct));
        }

        using (os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain)))
        {
            using var mergeCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            await using var personMergedStream = os.Brain.On<GitHubPrMerged>(ct: mergeCts.Token).GetAsyncEnumerator(mergeCts.Token);
            var prAsPerson = os.Brain.Get<IGitHubPullRequest>("intochat/os#7");
            await prAsPerson.Merge(GitHubMergeMethod.Squash, "head-sha-7", Ct);
            Assert.True(await personMergedStream.MoveNextAsync().AsTask().WaitAsync(Ct));
            Assert.Equal(7, personMergedStream.Current.Signal.Number);
        }
    }

    [Fact]
    public async Task LinearAggregateTwinsManageMilestonesTransitionsAndBlockingRelations()
    {
        await using var services = new ServiceCollection()
            .AddSingleton(new InMemoryLinearBackend())
            .BuildServiceProvider();
        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<LinearTeamNeuron>();
        os.Register<LinearProjectNeuron>();
        os.Register<LinearIssueNeuron>();
        os.Register<FakeLinearCatalog>();
        os.Register<FakeLinearInbound>();

        await using var transitionedStream = os.Brain.On<LinearIssueTransitioned>(ct: Ct).GetAsyncEnumerator(Ct);

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var project = os.Brain.Get<ILinearProject>("platform-core");
        var firstMilestone = await project.EnsureMilestone("Phase Alpha", "Initial twin cutover", Ct);
        var repeatMilestone = await project.EnsureMilestone("Phase Alpha", "Initial twin cutover", Ct);
        Assert.Equal(firstMilestone, repeatMilestone);
        Assert.Single((await project.State(Ct)).Milestones);

        var team = os.Brain.Get<ILinearTeam>("ACME");
        var firstIssue = await team.CreateIssue("Foundation contract", project: "platform-core", milestone: "Phase Alpha", ct: Ct);
        var secondIssue = await team.CreateIssue("Reactive router", project: "platform-core", milestone: "Phase Alpha", ct: Ct);
        Assert.Equal("ACME-1", firstIssue.Identifier);
        Assert.Equal("ACME-2", secondIssue.Identifier);

        var issue = os.Brain.Get<ILinearIssue>("ACME-2");
        await issue.UpdateSpec(title: "Reactive router behavior", addBlockedBy: ["ACME-1"], ct: Ct);
        await issue.Transition("In Progress", Ct);

        Assert.True(await transitionedStream.MoveNextAsync().AsTask().WaitAsync(Ct));
        Assert.Equal("ACME-2", transitionedStream.Current.Signal.Identifier);
        Assert.Equal("In Progress", transitionedStream.Current.Signal.ToStatus);

        var issueState = await issue.State(Ct);
        Assert.Equal("Reactive router behavior", issueState.Title);
        Assert.Equal("In Progress", issueState.Status);
        Assert.Contains("ACME-1", issueState.BlockedBy);
    }

    [Fact]
    public async Task ConversationTwinMemorySlotP2AndRelateGraphReadOnlyValidationEnforceContracts()
    {
        var services = new ServiceCollection()
            .AddSingleton<ISecretRedactor>(NoSecretsRedactor.Instance)
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton<IRelateGraphs>(new ThrowingRelateGraphs())
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register(typeof(ConversationNeuron).Assembly);
        os.Register<RelateGraphNeuron>();

        using var postedCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await using var postedStream = os.Brain.On<UserMessagePosted>(ct: postedCts.Token).GetAsyncEnumerator(postedCts.Token);

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var conv = os.Brain.Get<IConversation>("conversations/main");
        var firstPost = await conv.PostUserMessage("Check idempotency", clientMessageId: "client-msg-1", ct: Ct);
        var duplicatePost = await conv.PostUserMessage("Check idempotency", clientMessageId: "client-msg-1", ct: Ct);
        Assert.Equal(firstPost.Id, duplicatePost.Id);

        Assert.True(await postedStream.MoveNextAsync().AsTask().WaitAsync(Ct));
        Assert.Equal("Check idempotency", postedStream.Current.Signal.Text);
        var secondMove = postedStream.MoveNextAsync().AsTask();
        await os.Idle();
        Assert.False(secondMove.IsCompleted);
        await postedCts.CancelAsync();
        try { await secondMove; } catch (OperationCanceledException) { }

        var memory = os.Brain.Get<IMemory>();
        var rule = await memory.RememberRule("testing", "Always pass CancellationToken to async calls", scope: "owner");
        Assert.Equal(MemoryTrust.Owner, rule.Trust);

        var pack = await memory.RecallPack("unrelated topic", activeScope: "owner", limit: 5);
        Assert.Contains(pack.OwnerRules, static r => r.Body.Contains("Always pass CancellationToken", StringComparison.Ordinal));
        var recalled = await memory.Recall("CancellationToken async calls", limit: 5);
        Assert.Contains(recalled, static h => h.Text.Contains("Always pass CancellationToken", StringComparison.Ordinal));

        var graph = os.Brain.Get<IRelateGraph>();
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => graph.QueryRead("CREATE (n:Item {id: '1'}) RETURN n", ct: Ct));
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => graph.QueryRead("MERGE (n:Item {id: '1'}) RETURN n", ct: Ct));
    }

    [Fact]
    public async Task DefaultInoBehaviorScriptsAreEmbeddedAndDriveEndToEndRepliesRulesAndRouting()
    {
        var routerSource = InoBehaviorScripts.ReadSource(InoBehaviorScripts.RouterScript);
        var infraSource = InoBehaviorScripts.ReadSource(InoBehaviorScripts.InfraScript);

        Assert.Contains("Brain.On<UserMessagePosted>", routerSource, StringComparison.Ordinal);
        Assert.Contains("IAgentTurnEngine", routerSource, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(infraSource));

        var services = new ServiceCollection()
            .AddSingleton<ISecretRedactor>(NoSecretsRedactor.Instance)
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton<DigitalBrain.Scripting.ISimulatedScriptRunner>(new DigitalBrain.Runtime.Synapses.SimulationScriptRunner())
            .AddSingleton(new IntoChat.OS.Host.Conversations.ConversationDefaults("ino"))
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<ConversationNeuron>();
        os.Register<MemoryNeuron>();
        os.Register<MemoryConsolidationNeuron>();
        os.Register<AgentTurnEngineNeuron>();
        os.Register<DeterministicSystemOneNeuron>();
        os.Register<DeterministicLlmNeuron>();
        os.Register<BehaviorHostNeuron>();

        await using var replyPostedStream = os.Brain.On<AssistantReplyPosted>(ct: Ct).GetAsyncEnumerator(Ct);
        await using var routedStream = os.Brain.On<ExperienceRequestRouted>(ct: Ct).GetAsyncEnumerator(Ct);

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));
        await InoBehaviorScripts.EnsureDefaultBehaviorsMountedAsync(os.Brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey), Ct);

        var conv = os.Brain.Get<IConversation>("conversations/main");

        await using var episodeStream = os.Brain.On<TurnSettled>(ct: Ct).GetAsyncEnumerator(Ct);

        // 1. Direct message -> ino-router -> AgentTurnEngineNeuron -> AssistantReplyPosted -> MemoryConsolidationNeuron
        await conv.PostUserMessage("Hello Ino!", clientMessageId: "m-1", ct: Ct);
        await os.Idle();

        Assert.True(await replyPostedStream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5), Ct));
        Assert.Equal("Echo: Hello Ino!", replyPostedStream.Current.Signal.Text);
        Assert.True(await episodeStream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5), Ct));
        await os.Idle();

        var memorySnapshot = await os.Brain.Get<IMemory>("memory/bots/ino").Read();
        Assert.Contains(memorySnapshot.Episodes, static ep => ep.Summary.Contains("Echo: Hello Ino!", StringComparison.Ordinal));

        // 2. Explicit standing rule -> RememberRule + confirmation reply
        await conv.PostUserMessage("Remember rule: Keep answers concise", clientMessageId: "m-2", ct: Ct);
        await os.Idle();

        Assert.True(await replyPostedStream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5), Ct));
        Assert.Contains("Keep answers concise", replyPostedStream.Current.Signal.Text, StringComparison.Ordinal);
        var rules = await os.Brain.Get<IMemory>().ListRules(ct: Ct);
        Assert.Contains(rules, static r => r.Body.Contains("Keep answers concise", StringComparison.Ordinal));

        // 3. Experience route -> ExperienceRequestRouted signal
        await conv.PostUserMessage("/experience triage Inspect issue #42", clientMessageId: "m-3", ct: Ct);
        await os.Idle();

        Assert.True(await routedStream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5), Ct));
        Assert.Equal("triage", routedStream.Current.Signal.ExperienceId);
        Assert.Equal("Inspect issue #42", routedStream.Current.Signal.Text);
    }

    private sealed class RecordingActivityTap : IBrainActivityTap
    {
        public ConcurrentQueue<BrainActivityEvent> Events { get; } = new();
        public bool IsEnabled => true;
        public void Record(in BrainActivityEvent activity) => Events.Enqueue(activity);
    }

    [Neuron("test.linear-probe")]
    [Reacts(typeof(ILinearIssue), typeof(LinearIssueCreated))]
    private sealed class LinearCreatedProbeNeuron : Neuron
    {
        [On]
        public Task On(LinearIssueCreated _) => Task.CompletedTask;
    }

    [Neuron(IConnectionCatalog.TypeName)]
    private sealed class FakeLinearCatalog : Neuron, IConnectionCatalog
    {
        public Task Subscribed() => Task.CompletedTask;

        public Task<ConnectionCatalog> Read() => Task.FromResult(new ConnectionCatalog
        {
            Revision = 1,
            Rows = [new CatalogRow("owner/connection/linear/main", LinearModule.ManifestName, "main", ConnectionStatus.Connected, "Acme", DateTimeOffset.UtcNow)],
        });

        public Task<ConnectionsView> Project()
            => Task.FromResult(new ConnectionsView(
                [new ConnectionRow("owner/connection/linear/main", LinearModule.ManifestName, "main", "Linear", "Acme", ConnectionStatus.Connected, null, 0, ConnectionKind.Account, [], DateTimeOffset.UtcNow)],
                []));
    }

    private sealed class NoSecretsRedactor : ISecretRedactor
    {
        public static NoSecretsRedactor Instance { get; } = new();
        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken) => ValueTask.FromResult(text);
        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }

    private sealed class ThrowingRelateGraphs : IRelateGraphs
    {
        public IRelateGraphStore For(BrainId brain) => new StubRelateStore();

        private sealed class StubRelateStore : IRelateGraphStore
        {
            public bool IsAvailable => true;
            public string? UnavailableReason => null;
            public void Dispose() { }
            public Task<RelateQueryResult> QueryAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, CancellationToken ct = default)
                => Task.FromResult(new RelateQueryResult([], [], 0));
            public Task<RelateQueryResult> QueryBoundedAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters, RelateQueryBounds bounds, CancellationToken ct = default)
                => Task.FromResult(new RelateQueryResult([], [], 0));
            public Task<RelateQueryResult> UpsertNodeAsync(string label, string keyProperty, object keyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
                => throw new NotSupportedException();
            public Task<RelateQueryResult> UpsertRelationshipAsync(string fromLabel, string fromKeyProperty, object fromKeyValue, string relationshipType, string toLabel, string toKeyProperty, object toKeyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
                => throw new NotSupportedException();
            public Task<RelateGraphSnapshot> SnapshotAsync(int maxNodes = 250, int maxRelationships = 500, CancellationToken ct = default)
                => throw new NotSupportedException();
        }
    }

    [Neuron("ai.systemone")]
    private sealed class DeterministicSystemOneNeuron : Neuron, IntoChat.OS.Modules.AI.SystemOne.ISystemOne
    {
        public Task<IntoChat.OS.Modules.AI.SystemOne.SystemOneResult> Ask(
            IntoChat.OS.Modules.AI.SystemOne.SystemOneRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new IntoChat.OS.Modules.AI.SystemOne.SystemOneResult(
                "deterministic",
                new Dictionary<string, IntoChat.OS.Modules.AI.SystemOne.SystemOneAnswer>(StringComparer.Ordinal),
                0,
                0));

        public Task<IntoChat.OS.Modules.AI.SystemOne.ConversationRouteDecision> RouteConversationAsync(
            IntoChat.OS.Modules.AI.SystemOne.ConversationRouteRequest request,
            CancellationToken ct = default)
        {
            var isRule = request.UserMessage.StartsWith("Remember rule:", StringComparison.OrdinalIgnoreCase);
            return Task.FromResult(isRule
                ? new IntoChat.OS.Modules.AI.SystemOne.ConversationRouteDecision("StandingOwnerRule")
                : new IntoChat.OS.Modules.AI.SystemOne.ConversationRouteDecision("DirectInoTurn", TargetAgent: "ino"));
        }
    }

    [Neuron("ai.llm"), StatelessNeuron]
    private sealed class DeterministicLlmNeuron : Neuron, ILLM
    {
        public Task<ModelDescriptor> Describe(ModelSelection? selection = null)
            => throw new NotSupportedException();

        public Task<InferenceResult> Generate(InferenceRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public IAsyncEnumerable<InferenceUpdate> GenerateStreaming(InferenceRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<string> Ask(string prompt, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
            => Task.FromResult($"Echo: {prompt}");

        public async IAsyncEnumerable<string> StreamAsync(
            string prompt,
            string? systemPrompt = null,
            ModelSelection? model = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return "Echo: ";
            await Task.Yield();
            yield return prompt;
        }

        public IAsyncEnumerable<string> StreamTurn(
            string prompt,
            string? systemPrompt = null,
            string[]? toolContracts = null,
            string? conversationKey = null,
            ModelSelection? model = null,
            bool includeOpenAppOperations = false,
            CancellationToken cancellationToken = default)
            => StreamAsync(prompt, systemPrompt, model, cancellationToken);

        public Task<string> ClassifyJson(string prompt, string jsonSchema, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
        {
            if (jsonSchema.Contains("intent", StringComparison.OrdinalIgnoreCase))
            {
                if (prompt.StartsWith("Remember rule:", StringComparison.OrdinalIgnoreCase))
                {
                    var rule = prompt["Remember rule:".Length..].Trim();
                    return Task.FromResult(System.Text.Json.JsonSerializer.Serialize(new { intent = "rule", ruleText = rule, experienceId = "" }));
                }

                return Task.FromResult("""{"intent":"reply","ruleText":"","experienceId":""}""");
            }

            return Task.FromResult("""{"subject":"","fact":""}""");
        }
    }
}
