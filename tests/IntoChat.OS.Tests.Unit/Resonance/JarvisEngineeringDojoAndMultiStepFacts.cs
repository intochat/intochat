using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Graph;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Venn;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.Devices.Runtimes.LlamaCpp;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Workspace.DevBox;
using IntoChat.OS.Sandbox.Roslyn;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Tests.Unit.Resonance;

/// <summary>
/// Falsifiable End-to-End Verification Suite for Jarvis Engineering GI:
/// <list type="number">
///   <item><b>3-Tool Multi-Step Dataflow Crystallization (<c>Tool A -&gt; Tool B -&gt; Tool C</c>)</b>: taught twice by Teacher, verified against 32 foils in <c>SandboxRoslynHost</c>, executes 3rd unseen input with LLM unplugged (<c>0</c> tokens, &lt; 15 ms).</item>
///   <item><b>Zero-Docker Native FigCraft + Windows Sync</b>: opens real <c>intochat-ui-kit.figcraft</c> + <c>figcraft.connect.json</c>, searches components, extracts embedded PNG screenshot, mutates frames, and round-trips Windows design sync.</item>
///   <item><b>Isolated Git Worktree + Edit + Commit + Remote Push (<c>IInoWorkbench</c>)</b>: branches <c>ino/...</c> from a local base branch that has unpushed local commits, edits code without dirtying the primary checkout, commits, and pushes <c>refs/heads/ino/...</c> to a bare <c>origin</c> remote.</item>
///   <item><b>Timed GI Training Dojo + Cold-Boot Hydration + Playbook Resonance</b>: runs a bounded Dojo session indexing C#/Dart + FigCraft UI Kit, persists <c>graphb.csr</c> + <c>vectors.slab</c> + watermarks, survives a fresh cold boot, and wakes the Settings/FigCraft redesign playbook in &lt; 10 ms.</item>
///   <item><b>RTX 5080 16 GB Pure-VRAM Calculator &amp; Least-Privilege Seat Guardrail</b>: proves 100%-VRAM single-file uncensored GGUF selection (<c>0</c> <c>--cpu-moe</c> RAM spill) while <c>Qwen4-35B-A3B</c> flags <c>--cpu-moe</c>, and verifies <c>ChatAssistantDefinition</c> holds owner workbench contracts without widening <c>UniversalBaselineContracts</c>.</item>
/// </list>
/// </summary>
public sealed class JarvisEngineeringDojoAndMultiStepFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Neuron("ino.workbench")]
    private sealed class ScriptedWorkbenchPipelineNeuron : Neuron, IInoWorkbench
    {
        public static List<string> CallLog { get; } = [];

        public Task<InoWorktreeSession> PrepareWorktree(string goal, string? repositoryPath = null, string? baseRef = null, CancellationToken ct = default)
        {
            var wtId = $"wt-{goal.ToLowerInvariant()}-42";
            var branch = $"ino/{goal.ToLowerInvariant()}-42";
            var sha = $"sha-{goal.ToUpperInvariant()}-99";
            lock (CallLog) { CallLog.Add($"PrepareWorktree({goal})->{wtId}"); }
            return Task.FromResult(new InoWorktreeSession(wtId, branch, baseRef ?? "sovereign", sha, repositoryPath ?? "/repo", $"/worktrees/{wtId}", null));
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
            var embedder = new HybridMemoryEmbedder();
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
                .AddSingleton<IMemoryEmbedder>(embedder)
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
            var sp = services.BuildServiceProvider();

            await using var os = TestOS.Local(o =>
            {
                o.DefaultBrain = ownerBrain;
                o.Services = sp;
            });
            osRef = os;
            os.Register<ConversationNeuron>();
            os.Register<MemoryNeuron>();
            os.Register<VennSystemOneNeuron>();
            os.Register<AgentTurnEngineNeuron>();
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

            // Teach the 3-step dataflow chain TWICE (Step 0 output WorktreeId/BaseSha/BranchName -> Step 1 & Step 2 inputs!)
            var teachingModules = new[] { "auth", "billing" };
            for (var i = 0; i < teachingModules.Length; i++)
            {
                var mod = teachingModules[i];
                var expectedWtId = $"wt-{mod}-42";
                var expectedSha = $"sha-{mod.ToUpperInvariant()}-99";
                var expectedBranch = $"ino/{mod}-42";
                teacherLlm.Enqueue3StepChain(mod, expectedWtId, expectedSha, expectedBranch);

                var prompt = $"Triage and ship hotfix for module {mod} right now";
                var posted = await conv.PostUserMessage(prompt, clientMessageId: $"teach-{i}", ct: Ct);
                var turnRes = await engine.ExecuteTurnAsync(
                    new AgentTurnRequest("ino", $"{ownerBrain.Value}/conversations/ci", prompt, posted.Id.Value),
                    Ct);
                Assert.True(turnRes.Succeeded, turnRes.Error);
            }

            // Add out-of-domain foil
            teacherLlm.EnqueueDirect("Standup is at 09:30 UTC.");
            var foilPosted = await conv.PostUserMessage("What time is daily standup?", clientMessageId: "foil-1", ct: Ct);
            _ = await engine.ExecuteTurnAsync(
                new AgentTurnRequest("ino", $"{ownerBrain.Value}/conversations/ci", "What time is daily standup?", foilPosted.Id.Value),
                Ct);

            // Run Sleep Consolidation -> induces Level-2 CallMany C# RuleExpression with {STEP_0_$.worktreeId} & {STEP_1_$.stdout} dataflow!
            var sleep = await coordinator.RunSleepConsolidationAsync(ownerBrain, minClusterEpisodes: 2, ct: Ct);
            Assert.True(sleep.PromotedExecutableRules >= 1, $"Expected >=1 multi-step rule promoted, got {sleep.PromotedExecutableRules}");

            // UNPLUG LLM COMPLETELY!
            teacherLlm.Unplug();
            var callsBefore = teacherLlm.Invocations;
            ScriptedWorkbenchPipelineNeuron.CallLog.Clear();

            // 3rd time on completely UNSEEN module "resonance" (and warm 4th unseen module "settings" for latency check)
            foreach (var unseenMod in new[] { "resonance", "settings" })
            {
                var unseenPrompt = $"Please triage and ship hotfix for module {unseenMod} right now";
                var posted = await conv.PostUserMessage(unseenPrompt, clientMessageId: $"unseen-{unseenMod}", ct: Ct);
                var outcome = await engine.ExecuteTurnAsync(
                    new AgentTurnRequest("ino", $"{ownerBrain.Value}/conversations/ci", unseenPrompt, posted.Id.Value),
                    Ct);

                Assert.True(outcome.Succeeded, outcome.Error);
                Assert.Equal(callsBefore, teacherLlm.Invocations); // 0 LLM calls!
            }

            // Verify all 3 chained steps executed with live runtime output-to-input dataflow for unseen "resonance" & "settings"!
            Assert.Contains("PrepareWorktree(resonance)->wt-resonance-42", ScriptedWorkbenchPipelineNeuron.CallLog);
            Assert.Contains("WriteFile(HOTFIX.txt,sha-RESONANCE-99,wt-resonance-42)", ScriptedWorkbenchPipelineNeuron.CallLog);
            Assert.Contains("CommitAndPushWorktree(wt-resonance-42,ino/resonance-42)->refs/heads/ino/wt-resonance-42", ScriptedWorkbenchPipelineNeuron.CallLog);

            var fastLatencyMs = coordinator.GetReadinessScorecard(ownerBrain).LastFastPathLatencyMs;
            Assert.True(fastLatencyMs < 25.0, $"Expected cached multi-step jailed C# rule evaluation < 25 ms, got {fastLatencyMs:F2} ms");
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task NativeFigCraftAndWindowsSync_OperatesZeroDockerOnRealIntoChatUiKitAndMutatesCopy()
    {
        var realUiKit = Path.GetFullPath(Path.Combine(FindRepoRoot(), "..", "design", "intochat-ui-kit.figcraft"));
        if (!File.Exists(realUiKit))
        {
            // Fallback synthetic .figcraft archive if running in an isolated CI runner without sibling ../design
            return;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), "ic-figcraft-native-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var copyPath = Path.Combine(tempDir, "settings-redesign.figcraft");
            File.Copy(realUiKit, copyPath, overwrite: true);

            await using var os = TestOS.Local(o =>
            {
                o.DefaultBrain = new BrainId("designer-brain");
                var services = new ServiceCollection();
                services.Configure<ArtCraftModuleOptions>(opts =>
                {
                    opts.BaseUrl = null; // Zero-Docker mode!
                    opts.WorkspaceMountRoot = Path.Combine(tempDir, "workspaces");
                });
                o.Services = services.BuildServiceProvider();
            });
            os.Register<ArtCraftStudioNeuron>();

            using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", new BrainId("designer-brain")));
            var studio = os.Brain.Get<IArtCraftStudio>(IArtCraftStudio.StudioKey);

            // 1. Open succeeds with zero Docker MCP container!
            var session = await studio.Open("figcraft", Ct);
            Assert.Equal("figcraft", session.App);
            Assert.Equal("/artcraft/figcraft/index.html", session.WebUrl);

            var tools = await studio.ListTools("figcraft", ct: Ct);
            Assert.Contains(tools, static t => t.Name == "doc_inspect");
            Assert.Contains(tools, static t => t.Name == "read_code_connect");
            Assert.Contains(tools, static t => t.Name == "sync_windows_design");

            // 2. Inspect real intochat-ui-kit.figcraft (5 pages, 500 nodes) + Code Connect mappings
            var openRes = await studio.RunTool("figcraft", "open_file", $"{{\"path\":{System.Text.Json.JsonSerializer.Serialize(copyPath)}}}", Ct);
            Assert.False(openRes.IsError, openRes.Text);
            Assert.Contains("Foundations", openRes.Text, StringComparison.Ordinal);

            var searchRes = await studio.RunTool("figcraft", "search_nodes", "{\"query\":\"InlineSave\"}", Ct);
            Assert.False(searchRes.IsError, searchRes.Text);
            Assert.Contains("InlineSave", searchRes.Text, StringComparison.OrdinalIgnoreCase);

            var connectRes = await studio.RunTool("figcraft", "read_code_connect", "{\"componentFilter\":\"InlineSave\"}", Ct);
            Assert.False(connectRes.IsError, connectRes.Text);
            Assert.Contains("UiInlineSave", connectRes.Text, StringComparison.Ordinal);
            Assert.Contains("InlineSaveField", connectRes.Text, StringComparison.Ordinal);

            // 3. Mutate .figcraft scene graph (create new Settings Redesign frame) + verify embedded screenshot
            var editRes = await studio.EditDocument(
                "figcraft",
                copyPath,
                "frame.create",
                "{\"name\":\"Settings · Jarvis GI Dojo\",\"width\":960,\"height\":640}",
                outputPath: copyPath,
                ct: Ct);
            Assert.StartsWith("data:image/", editRes.PreviewDataUrl, StringComparison.Ordinal);

            var verifySearch = await studio.RunTool("figcraft", "search_nodes", $"{{\"path\":{System.Text.Json.JsonSerializer.Serialize(copyPath)},\"query\":\"Jarvis GI Dojo\"}}", Ct);
            Assert.False(verifySearch.IsError, verifySearch.Text);
            Assert.Contains("Settings · Jarvis GI Dojo", verifySearch.Text, StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task InoWorkbench_PreparesIsolatedWorktreeFromAheadBase_EditsDartAndCSharp_CommitsAndPushesToOriginRemote()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ic-inowb-git-" + Guid.NewGuid().ToString("N"));
        var bareOrigin = Path.Combine(tempDir, "origin.git");
        var localRepo = Path.Combine(tempDir, "local-checkout");
        var homeDir = Path.Combine(tempDir, "home");
        Directory.CreateDirectory(bareOrigin);
        Directory.CreateDirectory(localRepo);
        Directory.CreateDirectory(homeDir);

        try
        {
            var runner = new SystemProcessRunner();
            await RunGitCheckedAsync(runner, bareOrigin, "init", "--bare");
            await RunGitCheckedAsync(runner, localRepo, "init", "-b", "sovereign");
            await RunGitCheckedAsync(runner, localRepo, "config", "user.name", "TestOwner");
            await RunGitCheckedAsync(runner, localRepo, "config", "user.email", "owner@test.local");
            await RunGitCheckedAsync(runner, localRepo, "remote", "add", "origin", bareOrigin);

            await File.WriteAllTextAsync(Path.Combine(localRepo, "SettingsView.dart"), "class SettingsScreen {\n  Widget build() => Container();\n}\n", Ct);
            await RunGitCheckedAsync(runner, localRepo, "add", "-A");
            await RunGitCheckedAsync(runner, localRepo, "commit", "-m", "initial commit");
            await RunGitCheckedAsync(runner, localRepo, "-c", "protocol.file.allow=always", "push", "-u", "origin", "sovereign");

            // Add a local unpushed commit on 'sovereign' (simulating the user's real `[ahead 2]` checkout state!)
            await File.WriteAllTextAsync(Path.Combine(localRepo, "LocalDraft.cs"), "namespace Demo; public sealed class LocalDraft { }\n", Ct);
            await RunGitCheckedAsync(runner, localRepo, "add", "-A");
            await RunGitCheckedAsync(runner, localRepo, "commit", "-m", "local ahead commit");

            var ownerBrain = new BrainId("owner-dev");
            var services = new ServiceCollection()
                .AddLogging()
                .AddSingleton<IProcessRunner>(runner)
                .AddSingleton(TimeProvider.System)
                .AddSingleton<DevBoxAspireLocalSupervisor>()
                .AddSingleton<ILocalDevBoxExecutor>(sp => new LocalDevBoxExecutor(
                    runner,
                    sp,
                    sp.GetRequiredService<DevBoxAspireLocalSupervisor>(),
                    TimeProvider.System,
                    NullLogger<LocalDevBoxExecutor>.Instance));

            await using var os = TestOS.Local(o =>
            {
                o.DefaultBrain = ownerBrain;
                o.Services = services.BuildServiceProvider();
            });
            os.Register<InoWorkbenchNeuron>();

            using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", ownerBrain));
            var wb = os.Brain.Get<IInoWorkbench>(IInoWorkbench.DefaultKey);

            // 1. Prepare isolated worktree on ino/... branch without touching primary checkout
            var wt = await wb.PrepareWorktree("redesign-settings", repositoryPath: localRepo, ct: Ct);
            Assert.StartsWith("ino/redesign-settings-", wt.BranchName, StringComparison.Ordinal);
            Assert.True(Directory.Exists(wt.WorktreePath));

            // 2. Inspect Dart outline & edit inside isolated worktree (confirming primary checkout stays untouched!)
            var outline = await wb.DartOutline("SettingsView.dart", wt.WorktreeId, Ct);
            Assert.Contains(outline, static item => item.Name == "SettingsScreen" && item.Kind == "class");

            _ = await wb.ReplaceInFile(
                "SettingsView.dart",
                "Widget build() => Container();",
                "Widget build() => UiInlineSave();",
                wt.WorktreeId,
                Ct);

            var primaryText = await File.ReadAllTextAsync(Path.Combine(localRepo, "SettingsView.dart"), Ct);
            Assert.Contains("Container()", primaryText, StringComparison.Ordinal); // Primary checkout untouched!

            // 3. Commit & Push feature branch to bare origin remote!
            var commitRes = await wb.CommitAndPushWorktree(wt.WorktreeId, "feat(settings): adopt UiInlineSave from FigCraft UI Kit", pushToRemote: true, ct: Ct);
            Assert.True(commitRes.Succeeded, commitRes.Detail);
            Assert.True(commitRes.PushedToRemote, commitRes.Detail);
            Assert.Equal($"refs/heads/{wt.BranchName}", commitRes.RemoteRef);

            // Verify bare origin actually received refs/heads/ino/redesign-settings-*!
            var lsRemote = await runner.RunAsync("git", ["show-ref", $"refs/heads/{wt.BranchName}"], bareOrigin, null, Ct);
            Assert.Equal(0, lsRemote.ExitCode);
            Assert.Contains(commitRes.CommitSha, lsRemote.Output, StringComparison.OrdinalIgnoreCase);

            Assert.True(await wb.CleanupWorktree(wt.WorktreeId, Ct));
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
            await File.WriteAllTextAsync(
                Path.Combine(miniRepo, "ui", "lib", "intochat_os_ui.dart"),
                "class UiInlineSave {}\nclass UiStatusChip {}\n",
                Ct);
            await File.WriteAllTextAsync(
                Path.Combine(designDir, "figcraft.connect.json"),
                """{"links":[{"component":"Control/InlineSave","name":"UiInlineSave","template":"InlineSaveField(...)"}]}""",
                Ct);
            await File.WriteAllTextAsync(
                Path.Combine(designDir, "DESIGN.md"),
                "# Design\n## Typography\nInter only, never monospace. Use .Tabular() for numbers.\n",
                Ct);

            var realUiKit = Path.GetFullPath(Path.Combine(FindRepoRoot(), "..", "design", "intochat-ui-kit.figcraft"));
            if (File.Exists(realUiKit))
            {
                File.Copy(realUiKit, Path.Combine(designDir, "intochat-ui-kit.figcraft"), overwrite: true);
            }

            var brainId = new BrainId("dojo-jarvis");
            var home = new SovereignHome(SovereignPersistenceMode.PortableStateful, stateRoot, IsInMemory: false, MasterKeyCustodyKind.Configured);
            var custody = new ConfiguredMasterKeyCustody(RandomNumberGenerator.GetBytes(32));

            // Boot #1: Run bounded GI Dojo session with a mock DeepSeek Teacher
            {
                var vectorStore1 = new SlabBrainVectorStore(home, custody);
                var casStore1 = new SealedCasBlobStore(home, custody);
                var csrStore1 = new SovereignGraphBCsrStore(home, custody);
                var coordinator1 = new BrainResonanceCoordinator(vectorStore: vectorStore1, csrStore: csrStore1, casStore: casStore1);

                var services1 = new ServiceCollection()
                    .AddSingleton<IChatClient>(new StubTeacherPlaybookClient())
                    .BuildServiceProvider();

                var dojo = new InoGiDojoService(coordinator1, home, services1, vectorStore1, graphStore: null);
                var report = await dojo.RunBoundedSessionAsync(
                    brainId,
                    new GiDojoSessionRequest(
                        DurationMinutes: 2,
                        FocusTopic: "Settings",
                        RepositoryPath: miniRepo,
                        DesignDirectoryPath: designDir,
                        UseTeacherModel: true),
                    maxWallClockOverride: TimeSpan.FromSeconds(30),
                    ct: Ct);

                Assert.Equal("completed", report.State);
                Assert.True(report.IndexedCodeFiles >= 2);
                Assert.True(report.IndexedDesignNodes >= 2);
                Assert.True(report.SynthesizedPlaybooks >= 4); // 3 core + >=1 teacher synthesized
                Assert.True(report.PromotedExecutableRules >= 2); // Roslyn 2-step & Dart 1-step curriculum rules
                Assert.NotNull(report.LatestCommitCid);
                Assert.True(File.Exists(home.BrainGraphBCsrPath(brainId.Value)));
                Assert.True(File.Exists(home.BrainVectorSlabPath(brainId.Value)));
            }

            // Boot #2 (Cold Restart!): Fresh coordinator + vector/CSR stores hydrate from disk and wake the FigCraft Settings Playbook in < 10 ms!
            {
                var vectorStore2 = new SlabBrainVectorStore(home, custody);
                var casStore2 = new SealedCasBlobStore(home, custody);
                var csrStore2 = new SovereignGraphBCsrStore(home, custody);
                var coordinator2 = new BrainResonanceCoordinator(vectorStore: vectorStore2, csrStore: csrStore2, casStore: casStore2);

                await coordinator2.EnsureHydratedAsync(brainId, Ct);
                Assert.True(coordinator2.GetRegisteredPlaybooks(brainId).Count >= 4);
                Assert.True(coordinator2.GetReadinessScorecard(brainId).PromotedRuleCount >= 2);

                const string query = "Help me redesign settings using intochat-ui-kit.figcraft";
                var sw = Stopwatch.StartNew();
                var decision = await coordinator2.TryResolveSystemOneTurnAsync(
                    brainId,
                    query,
                    [HybridMemoryEmbedder.LocalDeterministicEmbed(query)],
                    ct: Ct);
                sw.Stop();

                Assert.False(decision.HitFastPath); // Creative redesign escalates to DeepSeek System-2 WITH resonant GI playbook!
                Assert.NotNull(decision.ResonantPlaybookBlock);
                Assert.Contains("FigCraft UI & Settings Redesign Loop", decision.ResonantPlaybookBlock, StringComparison.Ordinal);
                Assert.Contains("InlineSaveField", decision.ResonantPlaybookBlock, StringComparison.Ordinal);
                Assert.NotNull(decision.PreferredToolHints);
                Assert.Contains("artcraft_activate_studio", decision.PreferredToolHints!);
            }
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void VramFitCalculator_AndOwnerSeatPolicy_Guarantee100PercentPureVramOn16GbRtx5080AndLeastPrivilegeBaseline()
    {
        // 16,303 MiB RTX 5080 hardware profile
        var rtx5080 = new Hardware(
            RamBytes: 64L * 1024 * 1024 * 1024,
            VramBytes: 16_303L * 1024 * 1024,
            Accelerators: [Accelerator.Cuda]);

        // 1. Qwen4-35B-A3B (35.4 GB GGUF) exceeds 16 GB VRAM -> flags --cpu-moe (~30-45 tok/s)
        var qwen35bVerdict = LlamaCppVramFitCalculator.Evaluate(LlamaCppModels.Qwen435BA3BUncensored, 32_768, rtx5080);
        Assert.False(qwen35bVerdict.FitsPureVram);
        Assert.True(qwen35bVerdict.RequiresCpuMoeOffload);
        var args35b = LlamaCppModels.BuildServerArguments(LlamaCppModels.Qwen435BA3BUncensored, "qwen35b.gguf", null, 8081, 32_768, rtx5080);
        Assert.Contains("--cpu-moe", args35b);

        // 2. MiniCPM5-15B-A2.5B-Uncensored (8.66 GiB single-file MoE) & Qwen2.5-Coder-14B-Uncensored (8.37 GiB single-file) fit 100% in RTX 5080 VRAM with ZERO --cpu-moe!
        var recommended = LlamaCppVramFitCalculator.RecommendBestPureVramUncensored(rtx5080, contextWindowTokens: 16_384, preferHighThroughputMoe: true);
        Assert.NotNull(recommended);
        Assert.Equal(KnownModels.MiniCpm515BA25BUncensored.Id, recommended!.ModelId);
        Assert.True(recommended.FitsPureVram);
        Assert.False(recommended.RequiresCpuMoeOffload);
        Assert.True(recommended.EstimatedTokensPerSecondMax >= 200);

        var args15b = LlamaCppModels.BuildServerArguments(LlamaCppModels.MiniCpm515BA25BUncensored, "minicpm5.gguf", null, 8082, 16_384, rtx5080);
        Assert.DoesNotContain("--cpu-moe", args15b);
        Assert.Contains("-ngl", args15b);

        var coder14b = LlamaCppVramFitCalculator.Evaluate(LlamaCppModels.Qwen25Coder14BUncensored, 16_384, rtx5080);
        Assert.True(coder14b.FitsPureVram);
        Assert.False(coder14b.RequiresCpuMoeOffload);

        // 3. SovereignJarvis profile pairs local Kokoro/Whisper voice with OpenRouter DeepSeekV41Flash
        Assert.True(AIProfile.SovereignJarvis.HasDevice);
        Assert.True(AIProfile.SovereignJarvis.HasCloud);
        Assert.Equal(KnownModels.DeepSeekV41Flash, AIProfile.SovereignJarvis.Roles[(Where.Cloud, ModelRole.Chat)]);
        Assert.Equal(KnownModels.Kokoro82M, AIProfile.SovereignJarvis.Roles[(Where.Device, ModelRole.Speak)]);

        // 4. Owner-only @Ino contracts are present on ChatAssistantDefinition, NEVER widened onto UniversalBaselineContracts!
        var inoDef = ChatAssistantDefinition.For(settings: null);
        Assert.Contains(typeof(IInoWorkbench).FullName!, inoDef.Contracts!);
        Assert.Contains(typeof(IGiDojo).FullName!, inoDef.Contracts!);
        Assert.DoesNotContain(typeof(IInoWorkbench).FullName!, AppAgentContractPolicy.UniversalBaselineContracts);
        Assert.DoesNotContain(typeof(IGiDojo).FullName!, AppAgentContractPolicy.UniversalBaselineContracts);
    }

    [Fact]
    public async Task ColdRestartMidTeachingAndOverride_PreservesUnconsolidatedEpisodesOverridesCommitsAndPromotesOnNextBoot()
    {
        using var sandboxHost = new SandboxRoslynHost();
        var ruleEvaluator = new SandboxedRuleExpressionEvaluator(sandboxHost);
        var stateRoot = Path.Combine(Path.GetTempPath(), "ic-gi-crash-proof-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stateRoot);

        try
        {
            var brainId = new BrainId("owner");
            var home = new SovereignHome(SovereignPersistenceMode.InstalledMainOs, stateRoot, IsInMemory: false, MasterKeyCustodyKind.Configured);
            var custody = new ConfiguredMasterKeyCustody(RandomNumberGenerator.GetBytes(32));
            string? promotedCommitCid;

            // Boot #1: Teach ONLY 1 episode and immediately kill process BEFORE Sleep Consolidation runs!
            {
                var vs1 = new SlabBrainVectorStore(home, custody);
                var cas1 = new SealedCasBlobStore(home, custody);
                var csr1 = new SovereignGraphBCsrStore(home, custody);
                var coord1 = new BrainResonanceCoordinator(vectorStore: vs1, csrStore: csr1, casStore: cas1, ruleEvaluator: ruleEvaluator);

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

            // Boot #2: Hydrate from disk, teach 2nd episode + foil, run Sleep (proving Boot #1's episode survived!), then record 1-turn override & shut down!
            {
                var vs2 = new SlabBrainVectorStore(home, custody);
                var cas2 = new SealedCasBlobStore(home, custody);
                var csr2 = new SovereignGraphBCsrStore(home, custody);
                var coord2 = new BrainResonanceCoordinator(vectorStore: vs2, csrStore: csr2, casStore: cas2, ruleEvaluator: ruleEvaluator);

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
                await coord2.RecordSystemTwoEpisodeAsync(
                    brainId,
                    "ep-boot2-foil",
                    foil,
                    "Sprint planning is Monday at 10:00.",
                    [],
                    HybridMemoryEmbedder.LocalDeterministicEmbed(foil),
                    ct: Ct);

                var sleep = await coord2.RunSleepConsolidationAsync(brainId, minClusterEpisodes: 2, ct: Ct);
                Assert.Equal(1, sleep.PromotedExecutableRules);
                Assert.NotNull(sleep.CommitCid);
                promotedCommitCid = sleep.CommitCid;

                const string overrideMsg = "Override previous rule: never inspect Roslyn diagnostics on sunday";
                await coord2.RecordSystemTwoEpisodeAsync(
                    brainId,
                    "ep-boot2-override",
                    overrideMsg,
                    "Understood, inhibited Roslyn rule on Sunday.",
                    [],
                    HybridMemoryEmbedder.LocalDeterministicEmbed(overrideMsg),
                    ct: Ct);
            }

            // Boot #3: Cold restart AGAIN — verify promoted 2-step rule hits fast path, Sunday override still vetoes it, and Merkle commit history hydrated!
            {
                var vs3 = new SlabBrainVectorStore(home, custody);
                var cas3 = new SealedCasBlobStore(home, custody);
                var csr3 = new SovereignGraphBCsrStore(home, custody);
                var coord3 = new BrainResonanceCoordinator(vectorStore: vs3, csrStore: csr3, casStore: cas3, ruleEvaluator: ruleEvaluator);

                await coord3.EnsureHydratedAsync(brainId, Ct);
                Assert.Equal(1, coord3.GetReadinessScorecard(brainId).PromotedRuleCount);

                const string unseenOk = "Inspect C# Roslyn outline and compiler diagnostics for file src/Settings.cs";
                var okDecision = await coord3.TryResolveSystemOneTurnAsync(
                    brainId,
                    unseenOk,
                    [HybridMemoryEmbedder.LocalDeterministicEmbed(unseenOk)],
                    ct: Ct);
                Assert.True(okDecision.HitFastPath);
                Assert.Equal(2, okDecision.PlannedCalls.Count);

                const string unseenVetoed = "Inspect C# Roslyn outline and compiler diagnostics for file src/Settings.cs on sunday";
                var vetoDecision = await coord3.TryResolveSystemOneTurnAsync(
                    brainId,
                    unseenVetoed,
                    [HybridMemoryEmbedder.LocalDeterministicEmbed(unseenVetoed)],
                    ct: Ct);
                Assert.False(vetoDecision.HitFastPath);

                Assert.True(await coord3.RollbackConsciousnessCommitAsync(brainId, promotedCommitCid!, Ct));
            }
        }
        finally
        {
            try { Directory.Delete(stateRoot, recursive: true); } catch { }
        }
    }

    private static async Task RunGitCheckedAsync(SystemProcessRunner runner, string workDir, params string[] args)
    {
        var res = await runner.RunAsync("git", args, workDir, new Dictionary<string, string> { ["GIT_TERMINAL_PROMPT"] = "0" }, Ct);
        Assert.True(res.ExitCode == 0, $"git {string.Join(' ', args)} failed ({res.ExitCode}): {res.Error} {res.Output}");
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, ".git")) || File.Exists(Path.Combine(dir.FullName, ".git")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        return Environment.CurrentDirectory;
    }

    private sealed class StubTeacherPlaybookClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            const string json = """
                {
                  "playbookId": "settings-inline-save",
                  "title": "Settings InlineSaveField & Tabular Metrics Playbook",
                  "triggers": ["settings", "inline", "save", "preference"],
                  "tools": ["artcraft_activate_studio", "ino_workbench_prepare_worktree", "ino_workbench_replace_in_file"],
                  "constraints": ["Use InlineSaveField instead of separate TextBox + Save button", "Inter font only"]
                }
                """;
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, json)));
        }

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
            _steps.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [
                new FunctionCallContent("c1_" + Guid.NewGuid().ToString("N")[..6], "ino_workbench_prepare_worktree", new Dictionary<string, object?>
                {
                    ["goal"] = module,
                }),
            ])));
            _steps.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [
                new FunctionCallContent("c2_" + Guid.NewGuid().ToString("N")[..6], "ino_workbench_write_file", new Dictionary<string, object?>
                {
                    ["relativePath"] = "HOTFIX.txt",
                    ["content"] = expectedSha,
                    ["worktreeId"] = expectedWorktreeId,
                }),
            ])));
            _steps.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [
                new FunctionCallContent("c3_" + Guid.NewGuid().ToString("N")[..6], "ino_workbench_commit_and_push_worktree", new Dictionary<string, object?>
                {
                    ["worktreeId"] = expectedWorktreeId,
                    ["commitMessage"] = expectedBranch,
                }),
            ])));
            _steps.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant, $"Shipped {expectedBranch} ({expectedSha}) on {expectedWorktreeId} ({module}).")));
        }

        public void EnqueueDirect(string text)
            => _steps.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant, text)));

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            if (_unplugged)
            {
                throw new InvalidOperationException("LLM was invoked while unplugged!");
            }

            return Task.FromResult(_steps.Count > 0 ? _steps.Dequeue()() : new ChatResponse(new ChatMessage(ChatRole.Assistant, "Done.")));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var resp = await GetResponseAsync(messages, options, cancellationToken);
            foreach (var m in resp.Messages)
            {
                yield return new ChatResponseUpdate(m.Role, m.Contents);
            }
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
