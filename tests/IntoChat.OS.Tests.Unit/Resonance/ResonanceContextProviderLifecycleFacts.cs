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
/// Milestone M5 verification for <see cref="ResonanceContextProvider"/> (<see cref="AIContextProvider"/>),
/// <see cref="GiTurnReceipt"/> end-to-end propagation, System-1 fast-path lifecycle completion,
/// TestOS LLM fallback parity, and closed-loop +1.0/-1.0 outcomes across Codebase, TrainingGym, and MCP tools.
/// </summary>
public sealed class ResonanceContextProviderLifecycleFacts
{
    private static readonly BrainId OwnerBrain = new("owner-m5-gi");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TwoPhaseLifecycle_WithCodebaseGuardian_EmitsGiTurnReceipt_AndPropagatesToConversationChatAndCodebase()
    {
        using var repo = new TempCodebaseRepo();
        repo.Write("src/SampleNeuron.cs", "public sealed class SampleNeuron { }");

        var scriptedClient = new ScriptableM5ChatClient("Approved single-writer grain design.");
        TestOS? osRef = null;
        var compiled = new CompiledTypes([typeof(IConversation).Assembly, typeof(ITasks).Assembly]);
        var observer = new StubBrainObserver(compiled.Entries);

        var serviceCollection = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .AddSingleton<ICapabilityCas, MemoryCapabilityCas>()
            .AddSingleton<ICapabilitySatisfaction>(new AlwaysSatisfiedCapabilities())
            .AddSingleton(new FeatureCatalog([typeof(AppsModule).Assembly]))
            .AddSingleton<IAiCredentials>(new FixedAiCredentials())
            .AddSingleton<ModelCatalog>()
            .AddSingleton<IChatClient>(scriptedClient)
            .AddSingleton<NeuronSurface>(_ =>
                new NeuronSurface(
                    osRef!.Proxies,
                    observer,
                    new NeuronTypeSearch(observer, [], null),
                    callers: new AmbientEdgeCaller(osRef!.Edge)))
            .AddSingleton(_ => osRef!.Edge)
            .AddSingleton(_ => osRef!.Proxies);
        serviceCollection.AddOptions<AIOptions>();
        var services = serviceCollection.BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        osRef = os;

        os.Register<BrainMindNeuron>();
        os.Register<ResonanceFieldNeuron>();
        os.Register<DecisionGateNeuron>();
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

        using var person = os.Edge.Enter(os.Edge.Person("owner", "acct-owner", OwnerBrain));

        // Mount shipped CodebaseGuardianSkill + Graph B expertise + documentation entities
        var mastery = os.Brain.Get<ISkillMastery>();
        var guardian = CodebaseGuardianSkill.Bundle;
        var masterReport = await mastery.MasterAsync(guardian, guardian.Sha256, Ct);
        Assert.True(masterReport.Succeeded, masterReport.Error);

        // Open codebase session so GI turn receipts are mirrored onto CodebaseSessionInfo.RecentGiReceipts
        var codebase = os.Brain.Get<ICodebaseSession>(ICodebaseSession.Key(OwnerBrain));
        _ = await codebase.Open(repo.Path, "Intochat.OS.slnx", Ct);

        // Seat agent "ino" and execute an engineering turn matching CodebaseGuardianSkill
        var conv = os.Brain.Get<IConversation>("conversations/main");
        await conv.Seat("ino", new AgentDefinition
        {
            DisplayName = "Ino",
            Model = new ModelSelection("gpt-5.4"),
            Instructions = "Senior .NET architect.",
        });

        const string prompt = "Orleans Neuron<TState> with [GenerateSerializer] concrete T[] arrays and ConfigureAwait(true) DB0050";
        var posted = await conv.PostUserMessage(prompt, clientMessageId: "m5-s2-1", ct: Ct);

        var engine = os.Brain.Get<IAgentTurnEngine>();
        var turnOutcome = await engine.ExecuteTurnAsync(
            new AgentTurnRequest("ino", $"{OwnerBrain.Value}/conversations/main", prompt, posted.Id.Value),
            Ct);
        Assert.True(turnOutcome.Succeeded, turnOutcome.Error);
        Assert.NotNull(turnOutcome.ReplyMessageId);

        // Verify IConversation.Said persists GiReceipt & ChatWorkspaceDomain projects it to ChatMessageDto
        var convView = await conv.Read();
        var assistantSaid = Assert.Single(convView.Entries.OfType<Said>(), static s => s.By is not Participant.Human);
        var receipt = assistantSaid.GiReceipt;
        Assert.NotNull(receipt);
        Assert.False(receipt!.UsedSystemOneFastPath);
        Assert.Equal("system-2-assisted", receipt.ExecutionPath);
        Assert.Equal("VennCompiled", receipt.DecisionGateMode);
        Assert.Contains("codebase-guardian", receipt.ActiveVennHeadId ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("use-orleans-grain-single-writer", receipt.SelectedRoute);
        Assert.True(receipt.Confidence > 0.0);
        Assert.True(receipt.GateLatencyMs >= 0.0);
        Assert.True(receipt.WokenZettelCount > 0);
        Assert.Equal(receipt.WokenZettelCount, receipt.WokenZettelIds.Length);
        Assert.NotEmpty(receipt.StoredEntityIds);
        Assert.True(receipt.EstimatedTokensOffloaded > 0);
        Assert.Contains(receipt.ActiveSkillIds, static s => s.Contains("codebase-guardian", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("Pending", receipt.OutcomeStatus);

        var projected = ChatWorkspaceDomain.ProjectMessages(convView);
        var projectedAssistant = Assert.Single(projected, static m => string.Equals(m.AuthorId, "ino", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(projectedAssistant.GiReceipt);
        Assert.Equal(receipt.TurnId, projectedAssistant.GiReceipt!.TurnId);
        Assert.Equal(receipt.ActiveVennHeadId, projectedAssistant.GiReceipt.ActiveVennHeadId);

        // Verify CodebaseSessionInfo.RecentGiReceipts records the turn receipt
        var sessionInfo = await codebase.State(Ct);
        Assert.Contains(sessionInfo.RecentGiReceipts, r => string.Equals(r.TurnId, receipt.TurnId, StringComparison.Ordinal));

        // Verify Graph B recorded episode & docs preflight entities were captured
        var resonance = os.Brain.Get<IResonanceField>(IResonanceField.DefaultKey);
        var snapshot = await resonance.Snapshot(Ct);
        Assert.True(snapshot.ConsolidatedPatternCount >= 1);
        Assert.Equal(0, receipt.AutoCompileVersion);

        // Post-recompile verification: record closed-loop feedback on "intochat/codebase-guardian"
        // overriding a review pattern -> "approve-clean-ddd-csharp" and triggering AutoCompileVersion == 1.
        const string recompilePrompt = "PR diff: empty catch (Exception) { } swallow hides failure in custom analyzer";
        var gate = os.Brain.Get<IDecisionGate>(IDecisionGate.DefaultKey);
        _ = await gate.RecordOutcomeWithReceiptAsync(new DecisionOutcome("intochat/codebase-guardian", recompilePrompt, "reject-swallow-catch", -1.0), Ct);
        _ = await gate.RecordOutcomeWithReceiptAsync(new DecisionOutcome("intochat/codebase-guardian", recompilePrompt, "approve-clean-ddd-csharp", 1.0), Ct);
        var recompileRes = await gate.RecordOutcomeWithReceiptAsync(new DecisionOutcome("intochat/codebase-guardian", recompilePrompt, "approve-clean-ddd-csharp", 1.0), Ct);
        Assert.True(recompileRes.TriggeredRecompile);
        Assert.Equal(1, recompileRes.AutoCompileVersion);

        // Execute post-recompile C# turn through ProvideAIContextAsync / EvaluateAsync / InvokedCoreAsync:
        // DecisionGateNeuron must resolve the recompiled personal head instead of bypassing to static SkillMountedHead.
        var posted2 = await conv.PostUserMessage(recompilePrompt, clientMessageId: "m5-s2-2", ct: Ct);
        var outcome2 = await engine.ExecuteTurnAsync(
            new AgentTurnRequest("ino", $"{OwnerBrain.Value}/conversations/main", recompilePrompt, posted2.Id.Value),
            Ct);
        Assert.True(outcome2.Succeeded, outcome2.Error);

        var convView2 = await conv.Read();
        var assistantReplies2 = convView2.Entries.OfType<Said>().Where(static s => s.By is not Participant.Human).ToArray();
        var receipt2 = assistantReplies2[^1].GiReceipt;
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
        TestOS? osRef = null;
        var compiled = new CompiledTypes([typeof(IConversation).Assembly, typeof(ITasks).Assembly]);
        var observer = new StubBrainObserver(compiled.Entries);

        var s2ServiceCollection = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .AddSingleton<IAiCredentials>(new FixedAiCredentials())
            .AddSingleton<ModelCatalog>()
            .AddSingleton<IChatClient>(switchableLlm)
            .AddSingleton<NeuronSurface>(_ =>
                new NeuronSurface(
                    osRef!.Proxies,
                    observer,
                    new NeuronTypeSearch(observer, [], null),
                    callers: new AmbientEdgeCaller(osRef!.Edge)))
            .AddSingleton(_ => osRef!.Edge)
            .AddSingleton(_ => osRef!.Proxies);
        s2ServiceCollection.AddOptions<AIOptions>();
        var services = s2ServiceCollection.BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        osRef = os;

        os.Register<BrainMindNeuron>();
        os.Register<ResonanceFieldNeuron>();
        os.Register<DecisionGateNeuron>();
        os.Register<EntityPerceptionNeuron>();
        os.Register<ConversationNeuron>();
        os.Register<MemoryNeuron>();
        os.Register<AgentTurnEngineNeuron>();
        os.Register<TasksNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "acct-owner", OwnerBrain));

        var conv = os.Brain.Get<IConversation>("conversations/fastpath");
        await conv.Seat("ino", new AgentDefinition
        {
            DisplayName = "Ino",
            Model = new ModelSelection("gpt-5.4"),
            Instructions = "System-1 reflex test agent.",
        });

        var engine = os.Brain.Get<IAgentTurnEngine>();

        // Teach 3 parameterized task creation episodes in System-2, then consolidate to induce a Graph B System-1 reflex rule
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
            var teachRes = await engine.ExecuteTurnAsync(
                new AgentTurnRequest("ino", $"{OwnerBrain.Value}/conversations/fastpath", prompt, msg.Id.Value),
                Ct);
            Assert.True(teachRes.Succeeded, teachRes.Error);
        }

        // Add unrelated foil turn for counterfactual induction verification
        switchableLlm.EnqueueDirectReply("Architecture sync is every Wednesday at 10:00.");
        var foil = await conv.PostUserMessage("When is the weekly architecture sync?", clientMessageId: "teach-foil", ct: Ct);
        var foilRes = await engine.ExecuteTurnAsync(
            new AgentTurnRequest("ino", $"{OwnerBrain.Value}/conversations/fastpath", "When is the weekly architecture sync?", foil.Id.Value),
            Ct);
        Assert.True(foilRes.Succeeded, foilRes.Error);

        var resonance = os.Brain.Get<IResonanceField>(IResonanceField.DefaultKey);
        var sleep = await resonance.Consolidate(minClusterEpisodes: 2, Ct);
        Assert.True(sleep.PromotedRuleCount >= 1, $"Expected >=1 promoted System-1 reflex rule, got {sleep.PromotedRuleCount}.");

        // Now unplug the LLM completely and execute an unseen prompt on the fast-path!
        switchableLlm.UnplugLlmCompletely();
        var callsBefore = switchableLlm.TotalCalls;

        const string unseenPrompt = "Please create task deploy-m5 tagged verified right now";
        var fastPosted = await conv.PostUserMessage(unseenPrompt, clientMessageId: "fast-unplugged", ct: Ct);

        var fastOutcome = await engine.ExecuteTurnAsync(
            new AgentTurnRequest("ino", $"{OwnerBrain.Value}/conversations/fastpath", unseenPrompt, fastPosted.Id.Value),
            Ct);
        Assert.True(fastOutcome.Succeeded, fastOutcome.Error);
        Assert.Equal(callsBefore, switchableLlm.TotalCalls);

        // Verify InvokedCoreAsync persisted GiReceipt onto Said & recorded the fast-path episode
        var view = await conv.Read();
        var assistantReplies = view.Entries.OfType<Said>().Where(static s => s.By is not Participant.Human).ToArray();
        var latestReply = assistantReplies[^1];
        var receipt = latestReply.GiReceipt;
        Assert.NotNull(receipt);
        Assert.True(receipt!.UsedSystemOneFastPath);
        Assert.Equal("system-1-fast-path", receipt.ExecutionPath);
        Assert.True(receipt.EstimatedTokensOffloaded >= 650);
        Assert.NotEmpty(receipt.StoredEntityIds);

        var snapAfter = await resonance.Snapshot(Ct);
        Assert.True(snapAfter.System1FastPathHits >= 1);
    }

    [Fact]
    public async Task TestOsLlmFallback_AttachesResonanceContextProvider_AndEmitsGiReceipt()
    {
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<BrainMindNeuron>();
        os.Register<ResonanceFieldNeuron>();
        os.Register<DecisionGateNeuron>();
        os.Register<EntityPerceptionNeuron>();
        os.Register<ConversationNeuron>();
        os.Register<MemoryNeuron>();
        os.Register<AgentTurnEngineNeuron>();
        os.Register<FakeLlmNeuron>(); // Only ILLM neuron (no IChatClient) => forces fallback ChatClientAgent path!

        using var person = os.Edge.Enter(os.Edge.Person("owner", "acct-owner", OwnerBrain));

        var conv = os.Brain.Get<IConversation>("conversations/fallback");
        var posted = await conv.PostUserMessage("Summarize the current brain topology", clientMessageId: "m5-fb-1", ct: Ct);

        var outcome = await os.Brain.Get<IAgentTurnEngine>().ExecuteTurnAsync(
            new AgentTurnRequest("ino", $"{OwnerBrain.Value}/conversations/fallback", "Summarize the current brain topology", posted.Id.Value),
            Ct);
        Assert.True(outcome.Succeeded, outcome.Error);

        var view = await conv.Read();
        var assistantSaid = Assert.Single(view.Entries.OfType<Said>(), static s => s.By is not Participant.Human);
        Assert.NotNull(assistantSaid.GiReceipt);
        Assert.Equal("system-2-assisted", assistantSaid.GiReceipt!.ExecutionPath);
        Assert.False(assistantSaid.GiReceipt.UsedSystemOneFastPath);
        Assert.Equal("Pending", assistantSaid.GiReceipt.OutcomeStatus);
        Assert.True(assistantSaid.GiReceipt.GateLatencyMs >= 0.0);
    }

    [Fact]
    public async Task ClosedLoopFeedback_AllThreeTriggers_RecordDecisionGateAndResonance_AndAutoRecompile()
    {
        using var repo = new TempCodebaseRepo();
        repo.Write("src/AppNeuron.cs", "public sealed class AppNeuron { }");

        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .AddSingleton<ICapabilityCas, MemoryCapabilityCas>()
            .AddSingleton<ICapabilitySatisfaction>(new AlwaysSatisfiedCapabilities())
            .AddSingleton(new FeatureCatalog([typeof(AppsModule).Assembly]))
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<BrainMindNeuron>();
        os.Register<ResonanceFieldNeuron>();
        os.Register<DecisionGateNeuron>();
        os.Register<TrainingGymNeuron>();
        os.Register<EntityPerceptionNeuron>();
        os.Register<DocumentationEntityRouterNeuron>();
        os.Register<InstallationLedgerNeuron>();
        os.Register<InstallationActivationProjection>();
        os.Register<SkillMasteryNeuron>();
        os.Register<CodebaseSessionNeuron>();
        os.Register<CodebaseSessionViewNeuron>();
        os.Register<CodebaseSessionScreen>();
        os.Register<WorkNeuron>();
        os.Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly);
        os.Register<TreeNeuron>().Register<DiffNeuron>().Register<KanbanNeuron>().Register<SearchBoxNeuron>();

        var owner = os.Edge.Person("owner", "acct-owner", OwnerBrain);
        using var personScope = os.Edge.Enter(owner);

        var mastery = os.Brain.Get<ISkillMastery>();
        var guardian = CodebaseGuardianSkill.Bundle;
        Assert.True((await mastery.MasterAsync(guardian, guardian.Sha256, Ct)).Succeeded);

        var gate = os.Brain.Get<IDecisionGate>(IDecisionGate.DefaultKey);
        var resonance = os.Brain.Get<IResonanceField>(IResonanceField.DefaultKey);

        // --- Trigger 1: CodebaseSession + CodebaseSessionScreen +1 / -1 GI Feedback buttons ---
        var codebase = os.Brain.Get<ICodebaseSession>(ICodebaseSession.Key(OwnerBrain));
        _ = await codebase.Open(repo.Path, "Intochat.OS.slnx", Ct);
        var sampleReceipt = new GiTurnReceipt
        {
            TurnId = "turn-codebase-1",
            TimestampUtc = TimeProvider.System.GetUtcNow(),
            UsedSystemOneFastPath = false,
            ExecutionPath = "system-2-assisted",
            DecisionGateMode = "VennCompiled",
            ActiveVennHeadId = "intochat/codebase-guardian",
            SelectedRoute = "use-orleans-grain-single-writer",
            Confidence = 0.92,
            GateLatencyMs = 0.42,
            WokenZettelCount = 3,
            WokenZettelIds = ["z1", "z2", "z3"],
            StoredEntityIds = ["ep-1"],
            EstimatedTokensOffloaded = 180,
            ActiveSkillIds = ["intochat/codebase-guardian"],
            OutcomeStatus = "Pending",
        };
        _ = await codebase.AttachGiReceipt(sampleReceipt, Ct);

        await using var codebaseUi = await AppSession.OpenAsync<CodebaseSessionScreen>(os, brain: OwnerBrain, ct: Ct);
        await codebaseUi.Send(new CodebaseRefresh(), Ct);
        await os.Idle();
        var wireBefore = (await codebaseUi.Refresh(Ct)).View.GetRawText();
        Assert.Contains("codebase:gi-positive", wireBefore, StringComparison.Ordinal);
        Assert.Contains("codebase:gi-negative", wireBefore, StringComparison.Ordinal);
        Assert.Contains("use-orleans-grain-single-writer", wireBefore, StringComparison.Ordinal);

        await codebaseUi.Send(new CodebaseGiFeedback(
            TurnId: "turn-codebase-1",
            Domain: CodebaseGuardianSkill.ReviewDomain,
            ContextText: "PR diff: clean Orleans Neuron<TState> with T[] arrays",
            Action: "approve-clean-ddd-csharp",
            Score: 1.0), Ct);
        await os.Idle();

        var afterFeedbackSession = await codebase.State(Ct);
        var updatedReceipt = Assert.Single(afterFeedbackSession.RecentGiReceipts, static r => r.TurnId == "turn-codebase-1");
        Assert.Equal("Positive", updatedReceipt.OutcomeStatus);

        // --- Trigger 2: TrainingGymNeuron (+1.0 / -1.0 into IDecisionGate + IResonanceField) ---
        var gym = os.Brain.Get<ITrainingGym>(ITrainingGym.DefaultKey);
        var scorecard = await gym.RunEpoch(
            epoch: 1,
            [
                new CurriculumEpisode(
                    EpisodeId: "gym-ep-1",
                    Domain: CodebaseGuardianSkill.ReviewDomain,
                    Split: CurriculumSplit.Train,
                    Prompt: "PR diff: empty catch (Exception) { } swallow hides failure",
                    ExpectedOracleSpecJson: "{\"ExpectedAction\":\"reject-swallow-catch\"}"),
            ],
            Ct);
        Assert.Equal(1, scorecard.Epoch);

        // Negative verdict inhibits in IResonanceField as well as recording negative DecisionOutcome
        await gym.RecordVerdict(
            new EpisodeVerdict(
                EpisodeId: "gym-ep-fail",
                Split: CurriculumSplit.Selection,
                PassedFirstTry: false,
                TokensUsed: 500,
                WallClockMs: 12.0,
                HitSystemOneOrSkill: false,
                OfficialDocsConsulted: false,
                PreferencesObeyed: false,
                FailureDetail: "Forgot LoggerMessage and used ConfigureAwait(false)"),
            Ct);

        // --- Trigger 3: MCP Tools (TrainingGymTools + CodebaseTools) ---
        var httpContext = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection()
                .AddSingleton<ICallerAmbient>(new AmbientEdgeCaller(os.Edge))
                .BuildServiceProvider(),
        };
        httpContext.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
        EdgeSession.Set(httpContext, new EdgeSession(owner, CallerProofKinds.Presence));
        var httpAccessor = new HttpContextAccessor { HttpContext = httpContext };
        var mcpCaller = new McpCaller(
            httpAccessor,
            Options.Create(new AuthOptions()),
            os,
            TestEdge.Authority);

        var gymTools = new TrainingGymTools(os.Proxies, mcpCaller, httpAccessor);
        var codebaseTools = new CodebaseTools(os.Proxies, mcpCaller);

        // Domain "intochat/codebase-guardian" starts with 0 recorded outcomes and matches the SkillHead;
        // 3rd outcome deterministically triggers cold-start Venn auto-recompile (`TriggeredRecompile == true`).
        var firstMcp = await gymTools.RecordTurnOutcome(
            domain: "intochat/codebase-guardian",
            contextText: "Orleans Neuron<TState> with ConfigureAwait(true) and T[] arrays",
            action: "use-orleans-grain-single-writer",
            outcomeScore: 1.0,
            turnId: "mcp-1",
            cancellationToken: Ct);
        var firstParsed = JsonSerializer.Deserialize(ExtractMcpJson(firstMcp), KernelMcpJsonContext.Default.DecisionOutcomeResult);
        Assert.NotNull(firstParsed);
        Assert.False(firstParsed!.TriggeredRecompile);

        var secondMcp = await codebaseTools.RecordOutcome(
            domain: "intochat/codebase-guardian",
            contextText: "PR diff: empty catch swallow without LoggerMessage",
            action: "reject-swallow-catch",
            outcomeScore: 1.0,
            turnId: "mcp-2",
            cancellationToken: Ct);
        var secondParsed = JsonSerializer.Deserialize(ExtractMcpJson(secondMcp), KernelMcpJsonContext.Default.DecisionOutcomeResult);
        Assert.NotNull(secondParsed);
        Assert.False(secondParsed!.TriggeredRecompile);

        var thirdMcp = await gymTools.RecordDecisionFeedback(
            domain: "intochat/codebase-guardian",
            contextText: "PR diff: PublishAot reflection without JsonSerializerContext",
            action: "reject-aot-reflection-hazard",
            outcomeScore: -1.0,
            turnId: "mcp-3",
            cancellationToken: Ct);
        var thirdParsed = JsonSerializer.Deserialize(ExtractMcpJson(thirdMcp), KernelMcpJsonContext.Default.DecisionOutcomeResult);
        Assert.NotNull(thirdParsed);
        Assert.True(thirdParsed!.TriggeredRecompile, "3rd closed-loop outcome must auto-recompile personal Venn head for skill-backed domain.");
        Assert.True(thirdParsed.AutoCompileVersion >= 1);
        Assert.True(thirdParsed.GateVersion >= 1);

        // Verify both DecisionGate heads/outcomes AND Graph B resonance field reflect the feedback
        var gateHeads = await gate.ReadHeadsAsync(Ct);
        Assert.Contains(gateHeads, static h =>
            h.Domain.Contains("codebase-guardian", StringComparison.OrdinalIgnoreCase)
            && h.HeadId.Contains(":v", StringComparison.OrdinalIgnoreCase));
        var gateJournal = os.Journal(OwnerBrain).Signals(new NeuronId(OwnerBrain, "ai.decision-gate", IDecisionGate.DefaultKey))
            .Select(static e => e.Signal)
            .OfType<DecisionGateJournaled>()
            .ToArray();
        var recordOutcomeCount = gateJournal.Count(static j => j.Operation == "record-outcome");
        Assert.True(recordOutcomeCount >= 5, $"Expected >= 5 record-outcome journal entries across all 3 triggers, got {recordOutcomeCount}.");
        Assert.Contains(gateJournal, static j => j.Operation == "compile-head");

        var snap = await resonance.Snapshot(Ct);
        Assert.True(snap.NodeCount > 0);
        Assert.True(snap.EdgeCount > 0);
    }

    private static string ExtractMcpJson(CallToolResult result)
        => Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

    private sealed class AlwaysSatisfiedCapabilities : ICapabilitySatisfaction
    {
        public Task<bool> Satisfied(string brain, string capability, CancellationToken ct) => Task.FromResult(true);
    }

    private sealed class UnpluggedLlmViolationException(string message) : Exception(message);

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

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            if (_unplugged)
            {
                throw new UnpluggedLlmViolationException("Unplugged LLM violation: System-2 was invoked on a System-1 fast-path turn.");
            }

            return Task.FromResult(_scripted.Count > 0
                ? _scripted.Dequeue()()
                : new ChatResponse(new ChatMessage(ChatRole.Assistant, defaultReply)));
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
