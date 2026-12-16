using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Graph;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.OS.Apps;
using IntoChat.OS.Apps.Codebase;
using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Kernel.Mcp;
using IntoChat.OS.Kernel.Mcp.Tools;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Entities;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.AI.Tests;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Edge;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.Modules.Workspace.Session;
using IntoChat.OS.Tests.Support;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;

namespace IntoChat.OS.Tests.Unit.Resonance;

/// <summary>
/// Milestone M5 + Self-Hosting Wave 2/3 verification for <see cref="ResonanceContextProvider"/>,
/// data-driven <see cref="CompiledDecisionHeadDto.OwnerSkillId"/> routing, <see cref="GiTurnReceipt"/>
/// propagation, <see cref="ICodebaseSession.BuildAtlas"/>, and closed-loop +1.0/-1.0 outcomes
/// unified onto a single <see cref="GiKernelFixture"/> instead of 8 duplicated TestOS registrations.
/// </summary>
public sealed class ResonanceContextProviderLifecycleFacts
{
    private static readonly BrainId OwnerBrain = new("owner-m5-gi");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TwoPhaseLifecycle_WithCodebaseGuardian_RoutesDataDriven_EmitsGiTurnReceipt_AndBuildsAtlas()
    {
        using var repo = new TempCodebaseRepo();
        repo.Write("src/IntoChat.OS.Core/Contexts/AI/SampleNeuron.cs", "public sealed class SampleNeuron { }");
        repo.Write("tests/IntoChat.OS.Tests.Unit/SampleNeuronFacts.cs", "public sealed class SampleNeuronFacts { }");

        var scriptedClient = new ScriptableM5ChatClient("Approved single-writer grain design.");
        await using var fx = GiKernelFixture.Boot(scriptedClient);

        var masterReport = await fx.MasterSkillAsync(CodebaseGuardianSkill.Bundle, Ct);
        Assert.True(masterReport.Succeeded, masterReport.Error);

        var codebase = fx.Os.Brain.Get<ICodebaseSession>(ICodebaseSession.Key(OwnerBrain));
        _ = await codebase.Open(repo.Path, "Intochat.OS.slnx", Ct);

        // Verify Codebase Architecture Atlas indexes Tier 0 (Contexts/Tests), Tier 1, and Tier 2 files + coupled tests
        var atlas = await codebase.BuildAtlas(cancellationToken: Ct);
        Assert.Equal(2, atlas.TotalFiles);
        Assert.Equal(1, atlas.TestFiles);
        Assert.Contains(atlas.Nodes, static n => n.Tier == 0 && n.Id == "ctx:AI");
        Assert.Contains(atlas.Nodes, static n => n.Tier == 2 && n.Label == "SampleNeuron.cs" && n.RelatedTests.Length == 1);

        var conv = await fx.SeatInoAsync("conversations/main");
        const string prompt = "Orleans Neuron<TState> with [GenerateSerializer] concrete T[] arrays and ConfigureAwait(true) DB0050";
        var posted = await conv.PostUserMessage(prompt, clientMessageId: "m5-s2-1", ct: Ct);

        var engine = fx.Os.Brain.Get<IAgentTurnEngine>();
        var turnOutcome = await engine.ExecuteTurnAsync(
            new AgentTurnRequest("ino", $"{OwnerBrain.Value}/conversations/main", prompt, posted.Id.Value),
            Ct);
        Assert.True(turnOutcome.Succeeded, turnOutcome.Error);

        var convView = await conv.Read();
        var assistantSaid = Assert.Single(convView.Entries.OfType<Said>(), static s => s.By is not Participant.Human);
        var receipt = assistantSaid.GiReceipt;
        Assert.NotNull(receipt);
        Assert.False(receipt!.UsedSystemOneFastPath);
        Assert.Equal("system-2-assisted", receipt.ExecutionPath);
        Assert.Equal("VennCompiled", receipt.DecisionGateMode);
        Assert.Equal("intochat/codebase-guardian", receipt.ActiveVennHeadId);
        Assert.Equal("use-orleans-grain-single-writer", receipt.SelectedRoute);
        Assert.Contains("intochat/codebase-guardian", receipt.ActiveSkillIds, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("Pending", receipt.OutcomeStatus);

        var projected = ChatWorkspaceDomain.ProjectMessages(convView);
        var projectedAssistant = Assert.Single(projected, static m => string.Equals(m.AuthorId, "ino", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(receipt.TurnId, projectedAssistant.GiReceipt?.TurnId);

        var sessionInfo = await codebase.State(Ct);
        Assert.Contains(sessionInfo.RecentGiReceipts, r => string.Equals(r.TurnId, receipt.TurnId, StringComparison.Ordinal));

        // Post-recompile verification: personal head recompiles and wins over static overlay via OwnerSkillId
        const string recompilePrompt = "PR diff: empty catch (Exception) { } swallow hides failure in custom analyzer";
        var gate = fx.Os.Brain.Get<IDecisionGate>(IDecisionGate.DefaultKey);
        _ = await gate.RecordOutcomeWithReceiptAsync(new DecisionOutcome("intochat/codebase-guardian", recompilePrompt, "reject-swallow-catch", -1.0), Ct);
        _ = await gate.RecordOutcomeWithReceiptAsync(new DecisionOutcome("intochat/codebase-guardian", recompilePrompt, "approve-clean-ddd-csharp", 1.0), Ct);
        var recompileRes = await gate.RecordOutcomeWithReceiptAsync(new DecisionOutcome("intochat/codebase-guardian", recompilePrompt, "approve-clean-ddd-csharp", 1.0), Ct);
        Assert.True(recompileRes.TriggeredRecompile);
        Assert.Equal(1, recompileRes.AutoCompileVersion);

        var posted2 = await conv.PostUserMessage(recompilePrompt, clientMessageId: "m5-s2-2", ct: Ct);
        var outcome2 = await engine.ExecuteTurnAsync(
            new AgentTurnRequest("ino", $"{OwnerBrain.Value}/conversations/main", recompilePrompt, posted2.Id.Value),
            Ct);
        Assert.True(outcome2.Succeeded, outcome2.Error);

        var convView2 = await conv.Read();
        var receipt2 = convView2.Entries.OfType<Said>().Last(static s => s.By is not Participant.Human).GiReceipt;
        Assert.NotNull(receipt2);
        Assert.Equal("VennCompiled", receipt2!.DecisionGateMode);
        Assert.Equal("intochat/codebase-guardian", receipt2.ActiveVennHeadId);
        Assert.Equal(1, receipt2.AutoCompileVersion);
        Assert.Equal("approve-clean-ddd-csharp", receipt2.SelectedRoute);
    }

    [Fact]
    public async Task SystemOneFastPath_CompletesProvideAndInvokedCore_WithZeroLlmCalls()
    {
        var switchableLlm = new ScriptableM5ChatClient("Teacher turn completed.");
        await using var fx = GiKernelFixture.Boot(switchableLlm);
        var conv = await fx.SeatInoAsync("conversations/fastpath");
        var engine = fx.Os.Brain.Get<IAgentTurnEngine>();

        var teacherTurns = new[]
        {
            ("Please create task release-1.0 tagged ops right now", "release-1.0", "ops"),
            ("Can you add task hotfix-auth tagged security right now", "hotfix-auth", "security"),
            ("Open task main-v2 tagged release right now", "main-v2", "release"),
        };

        for (var i = 0; i < teacherTurns.Length; i++)
        {
            var (prompt, title, tag) = teacherTurns[i];
            switchableLlm.EnqueueToolTurn("tasks_create", title, tag, $"Created task {title} [{tag}].");
            var msg = await conv.PostUserMessage(prompt, clientMessageId: $"teach-{i}", ct: Ct);
            Assert.True((await engine.ExecuteTurnAsync(new AgentTurnRequest("ino", $"{OwnerBrain.Value}/conversations/fastpath", prompt, msg.Id.Value), Ct)).Succeeded);
        }

        switchableLlm.EnqueueDirectReply("Architecture sync is every Wednesday at 10:00.");
        var foil = await conv.PostUserMessage("When is the weekly architecture sync?", clientMessageId: "teach-foil", ct: Ct);
        Assert.True((await engine.ExecuteTurnAsync(new AgentTurnRequest("ino", $"{OwnerBrain.Value}/conversations/fastpath", "When is the weekly architecture sync?", foil.Id.Value), Ct)).Succeeded);

        var resonance = fx.Os.Brain.Get<IResonanceField>(IResonanceField.DefaultKey);
        var sleep = await resonance.Consolidate(minClusterEpisodes: 2, Ct);
        Assert.True(sleep.PromotedRuleCount >= 1);

        switchableLlm.UnplugLlmCompletely();
        var callsBefore = switchableLlm.TotalCalls;

        const string unseenPrompt = "Please create task deploy-m5 tagged verified right now";
        var fastPosted = await conv.PostUserMessage(unseenPrompt, clientMessageId: "fast-unplugged", ct: Ct);
        var fastOutcome = await engine.ExecuteTurnAsync(
            new AgentTurnRequest("ino", $"{OwnerBrain.Value}/conversations/fastpath", unseenPrompt, fastPosted.Id.Value),
            Ct);
        Assert.True(fastOutcome.Succeeded, fastOutcome.Error);
        Assert.Equal(callsBefore, switchableLlm.TotalCalls);

        var view = await conv.Read();
        var receipt = view.Entries.OfType<Said>().Last(static s => s.By is not Participant.Human).GiReceipt;
        Assert.NotNull(receipt);
        Assert.True(receipt!.UsedSystemOneFastPath);
        Assert.Equal("system-1-fast-path", receipt.ExecutionPath);
        Assert.True(receipt.EstimatedTokensOffloaded >= 650);
    }

    [Fact]
    public async Task TestOsLlmFallback_AttachesResonanceContextProvider_AndEmitsGiReceipt()
    {
        await using var fx = GiKernelFixture.Boot(chatClient: null, registerFakeLlmNeuron: true);
        var conv = fx.Os.Brain.Get<IConversation>("conversations/fallback");
        var posted = await conv.PostUserMessage("Summarize the current brain topology", clientMessageId: "m5-fb-1", ct: Ct);

        var outcome = await fx.Os.Brain.Get<IAgentTurnEngine>().ExecuteTurnAsync(
            new AgentTurnRequest("ino", $"{OwnerBrain.Value}/conversations/fallback", "Summarize the current brain topology", posted.Id.Value),
            Ct);
        Assert.True(outcome.Succeeded, outcome.Error);

        var view = await conv.Read();
        var assistantSaid = Assert.Single(view.Entries.OfType<Said>(), static s => s.By is not Participant.Human);
        Assert.NotNull(assistantSaid.GiReceipt);
        Assert.Equal("system-2-assisted", assistantSaid.GiReceipt!.ExecutionPath);
        Assert.Equal("Pending", assistantSaid.GiReceipt.OutcomeStatus);
    }

    [Fact]
    public async Task ClosedLoopFeedback_AllThreeTriggers_RecordDecisionGateAndResonance_AndAutoRecompile()
    {
        using var repo = new TempCodebaseRepo();
        repo.Write("src/AppNeuron.cs", "public sealed class AppNeuron { }");

        await using var fx = GiKernelFixture.Boot(chatClient: null, includeUiControls: true);
        Assert.True((await fx.MasterSkillAsync(CodebaseGuardianSkill.Bundle, Ct)).Succeeded);

        var gate = fx.Os.Brain.Get<IDecisionGate>(IDecisionGate.DefaultKey);
        var resonance = fx.Os.Brain.Get<IResonanceField>(IResonanceField.DefaultKey);
        var codebase = fx.Os.Brain.Get<ICodebaseSession>(ICodebaseSession.Key(OwnerBrain));
        _ = await codebase.Open(repo.Path, "Intochat.OS.slnx", Ct);

        var sampleReceipt = new GiTurnReceipt
        {
            TurnId = "turn-codebase-1",
            TimestampUtc = TimeProvider.System.GetUtcNow(),
            ExecutionPath = "system-2-assisted",
            DecisionGateMode = "VennCompiled",
            ActiveVennHeadId = "intochat/codebase-guardian",
            SelectedRoute = "use-orleans-grain-single-writer",
            Confidence = 0.92,
            GateLatencyMs = 0.42,
            WokenZettelCount = 1,
            WokenZettelIds = ["z1"],
            StoredEntityIds = ["ep-1"],
            ActiveSkillIds = ["intochat/codebase-guardian"],
            OutcomeStatus = "Pending",
        };
        _ = await codebase.AttachGiReceipt(sampleReceipt, Ct);

        await using var codebaseUi = await AppSession.OpenAsync<CodebaseSessionScreen>(fx.Os, brain: OwnerBrain, ct: Ct);
        await codebaseUi.Send(new CodebaseGiFeedback(
            TurnId: "turn-codebase-1",
            Domain: CodebaseGuardianSkill.ReviewDomain,
            ContextText: "PR diff: clean Orleans Neuron<TState> with T[] arrays",
            Action: "approve-clean-ddd-csharp",
            Score: 1.0), Ct);
        await fx.Os.Idle();

        var afterFeedbackSession = await codebase.State(Ct);
        Assert.Equal("Positive", Assert.Single(afterFeedbackSession.RecentGiReceipts, static r => r.TurnId == "turn-codebase-1").OutcomeStatus);

        var gym = fx.Os.Brain.Get<ITrainingGym>(ITrainingGym.DefaultKey);
        var scorecard = await gym.RunEpoch(
            epoch: 1,
            [new CurriculumEpisode("gym-ep-1", CodebaseGuardianSkill.ReviewDomain, CurriculumSplit.Train, "PR diff: empty catch (Exception) { } swallow hides failure", "{\"ExpectedAction\":\"reject-swallow-catch\"}")],
            Ct);
        Assert.Equal(1, scorecard.Epoch);

        await gym.RecordVerdict(new EpisodeVerdict("gym-ep-fail", CurriculumSplit.Selection, false, 500, 12.0, false, false, false, "DB0050"), Ct);

        var (gymTools, codebaseTools) = fx.CreateMcpTools();
        _ = await gymTools.RecordTurnOutcome("intochat/codebase-guardian", "Orleans Neuron<TState>", "use-orleans-grain-single-writer", 1.0, "mcp-1", Ct);
        _ = await codebaseTools.RecordOutcome("intochat/codebase-guardian", "PR diff: empty catch swallow", "reject-swallow-catch", 1.0, "mcp-2", Ct);
        var thirdMcp = await gymTools.RecordDecisionFeedback("intochat/codebase-guardian", "PR diff: PublishAot reflection", "reject-aot-reflection-hazard", -1.0, "mcp-3", Ct);
        var thirdParsed = JsonSerializer.Deserialize(ExtractMcpJson(thirdMcp), KernelMcpJsonContext.Default.DecisionOutcomeResult);
        Assert.NotNull(thirdParsed);
        Assert.True(thirdParsed!.TriggeredRecompile);

        var gateHeads = await gate.ReadHeadsAsync(Ct);
        Assert.Contains(gateHeads, static h => string.Equals(h.OwnerSkillId, "intochat/codebase-guardian", StringComparison.OrdinalIgnoreCase));
        Assert.True((await resonance.Snapshot(Ct)).NodeCount > 0);
    }

    [Fact]
    public async Task InvokedCoreAsync_OnInnerLlmException_AndTurnCancellation_RecordsNegativeReceipt()
    {
        await using var fx = GiKernelFixture.Boot(chatClient: null);
        Assert.True((await fx.MasterSkillAsync(CodebaseGuardianSkill.Bundle, Ct)).Succeeded);

        // 1. Upstream LLM exception
        var provider1 = fx.CreateProvider("reply-fail-llm", "conversations/fail-llm", "Review diff: empty catch (Exception) { } swallow hides failure");
        var failingAgent = new Microsoft.Agents.AI.ChatClientAgent(
            new FailingM5ChatClient(new InvalidOperationException("Simulated LLM upstream 500")),
            new Microsoft.Agents.AI.ChatClientAgentOptions { Name = "ino", UseProvidedChatClientAsIs = true, AIContextProviders = [provider1] });
        var session1 = await failingAgent.CreateSessionAsync(Ct);
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (var _ in failingAgent.RunStreamingAsync([new ChatMessage(ChatRole.User, "Review diff: empty catch (Exception) { } swallow hides failure")], session1, cancellationToken: Ct)) { }
        });
        Assert.Equal("Negative", provider1.CurrentReceipt?.OutcomeStatus);

        // 2. Mid-turn cancellation
        using var turnCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var provider2 = fx.CreateProvider("reply-cancel-llm", "conversations/cancel-llm", "Review diff: empty catch (Exception) { } swallow hides failure");
        var cancelAgent = new Microsoft.Agents.AI.ChatClientAgent(
            new FailingM5ChatClient(onCall: turnCts.Cancel, new OperationCanceledException("Turn cancelled")),
            new Microsoft.Agents.AI.ChatClientAgentOptions { Name = "ino", UseProvidedChatClientAsIs = true, AIContextProviders = [provider2] });
        var session2 = await cancelAgent.CreateSessionAsync(Ct);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in cancelAgent.RunStreamingAsync([new ChatMessage(ChatRole.User, "Review diff: empty catch (Exception) { } swallow hides failure")], session2, cancellationToken: turnCts.Token)) { }
        });
        Assert.Equal("Negative", provider2.CurrentReceipt?.OutcomeStatus);
    }

    [Fact]
    public async Task ResonanceContextProvider_MultiTurnReuse_AndFailingFastPathTool_IsolateStateProperly()
    {
        var switchableLlm = new ScriptableM5ChatClient("System-2 answer.");
        await using var fx = GiKernelFixture.Boot(switchableLlm, includeFailingProbe: true);
        var resonance = fx.Os.Brain.Get<IResonanceField>(IResonanceField.DefaultKey);

        for (var i = 0; i < 3; i++)
        {
            await resonance.RecordEpisode(
                $"ep-s1-{i}",
                $"Please create task task-{i} tagged tag-{i} right now",
                $"Created task task-{i} [tag-{i}].",
                [new ResonanceEpisodeToolCall("tasks_create", $$"""{"title":"task-{{i}}","tag":"tag-{{i}}"}""", """{"ok":true}""")],
                "chat",
                "conversations/reuse",
                Ct);
        }
        Assert.True((await resonance.Consolidate(minClusterEpisodes: 2, Ct)).PromotedRuleCount >= 1);

        var sharedProvider = fx.CreateProvider("reply-reuse", "conversations/reuse", string.Empty);
        using var fastPathClient1 = new SystemOneFastPathChatClient(switchableLlm, sharedProvider, fx.Services, fx.Os.Edge, fx.Os.Edge.Current, "conversations/reuse", "reply-reuse", seated: null);
        var agent1 = new Microsoft.Agents.AI.ChatClientAgent(fastPathClient1, new Microsoft.Agents.AI.ChatClientAgentOptions { Name = "ino", UseProvidedChatClientAsIs = true, AIContextProviders = [sharedProvider] });
        var session = await agent1.CreateSessionAsync(Ct);

        switchableLlm.UnplugLlmCompletely();
        await foreach (var _ in agent1.RunStreamingAsync([new ChatMessage(ChatRole.User, "Please create task alpha-9 tagged ops right now")], session, cancellationToken: Ct)) { }
        Assert.True(sharedProvider.CurrentReceipt?.UsedSystemOneFastPath);

        var turn2Client = new ScriptableM5ChatClient("Fresh System-2 answer for turn 2.");
        using var fastPathClient2 = new SystemOneFastPathChatClient(turn2Client, sharedProvider, fx.Services, fx.Os.Edge, fx.Os.Edge.Current, "conversations/reuse", "reply-reuse-2", seated: null);
        var agent2 = new Microsoft.Agents.AI.ChatClientAgent(fastPathClient2, new Microsoft.Agents.AI.ChatClientAgentOptions { Name = "ino", UseProvidedChatClientAsIs = true, AIContextProviders = [sharedProvider] });
        await foreach (var _ in agent2.RunStreamingAsync([new ChatMessage(ChatRole.User, "What is the weather on Mars today?")], session, cancellationToken: Ct)) { }

        Assert.False(sharedProvider.CurrentReceipt?.UsedSystemOneFastPath);
        Assert.Equal("Abstain", sharedProvider.CurrentReceipt?.DecisionGateMode);
    }

    private static string ExtractMcpJson(CallToolResult result)
        => Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

    /// <summary>Single reusable GI kernel composition fixture replacing duplicated TestOS.Local setup blocks.</summary>
    private sealed class GiKernelFixture : IAsyncDisposable
    {
        private readonly IDisposable _callerScope;

        private GiKernelFixture(TestOS os, IServiceProvider services, Caller owner, IDisposable callerScope)
        {
            Os = os;
            Services = services;
            Owner = owner;
            _callerScope = callerScope;
        }

        public TestOS Os { get; }
        public IServiceProvider Services { get; }
        public Caller Owner { get; }

        public static GiKernelFixture Boot(
            IChatClient? chatClient,
            bool registerFakeLlmNeuron = false,
            bool includeUiControls = false,
            bool includeFailingProbe = false)
        {
            TestOS? osRef = null;
            var assemblies = includeFailingProbe
                ? new[] { typeof(IConversation).Assembly, typeof(ITasks).Assembly, typeof(IFailingProbeContract).Assembly }
                : [typeof(IConversation).Assembly, typeof(ITasks).Assembly];
            var compiled = new CompiledTypes(assemblies);
            var observer = new StubBrainObserver(compiled.Entries);

            var sc = new ServiceCollection()
                .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
                .AddSingleton(TimeProvider.System)
                .AddSingleton<ICapabilityCas, MemoryCapabilityCas>()
                .AddSingleton<ICapabilitySatisfaction>(new AlwaysSatisfiedCapabilities())
                .AddSingleton(new FeatureCatalog([typeof(AppsModule).Assembly]))
                .AddSingleton<IAiCredentials>(new FixedAiCredentials())
                .AddSingleton<ModelCatalog>()
                .AddSingleton<NeuronSurface>(_ =>
                    new NeuronSurface(
                        osRef!.Proxies,
                        observer,
                        new NeuronTypeSearch(observer, [], null),
                        callers: new AmbientEdgeCaller(osRef!.Edge)))
                .AddSingleton(_ => osRef!.Edge)
                .AddSingleton(_ => osRef!.Proxies);
            if (chatClient is not null)
            {
                sc.AddSingleton(chatClient);
            }
            sc.AddOptions<AIOptions>();
            var services = sc.BuildServiceProvider();

            var os = TestOS.Local(o =>
            {
                o.DefaultBrain = OwnerBrain;
                o.Services = services;
            });
            osRef = os;

            os.Register<BrainMindNeuron>();
            os.Register<ResonanceFieldNeuron>();
            os.Register<DecisionGateNeuron>();
            os.Register<TrainingGymNeuron>();
            os.Register<EntityPerceptionNeuron>();
            os.Register<DocumentationEntityRouterNeuron>();
            os.Register<InstallationLedgerNeuron>();
            os.Register<InstallationActivationProjection>();
            os.Register<SkillMasteryNeuron>();
            os.Register<ConversationNeuron>();
            os.Register<MemoryNeuron>();
            os.Register<AgentTurnEngineNeuron>();
            os.Register<CodebaseSessionNeuron>();
            os.Register<CodebaseSessionViewNeuron>();
            os.Register<TasksNeuron>();
            os.Register<WorkNeuron>();

            if (registerFakeLlmNeuron) { os.Register<FakeLlmNeuron>(); }
            if (includeFailingProbe) { os.Register<FailingProbeNeuron>(); }
            if (includeUiControls)
            {
                os.Register<CodebaseSessionScreen>();
                os.Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly);
                os.Register<TreeNeuron>().Register<DiffNeuron>().Register<KanbanNeuron>().Register<SearchBoxNeuron>();
            }

            var owner = os.Edge.Person("owner", "acct-owner", OwnerBrain);
            var scope = os.Edge.Enter(owner);
            return new GiKernelFixture(os, services, owner, scope);
        }

        public Task<SkillMasteryReport> MasterSkillAsync(SkillBundle bundle, CancellationToken ct)
            => Os.Brain.Get<ISkillMastery>().MasterAsync(bundle, bundle.Sha256, ct);

        public async Task<IConversation> SeatInoAsync(string key)
        {
            var conv = Os.Brain.Get<IConversation>(key);
            await conv.Seat("ino", new AgentDefinition
            {
                DisplayName = "Ino",
                Model = new ModelSelection("gpt-5.4"),
                Instructions = "Senior .NET architect.",
            });
            return conv;
        }

        public ResonanceContextProvider CreateProvider(string replyId, string conversationKey, string recallQuery)
            => new(new ResonanceTurnContext(
                Brain: OwnerBrain,
                ReplyId: replyId,
                ConversationKey: conversationKey,
                RecallQuery: recallQuery,
                ScopedServices: Services,
                Edge: Os.Edge,
                CapturedCaller: Os.Edge.Current,
                ResonanceField: Os.Brain.Get<IResonanceField>(IResonanceField.DefaultKey),
                DecisionGate: Os.Brain.Get<IDecisionGate>(IDecisionGate.DefaultKey),
                EntityPerception: Os.Brain.Get<IEntityPerception>(IEntityPerception.DefaultKey),
                DocumentationEntity: Os.Brain.Get<IDocumentationEntity>(IDocumentationEntity.DefaultKey)));

        public (TrainingGymTools GymTools, CodebaseTools CodebaseTools) CreateMcpTools()
        {
            var httpContext = new DefaultHttpContext
            {
                RequestServices = new ServiceCollection()
                    .AddSingleton<ICallerAmbient>(new AmbientEdgeCaller(Os.Edge))
                    .BuildServiceProvider(),
            };
            httpContext.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
            EdgeSession.Set(httpContext, new EdgeSession(Owner, CallerProofKinds.Presence));
            var httpAccessor = new HttpContextAccessor { HttpContext = httpContext };
            var mcpCaller = new McpCaller(httpAccessor, Options.Create(new AuthOptions()), Os, TestEdge.Authority);
            return (new TrainingGymTools(Os.Proxies, mcpCaller, httpAccessor), new CodebaseTools(Os.Proxies, mcpCaller));
        }

        public async ValueTask DisposeAsync()
        {
            _callerScope.Dispose();
            await Os.DisposeAsync();
        }
    }

    private sealed class AlwaysSatisfiedCapabilities : ICapabilitySatisfaction
    {
        public Task<bool> Satisfied(string brain, string capability, CancellationToken ct) => Task.FromResult(true);
    }

    private sealed class UnpluggedLlmViolationException(string message) : Exception(message);

    private sealed class FailingM5ChatClient(Exception exception, Action? onCall = null) : IChatClient
    {
        public FailingM5ChatClient(Action onCall, Exception exception) : this(exception, onCall) { }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            onCall?.Invoke();
            return Task.FromException<ChatResponse>(exception);
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            onCall?.Invoke();
            await Task.Yield();
            throw exception;
#pragma warning disable CS0162
            yield break;
#pragma warning restore CS0162
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class ScriptableM5ChatClient(string defaultReply) : IChatClient
    {
        private readonly Queue<Func<ChatResponse>> _scripted = new();
        private volatile bool _unplugged;
        private int _calls;

        public int TotalCalls => Volatile.Read(ref _calls);
        public void UnplugLlmCompletely() => _unplugged = true;

        public void EnqueueToolTurn(string toolName, string title, string tag, string finalReply)
        {
            var callId = "call_" + Guid.NewGuid().ToString("N")[..8];
            var args = new Dictionary<string, object?> { ["title"] = title, ["tag"] = tag };
            _scripted.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent(callId, toolName, args)])));
            _scripted.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant, finalReply)));
        }

        public void EnqueueDirectReply(string reply)
            => _scripted.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant, reply)));

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            if (_unplugged) { throw new UnpluggedLlmViolationException("Unplugged LLM violation."); }
            return Task.FromResult(_scripted.Count > 0 ? _scripted.Dequeue()() : new ChatResponse(new ChatMessage(ChatRole.Assistant, defaultReply)));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var response = await GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
            foreach (var msg in response.Messages)
            {
                yield return new ChatResponseUpdate(msg.Role, msg.Contents);
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    [NeuronAlias("failing.probe"), DefaultNeuronType("failing.probe"), DefaultNeuronKey("main")]
    public interface IFailingProbeContract
    {
        Task<string> Boom(string target, CancellationToken ct = default);
    }

    [Neuron("failing.probe")]
    private sealed class FailingProbeNeuron : Neuron, IFailingProbeContract
    {
        public Task<string> Boom(string target, CancellationToken ct = default)
            => throw new InvalidOperationException($"Simulated tool failure on '{target}'.");
    }

    [Neuron("ai.llm")]
    private sealed class FakeLlmNeuron : Neuron, ILLM
    {
        public Task<ModelDescriptor> Describe(ModelSelection? selection = null)
            => Task.FromResult(new ModelDescriptor("fake", "fake", "fake", "1", CapabilitySupport.Supported, CapabilitySupport.Supported, CapabilitySupport.Supported));
        public Task<InferenceResult> Generate(InferenceRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(new InferenceResult([new AiMessage("assistant", [new AiText("Fallback response with GI context.")])], "stop", null, null, request.Model?.Model ?? "fake"));
        public async IAsyncEnumerable<InferenceUpdate> GenerateStreaming(InferenceRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return new InferenceUpdate("assistant", [new AiText("Fallback response with GI context.")], "stop", null, null, null, request.Model?.Model ?? "fake");
            await Task.CompletedTask;
        }
        public Task<string> Ask(string prompt, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
            => Task.FromResult("Fallback response with GI context.");
        public async IAsyncEnumerable<string> StreamAsync(string prompt, string? systemPrompt = null, ModelSelection? model = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return "Fallback response with GI context.";
            await Task.CompletedTask;
        }
        public Task<string> ClassifyJson(string prompt, string jsonSchema, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
            => Task.FromResult("""{"intent":"reply"}""");
    }

    private sealed class AmbientEdgeCaller(EdgeAuthority edge) : ICallerAmbient
    {
        public Caller? Current => edge.Current;
    }

    private sealed class StubBrainObserver(BrainType[] types) : IBrainObserver
    {
        public IAsyncEnumerable<BrainInstance> Instances<T>(CancellationToken cancellationToken) where T : class => AsyncEnumerable.Empty<BrainInstance>();
        public IAsyncEnumerable<BrainInstance> Instances(string? type, CancellationToken cancellationToken = default) => AsyncEnumerable.Empty<BrainInstance>();
        public Task<BrainType[]> Types(CancellationToken cancellationToken = default) => Task.FromResult(types);
        public Task<string[]> Brains(CancellationToken cancellationToken = default) => Task.FromResult<string[]>([]);
        public Task<ObservedWire[]> Wires(CancellationToken cancellationToken = default) => Task.FromResult<ObservedWire[]>([]);
        public IAsyncEnumerable<SignalDelivery> Deliveries(CancellationToken cancellationToken = default) => AsyncEnumerable.Empty<SignalDelivery>();
        public Task<JsonElement?> State(NeuronId id, CancellationToken cancellationToken = default) => Task.FromResult<JsonElement?>(null);
    }

    private sealed class TempCodebaseRepo : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("intochat-m5-repo-").FullName;
        public string Path => _root;

        public void Write(string relative, string content)
        {
            var full = System.IO.Path.Combine(_root, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); }
            catch (IOException) { }
        }
    }
}
