using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.AI.Venn;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Sandbox.Roslyn;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Resonance;

/// <summary>
/// Focused Resonance persistence, <see cref="IResonanceField"/> neuron, <see cref="InoGiDojoService"/>,
/// and unplugged-LLM 3-step dataflow execution facts.
/// </summary>
public sealed class JarvisEngineeringDojoAndMultiStepFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task MultiStep3ToolDataflowWorkflow_TaughtTwiceByTeacher_RunsUnseenThirdInputWithLlmUnplugged()
    {
        ScriptedWorkbenchPipelineNeuron.CallLog.Clear();
        using var sandboxHost = new SandboxRoslynHost();
        var ruleEvaluator = new SandboxedRuleExpressionEvaluator(sandboxHost);

        var tempDir = Path.Combine(Path.GetTempPath(), "ic-gi-chain3-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var home = new SovereignHome(SovereignPersistenceMode.PortableStateful, tempDir, IsInMemory: false, MasterKeyCustodyKind.Configured);
            var custody = new ConfiguredMasterKeyCustody(RandomNumberGenerator.GetBytes(32));
            var vectorStore = new SlabBrainVectorStore(home, custody);
            var casStore = new SealedCasBlobStore(home, custody);
            var csrStore = new SovereignGraphBCsrStore(home, custody);
            var coordinator = new BrainResonanceCoordinator(
                vectorStore: vectorStore,
                csrStore: csrStore,
                casStore: casStore,
                ruleEvaluator: ruleEvaluator);

            var teacherLlm = new ScriptedMultiStepTeacherChatClient();
            var ownerBrain = new BrainId("jarvis-multistep");

            TestOS? osRef = null;
            var compiled = new CompiledTypes([typeof(IConversation).Assembly, typeof(IInoWorkbench).Assembly]);
            var observer = new MiniBrainObserver(compiled.Entries);

            var services = new ServiceCollection()
                .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
                .AddSingleton<IBrainVectorStore>(vectorStore)
                .AddSingleton<IBrainCasStore>(casStore)
                .AddSingleton(csrStore)
                .AddSingleton(ruleEvaluator)
                .AddSingleton(coordinator)
                .AddSingleton(TimeProvider.System)
                .AddSingleton<IAiCredentials>(new FixedAiCredentials())
                .AddSingleton<ModelCatalog>()
                .AddSingleton<IChatClient>(teacherLlm)
                .AddSingleton<DigitalBrain.Runtime.Http.Surface.NeuronSurface>(_ =>
                    new DigitalBrain.Runtime.Http.Surface.NeuronSurface(
                        osRef!.Proxies,
                        observer,
                        new NeuronTypeSearch(observer, [], null),
                        callers: new AmbientCaller(osRef!.Edge)))
                .AddSingleton(_ => osRef!.Edge)
                .AddSingleton(_ => osRef!.Proxies);
            services.AddOptions<AIOptions>();

            await using var os = TestOS.Local(o =>
            {
                o.DefaultBrain = ownerBrain;
                o.Services = services.BuildServiceProvider();
            });
            osRef = os;
            os.Register<ConversationNeuron>();
            os.Register<MemoryNeuron>();
            os.Register<VennSystemOneNeuron>();
            os.Register<AgentTurnEngineNeuron>();
            os.Register<ResonanceFieldNeuron>();
            os.Register<ScriptedWorkbenchPipelineNeuron>();

            using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", ownerBrain));
            var conv = os.Brain.Get<IConversation>("conversations/ci");
            await conv.Seat("ino", new AgentDefinition
            {
                DisplayName = "Ino",
                Model = new ModelSelection("deepseek/deepseek-v4.1-flash"),
                Contracts = [typeof(IInoWorkbench).FullName!, typeof(IConversation).FullName!],
                Instructions = "Jarvis CI Teacher.",
            });

            var engine = os.Brain.Get<IAgentTurnEngine>();
            var field = os.Brain.Get<IResonanceField>(IResonanceField.DefaultKey);

            foreach (var (mod, idx) in new[] { ("auth", 0), ("billing", 1) })
            {
                teacherLlm.Enqueue3StepChain(mod, $"wt-{mod}-42", $"sha-{mod.ToUpperInvariant()}-99", $"ino/{mod}-42");
                var prompt = $"Triage and ship hotfix for module {mod} right now";
                var posted = await conv.PostUserMessage(prompt, clientMessageId: $"teach-{idx}", ct: Ct);
                var turnRes = await engine.ExecuteTurnAsync(new AgentTurnRequest("ino", $"{ownerBrain.Value}/conversations/ci", prompt, posted.Id.Value), Ct);
                Assert.True(turnRes.Succeeded, turnRes.Error);
            }

            teacherLlm.EnqueueDirect("Standup is at 09:30 UTC.");
            var foilPosted = await conv.PostUserMessage("What time is daily standup?", clientMessageId: "foil-1", ct: Ct);
            _ = await engine.ExecuteTurnAsync(new AgentTurnRequest("ino", $"{ownerBrain.Value}/conversations/ci", "What time is daily standup?", foilPosted.Id.Value), Ct);

            // Consolidate through the per-brain Orleans [Neuron("ai.resonance")] grain!
            var snap = await field.Consolidate(minClusterEpisodes: 2, Ct);
            Assert.True(snap.PromotedRuleCount >= 1);

            teacherLlm.Unplug();
            var callsBefore = teacherLlm.Invocations;
            ScriptedWorkbenchPipelineNeuron.CallLog.Clear();

            foreach (var unseenMod in new[] { "resonance", "settings" })
            {
                var unseenPrompt = $"Please triage and ship hotfix for module {unseenMod} right now";
                var posted = await conv.PostUserMessage(unseenPrompt, clientMessageId: $"unseen-{unseenMod}", ct: Ct);
                var outcome = await engine.ExecuteTurnAsync(new AgentTurnRequest("ino", $"{ownerBrain.Value}/conversations/ci", unseenPrompt, posted.Id.Value), Ct);
                Assert.True(outcome.Succeeded, outcome.Error);
                Assert.Equal(callsBefore, teacherLlm.Invocations);
            }

            Assert.Contains("PrepareWorktree(resonance)->wt-resonance-42", ScriptedWorkbenchPipelineNeuron.CallLog);
            Assert.Contains("WriteFile(HOTFIX.txt,sha-RESONANCE-99,wt-resonance-42)", ScriptedWorkbenchPipelineNeuron.CallLog);
            Assert.Contains("CommitAndPushWorktree(wt-resonance-42,ino/resonance-42)->refs/heads/ino/wt-resonance-42", ScriptedWorkbenchPipelineNeuron.CallLog);

            var fastLatencyMs = coordinator.GetReadinessScorecard(ownerBrain).LastFastPathLatencyMs;
            Assert.True(fastLatencyMs < 15.0, $"Expected in-process declarative Tier-0 gate < 15 ms, got {fastLatencyMs:F2} ms");
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task TimedGiDojoSession_IndexesRepoAndFigCraft_PersistsToDisk_HydratesOnColdBoot_AndWakesSettingsPlaybook()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ic-gi-dojo-" + Guid.NewGuid().ToString("N"));
        var miniRepo = Path.Combine(tempDir, "repo");
        var designDir = Path.Combine(tempDir, "design");
        var stateRoot = Path.Combine(tempDir, "state");
        Directory.CreateDirectory(Path.Combine(miniRepo, "src", "IntoChat.OS.Apps", "Settings"));
        Directory.CreateDirectory(Path.Combine(miniRepo, "ui", "lib"));
        Directory.CreateDirectory(designDir);
        Directory.CreateDirectory(stateRoot);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(miniRepo, "src", "IntoChat.OS.Apps", "Settings", "SettingsApp.cs"),
                "namespace IntoChat.OS.Apps; public sealed class SettingsApp { public void RenderSettings() { } }",
                Ct);
            await File.WriteAllTextAsync(Path.Combine(miniRepo, "ui", "lib", "intochat_os_ui.dart"), "class UiInlineSave {}\nclass UiStatusChip {}\n", Ct);
            await File.WriteAllTextAsync(Path.Combine(designDir, "figcraft.connect.json"), """{"links":[{"component":"Control/InlineSave","name":"UiInlineSave","template":"InlineSaveField(...)"}]}""", Ct);
            await File.WriteAllTextAsync(Path.Combine(designDir, "DESIGN.md"), "# Design\n## Typography\nInter only, never monospace. Use .Tabular() for numbers.\n", Ct);

            var brainId = new BrainId("dojo-jarvis");
            var home = new SovereignHome(SovereignPersistenceMode.PortableStateful, stateRoot, IsInMemory: false, MasterKeyCustodyKind.Configured);
            var custody = new ConfiguredMasterKeyCustody(RandomNumberGenerator.GetBytes(32));

            {
                var vectorStore1 = new SlabBrainVectorStore(home, custody);
                var casStore1 = new SealedCasBlobStore(home, custody);
                var csrStore1 = new SovereignGraphBCsrStore(home, custody);
                var coordinator1 = new BrainResonanceCoordinator(vectorStore: vectorStore1, csrStore: csrStore1, casStore: casStore1);
                var services1 = new ServiceCollection().AddSingleton<IChatClient>(new StubTeacherPlaybookClient()).BuildServiceProvider();

                var dojo = new InoGiDojoService(coordinator1, home, services1, vectorStore1, graphStore: null);
                var report = await dojo.RunBoundedSessionAsync(
                    brainId,
                    new GiDojoSessionRequest(DurationMinutes: 2, FocusTopic: "Settings", RepositoryPath: miniRepo, DesignDirectoryPath: designDir, UseTeacherModel: true),
                    maxWallClockOverride: TimeSpan.FromSeconds(30),
                    ct: Ct);

                Assert.Equal("completed", report.State);
                Assert.True(report.IndexedCodeFiles >= 2);
                Assert.True(report.IndexedDesignNodes >= 2);
                Assert.True(report.SynthesizedPlaybooks >= 4);
                Assert.True(report.PromotedExecutableRules >= 2);
                Assert.NotNull(report.LatestCommitCid);
            }

            {
                var vectorStore2 = new SlabBrainVectorStore(home, custody);
                var casStore2 = new SealedCasBlobStore(home, custody);
                var csrStore2 = new SovereignGraphBCsrStore(home, custody);
                var coordinator2 = new BrainResonanceCoordinator(vectorStore: vectorStore2, csrStore: csrStore2, casStore: casStore2);

                await coordinator2.EnsureHydratedAsync(brainId, Ct);
                Assert.True(coordinator2.GetRegisteredPlaybooks(brainId).Count >= 4);
                Assert.True(coordinator2.GetReadinessScorecard(brainId).PromotedRuleCount >= 2);

                const string query = "Help me redesign settings using intochat-ui-kit.figcraft";
                var decision = await coordinator2.TryResolveSystemOneTurnAsync(
                    brainId,
                    query,
                    [HybridMemoryEmbedder.LocalDeterministicEmbed(query)],
                    ct: Ct);

                Assert.False(decision.HitFastPath);
                Assert.NotNull(decision.ResonantPlaybookBlock);
                Assert.Contains("FigCraft UI & Settings Redesign Loop", decision.ResonantPlaybookBlock, StringComparison.Ordinal);
                Assert.Contains("InlineSaveField", decision.ResonantPlaybookBlock, StringComparison.Ordinal);
                Assert.Contains("artcraft_activate_studio", decision.PreferredToolHints!);
            }
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task ColdRestartMidTeachingAndOverride_PreservesUnconsolidatedEpisodesOverridesCommitsAndPromotesOnNextBoot()
    {
        var stateRoot = Path.Combine(Path.GetTempPath(), "ic-gi-crash-proof-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stateRoot);

        try
        {
            var brainId = new BrainId("owner");
            var home = new SovereignHome(SovereignPersistenceMode.InstalledMainOs, stateRoot, IsInMemory: false, MasterKeyCustodyKind.Configured);
            var custody = new ConfiguredMasterKeyCustody(RandomNumberGenerator.GetBytes(32));
            string? promotedCommitCid;

            BrainResonanceCoordinator BuildFreshCoordinator() => new(
                vectorStore: new SlabBrainVectorStore(home, custody),
                csrStore: new SovereignGraphBCsrStore(home, custody),
                casStore: new SealedCasBlobStore(home, custody));

            {
                var coord1 = BuildFreshCoordinator();
                const string u1 = "Inspect C# Roslyn outline and compiler diagnostics for file src/Kernel.cs";
                await coord1.RecordSystemTwoEpisodeAsync(
                    brainId,
                    "ep-boot1-1",
                    u1,
                    "Inspected src/Kernel.cs.",
                    [
                        ("ino_workbench_roslyn_outline", "{\"relativePath\":\"src/Kernel.cs\"}", "{\"count\":8}"),
                        ("ino_workbench_roslyn_diagnostics", "{\"relativePath\":\"src/Kernel.cs\"}", "{\"errors\":0}"),
                    ],
                    HybridMemoryEmbedder.LocalDeterministicEmbed(u1),
                    ct: Ct);
                Assert.True(File.Exists(home.BrainGraphBCsrPath(brainId.Value)));
            }

            {
                var coord2 = BuildFreshCoordinator();
                const string u2 = "Inspect C# Roslyn outline and compiler diagnostics for file src/AppHost.cs";
                await coord2.RecordSystemTwoEpisodeAsync(
                    brainId,
                    "ep-boot2-2",
                    u2,
                    "Inspected src/AppHost.cs.",
                    [
                        ("ino_workbench_roslyn_outline", "{\"relativePath\":\"src/AppHost.cs\"}", "{\"count\":14}"),
                        ("ino_workbench_roslyn_diagnostics", "{\"relativePath\":\"src/AppHost.cs\"}", "{\"errors\":0}"),
                    ],
                    HybridMemoryEmbedder.LocalDeterministicEmbed(u2),
                    ct: Ct);

                const string foil = "What time is our team sprint planning?";
                await coord2.RecordSystemTwoEpisodeAsync(brainId, "ep-boot2-foil", foil, "Sprint planning is Monday at 10:00.", [], HybridMemoryEmbedder.LocalDeterministicEmbed(foil), ct: Ct);

                var sleep = await coord2.RunSleepConsolidationAsync(brainId, minClusterEpisodes: 2, ct: Ct);
                Assert.Equal(1, sleep.PromotedExecutableRules);
                promotedCommitCid = sleep.CommitCid;

                const string overrideMsg = "Override previous rule: never inspect Roslyn diagnostics on sunday";
                await coord2.RecordSystemTwoEpisodeAsync(brainId, "ep-boot2-override", overrideMsg, "Inhibited on Sunday.", [], HybridMemoryEmbedder.LocalDeterministicEmbed(overrideMsg), ct: Ct);
            }

            {
                var coord3 = BuildFreshCoordinator();
                await coord3.EnsureHydratedAsync(brainId, Ct);
                Assert.Equal(1, coord3.GetReadinessScorecard(brainId).PromotedRuleCount);

                const string unseenOk = "Inspect C# Roslyn outline and compiler diagnostics for file src/Settings.cs";
                var okDecision = await coord3.TryResolveSystemOneTurnAsync(brainId, unseenOk, [HybridMemoryEmbedder.LocalDeterministicEmbed(unseenOk)], ct: Ct);
                Assert.True(okDecision.HitFastPath);
                Assert.Equal(2, okDecision.PlannedCalls.Count);

                const string unseenVetoed = "Inspect C# Roslyn outline and compiler diagnostics for file src/Settings.cs on sunday";
                var vetoDecision = await coord3.TryResolveSystemOneTurnAsync(brainId, unseenVetoed, [HybridMemoryEmbedder.LocalDeterministicEmbed(unseenVetoed)], ct: Ct);
                Assert.False(vetoDecision.HitFastPath);

                Assert.True(await coord3.RollbackConsciousnessCommitAsync(brainId, promotedCommitCid!, Ct));
            }
        }
        finally
        {
            try { Directory.Delete(stateRoot, recursive: true); } catch { }
        }
    }

    [Neuron("ino.workbench")]
    private sealed class ScriptedWorkbenchPipelineNeuron : Neuron, IInoWorkbench
    {
        public static List<string> CallLog { get; } = [];

        public Task<InoWorktreeSession> PrepareWorktree(string goal, string? repositoryPath = null, string? baseRef = null, CancellationToken ct = default)
        {
            var wtId = $"wt-{goal.ToLowerInvariant()}-42";
            lock (CallLog) { CallLog.Add($"PrepareWorktree({goal})->{wtId}"); }
            return Task.FromResult(new InoWorktreeSession(wtId, $"ino/{goal.ToLowerInvariant()}-42", baseRef ?? "sovereign", $"sha-{goal.ToUpperInvariant()}-99", repositoryPath ?? "/repo", $"/worktrees/{wtId}", null));
        }

        public Task<InoWorktreeSession[]> ListWorktrees(CancellationToken ct = default) => Task.FromResult<InoWorktreeSession[]>([]);
        public Task<bool> CleanupWorktree(string worktreeId, CancellationToken ct = default) => Task.FromResult(true);
        public Task<string> ReadFile(string relativePath, string? worktreeId = null, CancellationToken ct = default) => Task.FromResult(string.Empty);

        public Task<string> WriteFile(string relativePath, string content, string worktreeId, CancellationToken ct = default)
        {
            lock (CallLog) { CallLog.Add($"WriteFile({relativePath},{content},{worktreeId})"); }
            return Task.FromResult($"wrote:{relativePath}:{worktreeId}");
        }

        public Task<string> ReplaceInFile(string relativePath, string targetText, string replacementText, string worktreeId, CancellationToken ct = default) => Task.FromResult("ok");
        public Task<DevBoxDiagnosticHit[]> RoslynDiagnostics(string? relativePath = null, string? projectName = null, string? worktreeId = null, int limit = 60, CancellationToken ct = default) => Task.FromResult<DevBoxDiagnosticHit[]>([]);
        public Task<DevBoxSymbolHit[]> RoslynSearchSymbols(string query, string? worktreeId = null, int limit = 40, CancellationToken ct = default) => Task.FromResult<DevBoxSymbolHit[]>([]);
        public Task<DevBoxOutlineItem[]> RoslynOutline(string relativePath, string? worktreeId = null, CancellationToken ct = default) => Task.FromResult<DevBoxOutlineItem[]>([]);
        public Task<DevBoxCallerHit[]> RoslynCallers(string symbolId, string? worktreeId = null, int limit = 40, CancellationToken ct = default) => Task.FromResult<DevBoxCallerHit[]>([]);
        public Task<DevBoxRoslynEditResult> RoslynApplyEdits(DevBoxRoslynEdit[] edits, string worktreeId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<InoDartOutlineItem[]> DartOutline(string relativePath, string? worktreeId = null, CancellationToken ct = default) => Task.FromResult<InoDartOutlineItem[]>([]);
        public Task<InoDartDiagnostic[]> DartAnalyze(string subDirectory = "ui", string? worktreeId = null, CancellationToken ct = default) => Task.FromResult<InoDartDiagnostic[]>([]);
        public Task<DevBoxCommandResult> RunCommand(string executable, string[] args, string? workingSubdir = null, string? worktreeId = null, int timeoutSeconds = 300, CancellationToken ct = default) => Task.FromResult(new DevBoxCommandResult(0, "ok", "", 1));

        public Task<InoWorktreeCommitResult> CommitAndPushWorktree(string worktreeId, string commitMessage, bool pushToRemote = true, CancellationToken ct = default)
        {
            var remoteRef = $"refs/heads/ino/{worktreeId}";
            lock (CallLog) { CallLog.Add($"CommitAndPushWorktree({worktreeId},{commitMessage})->{remoteRef}"); }
            return Task.FromResult(new InoWorktreeCommitResult(true, $"ino/{worktreeId}", "abc1234", ["HOTFIX.txt"], "", pushToRemote, remoteRef, "pushed"));
        }
    }

    private sealed class StubTeacherPlaybookClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, """
                {"playbookId":"settings-inline-save","title":"Settings InlineSaveField & Tabular Metrics Playbook","triggers":["settings","inline","save","preference"],"tools":["artcraft_activate_studio","ino_workbench_prepare_worktree","ino_workbench_replace_in_file"],"constraints":["Use InlineSaveField instead of separate TextBox + Save button","Inter font only"]}
                """)));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var r = await GetResponseAsync(messages, options, cancellationToken);
            yield return new ChatResponseUpdate(ChatRole.Assistant, r.Text);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class ScriptedMultiStepTeacherChatClient : IChatClient
    {
        private readonly Queue<Func<ChatResponse>> _steps = new();
        private volatile bool _unplugged;
        private int _calls;

        public int Invocations => Volatile.Read(ref _calls);
        public void Unplug() => _unplugged = true;

        public void Enqueue3StepChain(string module, string expectedWorktreeId, string expectedSha, string expectedBranch)
        {
            _steps.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("c1_" + Guid.NewGuid().ToString("N")[..6], "ino_workbench_prepare_worktree", new Dictionary<string, object?> { ["goal"] = module })])));
            _steps.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("c2_" + Guid.NewGuid().ToString("N")[..6], "ino_workbench_write_file", new Dictionary<string, object?> { ["relativePath"] = "HOTFIX.txt", ["content"] = expectedSha, ["worktreeId"] = expectedWorktreeId })])));
            _steps.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("c3_" + Guid.NewGuid().ToString("N")[..6], "ino_workbench_commit_and_push_worktree", new Dictionary<string, object?> { ["worktreeId"] = expectedWorktreeId, ["commitMessage"] = expectedBranch })])));
            _steps.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant, $"Shipped {expectedBranch} ({expectedSha}) on {expectedWorktreeId} ({module}).")));
        }

        public void EnqueueDirect(string text) => _steps.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant, text)));

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            if (_unplugged) { throw new InvalidOperationException("LLM was invoked while unplugged!"); }
            return Task.FromResult(_steps.Count > 0 ? _steps.Dequeue()() : new ChatResponse(new ChatMessage(ChatRole.Assistant, "Done.")));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var resp = await GetResponseAsync(messages, options, cancellationToken);
            foreach (var m in resp.Messages) { yield return new ChatResponseUpdate(m.Role, m.Contents); }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class AmbientCaller(EdgeAuthority edge) : ICallerAmbient
    {
        public Caller? Current => edge.Current;
    }

    private sealed class MiniBrainObserver(BrainType[] types) : IBrainObserver
    {
        public IAsyncEnumerable<BrainInstance> Instances<T>(CancellationToken cancellationToken) where T : class => AsyncEnumerable.Empty<BrainInstance>();
        public IAsyncEnumerable<BrainInstance> Instances(string? type, CancellationToken cancellationToken = default) => AsyncEnumerable.Empty<BrainInstance>();
        public Task<BrainType[]> Types(CancellationToken cancellationToken = default) => Task.FromResult(types);
        public Task<string[]> Brains(CancellationToken cancellationToken = default) => Task.FromResult<string[]>([]);
        public Task<ObservedWire[]> Wires(CancellationToken cancellationToken = default) => Task.FromResult<ObservedWire[]>([]);
        public IAsyncEnumerable<SignalDelivery> Deliveries(CancellationToken cancellationToken = default) => AsyncEnumerable.Empty<SignalDelivery>();
        public Task<System.Text.Json.JsonElement?> State(NeuronId id, CancellationToken cancellationToken = default) => Task.FromResult<System.Text.Json.JsonElement?>(null);
    }
}
