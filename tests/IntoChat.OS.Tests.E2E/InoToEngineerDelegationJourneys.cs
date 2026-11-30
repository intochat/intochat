using System.Diagnostics;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Confirmation;
using DigitalBrain.Flows;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Modules.UI;
using IntoChat.OS.Tests.Support;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using IntoChat.OS.Tests.Support.Fakes.AI;
using static IntoChat.OS.Tests.E2E.EngineerJourneyKit;

namespace IntoChat.OS.Tests.E2E;

/// <summary>
/// Live in-process OS end-to-end journey proving <c>app.ino</c> -&gt; <c>flow.engineer</c> delegation on the Engineer specialist:
/// 1. Ino starts a 2-worktree ContainerVolume run that requires plan ratification on a real Git repo + bare remote.
/// 2. The Architect + Critic planner drafts the plan; the run waits on <c>work</c> and refuses every edit until the person ratifies it.
/// 3. After ratification <c>@engineer</c> is seated on each candidate; its Roslyn AST edits compile in Release and
///    <see cref="ILiveVerifier"/> checks OpenTelemetry spans, <c>ITraceReader</c> and <see cref="IScreen"/> health before
///    <c>approval-gate</c>.
/// 4. Owner approval via <see cref="IConfirmationInbox"/> pushes the approved commit SHA to bare <c>origin</c> and cleans both worktrees.
/// </summary>
public sealed class InoToEngineerDelegationJourneys
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task InoDelegatesTwoWorktreeEngineerRunWithArchitectCriticPlanningLiveTelemetryAndOwnerApproval()
    {
        using var tempHome = new TestHome();
        try
        {
            await ExecuteDelegationJourneyAsync(tempHome.Path);
        }
        finally
        {
            ClearReadOnlyAttributes(tempHome.Path);
        }
    }

    private async Task ExecuteDelegationJourneyAsync(string homeRoot)
    {
        var (bareOrigin, sourceRepo, workTreeHome, volumeRoot) = SeedMathKit(homeRoot);
        var configuration = Configuration();
        var workTree = WorkTree(configuration, sourceRepo, bareOrigin, workTreeHome, volumeRoot);

        // After the person ratifies the plan, @engineer is seated on w1 and then on w2; each makes both Roslyn AST edits in its own
        // worktree and drives its candidate through every gate to request_approval.
        const string runId = "deleg01";
        var script = new EngineerSpecialistScript(runId).Read();
        foreach (var candidate in new[] { 0, 1 })
        {
            script.AddMember(candidate, CalculatorPath, "Calculator", "Subtract", "public static int Subtract(int a, int b) => a - b;")
                .AddMember(candidate, CalculatorPath, "Calculator", "Clamp", "public static int Clamp(int value, int min, int max) => value < min ? min : (value > max ? max : value);")
                .ShipsForApproval(candidate, "Added Subtract and Clamp to MathKit.Calculator.")
                .Done($"Candidate {candidate} adds Subtract and Clamp.");
        }

        var plannerPrompts = new List<string>();
        var inference = new ArchitectCriticModelInference(plannerPrompts);
        var roslyn = new WorktreeRoslynAnalyzer();
        using var liveVerifier = new EngineerLiveVerifier(configuration, sandboxes: new([FakeCandidateSandbox.Healthy()]));
        var calls = new ModelCalls();
        await using var services = Services(script, calls, s =>
        {
            s.AddSingleton(configuration);
            s.AddSingleton<IWorkTree>(workTree);
            s.AddSingleton<IModelInference>(inference);
            s.AddSingleton<IEngineerPlanner>(sp => new EngineerPlanner(sp));
            s.AddSingleton<IWorkspaceSandbox>(sp => new EngineerBuildVerifier(configuration, sp.GetRequiredService<IConfinedProcessRunner>()));
            s.AddSingleton<ILiveVerifier>(liveVerifier);
            s.AddSingleton<IWorktreeRoslyn>(roslyn);
        });

        await using var os = TestOS.Local(o => o.Services = services);
        var brain = new BrainId($"inodeleg-{Guid.NewGuid():N}");
        using var owner = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));

        os.RegisterEngineering(typeof(InoApp));

        // Verify Ino's live screen and agent persona expose the Engineer delegation handoff.
        var inoScreen = os.Get<IScreen>(new NeuronId(brain, "app.ino", "default"));
        Assert.NotNull(await inoScreen.Read());
        var personaDef = InoAgentDefinition.For(new UserSettingsState() with { DisplayName = "Owner", DefaultModel = "qwen2.5-coder:14b" });
        Assert.Contains(typeof(IFlows).FullName!, personaDef.Contracts);
        Assert.Contains(typeof(IEngineerRuns).FullName!, personaDef.Contracts);
        Assert.Contains("`engineer_runs_start_engineer_run`", personaDef.Instructions, StringComparison.Ordinal);

        // 1. Ino delegates a 2-worktree ContainerVolume IntoChat-Engineer run on behalf of the user.
        var flows = os.Get<IFlows>(IFlows.Key(brain.Value));
        var runs = os.Get<IEngineerRuns>(IEngineerRuns.Key(brain.Value));
        var studio = os.Get<IStudio>(new NeuronId(brain, "ino.studio", "ino/studio"));
        EngineerRunSummary started;
        using (os.Edge.Enter(os.Edge.Agent(new Actor.Person("owner", "owner"), brain, conversation: "main")))
        {
            started = await runs.StartEngineerRun(
                new EngineerDelegationRequest(
                    RepoSlug: "os",
                    Goal: "Add Subtract and Clamp helpers to Calculator",
                    ParallelInstances: 2,
                    Backend: "ContainerVolume",
                    RunId: runId,
                    RequirePlanRatification: true),
                Ct);
        }

        Assert.True(started.Ok, started.SummaryText);
        Assert.Equal($"{brain.Value}/{IEngineerRuns.EngineerFlow}/deleg01", started.FlowId);

        // 2. The run drafts its plan with the Architect + Critic planner and waits on 'work' for the person to ratify it. No seat is
        //    said anything and nothing may be written yet.
        var awaiting = await Until(os, runs, started.FlowId, static s => s.AwaitingPlanRatification, Ct);
        Assert.True(awaiting.AwaitingPlanRatification, $"Expected the run to wait for plan ratification, got {awaiting.Status} ({awaiting.CurrentStage}): {awaiting.SummaryText}");
        Assert.Equal(FlowStatus.Waiting, awaiting.Status);
        Assert.Equal("work", awaiting.CurrentStage);
        Assert.Empty(calls.All);

        // A person may call the run's tools directly, but the plan gate refuses any edit before ratification; Ino's conversation is
        // not one of the run's seats, so the workbench refuses it outright.
        var edits = os.Get<IWorktreeEdits>(NeuronId.Parse(started.FlowId));
        var beforeRatification = await Assert.ThrowsAnyAsync<Exception>(() => edits.WriteFile(0, CalculatorPath, "namespace MathKit;"));
        Assert.Contains("apps.engineer-plan-ratified", beforeRatification.ToString(), StringComparison.Ordinal);
        using (os.Edge.Enter(os.Edge.Agent(new Actor.Person("owner", "owner"), brain, conversation: "main")))
        {
            var foreign = await Assert.ThrowsAnyAsync<Exception>(() => os.Get<IEngineerWorkbench>(NeuronId.Parse(started.FlowId)).Commit(0, "not my run"));
            Assert.Contains("apps.engineer-run-own-conversation-calls", foreign.ToString(), StringComparison.Ordinal);
        }

        foreach (var inst in await Instances(os, started.FlowId))
        {
            var tree = inst.GetProperty("lease").GetProperty("treePath").GetString()!;
            Assert.Equal(Calculator.ReplaceLineEndings("\n"), File.ReadAllText(Path.Combine(tree, CalculatorPath)).ReplaceLineEndings("\n").TrimEnd());
        }

        _ = await runs.RatifyEngineerPlan(started.FlowId, ct: Ct);

        // 3. Ratified: both seats work in turn, Release build, OTel/Trace/IScreen live-verify, and the best candidate waits at approval-gate.
        var waiting = await UntilApprovalGate(os, runs, started.FlowId, Ct);
        Assert.True(
            waiting.Status == FlowStatus.Waiting && waiting.CurrentStage == "approval-gate",
            $"Expected delegated flow.engineer run to park at approval-gate, got {waiting.Status} ({waiting.CurrentStage}): {waiting.SummaryText}");
        script.Script.ShouldBeFinished();
        Assert.All(script.Results(EngineerSpecialistScript.Workbench + "request_approval"), static r => Assert.DoesNotContain("apps.engineer-", r, StringComparison.Ordinal));
        Assert.Equal(2, waiting.ParallelInstances);
        Assert.Equal("ContainerVolume", waiting.Backend);
        Assert.Equal($"app:engineer:{runId}:{waiting.WinningCommitSha}", waiting.ConfirmationPlanId);
        Assert.Contains($"neuron://{brain.Value}/apps/tasks#{started.FlowId}", waiting.EngineerAppUri, StringComparison.Ordinal);
        Assert.NotNull(waiting.RatifiedPlan);
        Assert.True(waiting.RatifiedPlan!.Ratified);
        Assert.Equal("owner", waiting.RatifiedPlan.RatifiedBy);

        // Verify distinct Architect and Critic model turns executed and refined the 2-task DAG.
        Assert.Equal(2, plannerPrompts.Count);
        Assert.Contains("ARCHITECT", plannerPrompts[0], StringComparison.Ordinal);
        Assert.Contains("CRITIC", plannerPrompts[1], StringComparison.Ordinal);
        Assert.Contains("Architect initial decomposition", plannerPrompts[1], StringComparison.Ordinal);

        Assert.NotNull(waiting.Plan);
        Assert.Equal(["t1-subtract", "t2-clamp"], waiting.Plan!.TopologicalOrder().Select(static t => t.Id));
        Assert.Contains(waiting.Plan.Transcript, static t => t.Role == "architect");
        Assert.Contains(waiting.Plan.Transcript, static t => t.Role == "critic");

        // Verify Ino's tool result card extraction & IStudio.ChangeStatus report the pending approval card cleanly.
        var toolResultJson = JsonSerializer.Serialize(waiting, JsonSerializerOptions.Web);
        var projectedCard = Assert.Single(InoCards.FromToolCalls(
        [
            new AgentToolCall("call-1", "neurons_call", "{}", toolResultJson, null),
        ]));
        Assert.Equal("approval", projectedCard.Kind);
        Assert.True(projectedCard.IsWaiting);

        var studioReport = await studio.ChangeStatus(started.FlowId, Ct);
        Assert.True(studioReport.Ok, studioReport.Text);
        Assert.NotNull(studioReport.Card);
        Assert.Equal("approval", studioReport.Card!.Kind);

        // Verify ILiveVerifier audited real OpenTelemetry spans, causal ITraceReader journal signals, and live IScreen health!
        var starter = os.Get<IFlowStarter>(NeuronId.Parse(started.FlowId));
        var headAtGate = await starter.Head();
        using (var gateDoc = JsonDocument.Parse(headAtGate.InnerJson))
        {
            var instances = gateDoc.RootElement.GetProperty("instances");
            Assert.Equal(2, instances.GetArrayLength());
            for (var idx = 0; idx < 2; idx++)
            {
                var inst = instances[idx];
                Assert.Equal("verified", inst.GetProperty("status").GetString());
                Assert.True(inst.GetProperty("build").GetProperty("succeeded").GetBoolean());
                var live = inst.GetProperty("live");
                Assert.True(live.GetProperty("succeeded").GetBoolean());
                Assert.Equal(0, live.GetProperty("errorSpanCount").GetInt32());
                Assert.Equal(0, live.GetProperty("errorLogCount").GetInt32());

                var probeNames = live.GetProperty("probes")
                    .EnumerateArray()
                    .Select(static p => (Name: p.GetProperty("name").GetString()!, Passed: p.GetProperty("passed").GetBoolean()))
                    .ToArray();
                // The candidate verifier owns live verification; its probes are the report's probes.
                Assert.Contains(probeNames, static p => p.Name == "candidate-health" && p.Passed);
                Assert.All(probeNames, static p => Assert.True(p.Passed, $"Probe '{p.Name}' failed."));

                var leaseTree = inst.GetProperty("lease").GetProperty("treePath").GetString()!;
                Assert.True(Directory.Exists(leaseTree), $"Worktree #{idx} must remain intact while parked at approval-gate.");
            }
        }

        // Nothing is pushed to bare origin before human approval.
        Assert.Equal(string.Empty, RunGit(bareOrigin, ["branch", "--list", "ino/*"]).Trim());

        // 4. Approve via IConfirmationInbox as the human owner: push verified commit SHA to bare origin & clean up both worktrees!
        var inbox = os.Get<IConfirmationInbox>(new NeuronId(brain, "runtime.confirmations", IConfirmations.ConfirmationsNeuronKey));
        var pendingItem = Assert.Single((await inbox.Read()).Pending, p => p.PlanId == waiting.ConfirmationPlanId);
        Assert.Equal(EngineerFlow.ConfirmationKind, pendingItem.Plan.Kind);
        await inbox.Resolve(waiting.ConfirmationPlanId!, approve: true);

        var completed = await UntilEnded(os, runs, started.FlowId, Ct);
        Assert.True(
            completed.Status == FlowStatus.Completed,
            $"Expected delegated flow.engineer run to complete after owner approval, got {completed.Status}: {completed.SummaryText}");
        Assert.Equal(EngineerFlow.Names, completed.CompletedStages);
        Assert.NotNull(completed.Card);
        Assert.Equal("engineer", completed.Card!.Kind);
        Assert.False(string.IsNullOrWhiteSpace(completed.WinningCommitSha));
        Assert.False(string.IsNullOrWhiteSpace(completed.PushedRef));

        // Verify bare remote received the exact SHA-bound winning commit with both Roslyn-authored methods.
        var remoteCommitSha = RunGit(bareOrigin, ["rev-parse", completed.PushedRef!]).Trim();
        Assert.Equal(completed.WinningCommitSha, remoteCommitSha);

        var committedSource = RunGit(bareOrigin, ["show", $"{remoteCommitSha}:modules/MathKit/Calculator.cs"]);
        Assert.Contains("public static int Subtract(int a, int b)", committedSource, StringComparison.Ordinal);
        Assert.Contains("public static int Clamp(int value, int min, int max)", committedSource, StringComparison.Ordinal);

        // Verify both parallel ContainerVolume worktree directories were cleaned up.
        using (var afterDoc = JsonDocument.Parse((await starter.Head()).InnerJson))
        {
            foreach (var inst in afterDoc.RootElement.GetProperty("instances").EnumerateArray())
            {
                var treePath = inst.GetProperty("lease").GetProperty("treePath").GetString()!;
                Assert.False(Directory.Exists(treePath), $"Worktree '{treePath}' must be cleaned up after publish.");
            }
        }

        // Verify SHA-bound receipt and clean confirmation inbox after completion.
        Assert.NotNull(completed.Receipt);
        Assert.Equal(completed.WinningCommitSha, completed.Receipt!.CommitSha);
        Assert.Empty((await inbox.Read()).Pending);
    }

    private sealed class ArchitectCriticModelInference(List<string> recordedPrompts) : IModelInference
    {
        public bool HasProfile(string name) => true;

        public Task<ModelDescriptor> Describe(ModelSelection? selection, ModelId? model, CancellationToken cancellationToken, string? brainId)
            => Task.FromResult(new ModelDescriptor(
                "Ollama",
                "qwen2.5-coder:14b",
                "default",
                "local",
                CapabilitySupport.Supported,
                CapabilitySupport.Unsupported,
                CapabilitySupport.Supported));

        public Task<InferenceResult> Generate(InferenceRequest request, ModelId? model, CancellationToken cancellationToken, string? brainId)
        {
            var combinedPrompt = string.Join("\n", request.Messages.SelectMany(static m => m.Content.OfType<AiText>()).Select(static t => t.Text));
            lock (recordedPrompts)
            {
                recordedPrompts.Add(combinedPrompt);
            }

            if (combinedPrompt.Contains("ARCHITECT", StringComparison.Ordinal))
            {
                const string architectJson = """
                    {
                      "goal": "Add Subtract and Clamp helpers to Calculator",
                      "architectureSummary": "Architect initial decomposition: add Subtract and Clamp on modules/MathKit/Calculator.cs.",
                      "tasks": [
                        {
                          "id": "t1-subtract",
                          "title": "Add Subtract helper via Roslyn AST",
                          "language": "csharp",
                          "targetFiles": ["modules/MathKit/Calculator.cs"],
                          "dependsOn": [],
                          "instructions": "Add public static int Subtract(int a, int b)"
                        }
                      ]
                    }
                    """;
                return Task.FromResult(new InferenceResult([new AiMessage("assistant", [new AiText(architectJson)])], "stop", null, null, "qwen2.5-coder:14b"));
            }

            const string criticJson = """
                {
                  "goal": "Add Subtract and Clamp helpers to Calculator",
                  "architectureSummary": "Partition Subtract and Clamp into sequential Roslyn AST edits across 2 isolated ContainerVolume worktrees.",
                  "criticReview": "Critic audited DDD invariants, file-count budget (1/5), Release TreatWarningsAsErrors compilation, and OTel/ITraceReader live probes.",
                  "transcript": [
                    { "speaker": "User", "role": "user", "perspective": "Goal & Scope", "message": "Add Subtract and Clamp helpers to Calculator" },
                    { "speaker": "Architect", "role": "architect", "perspective": "DDD & File Decomposition", "message": "Apply Roslyn AST edits to modules/MathKit/Calculator.cs across parallel worktrees." },
                    { "speaker": "Critic", "role": "critic", "perspective": "HouseRules & Edge-Case Critique", "message": "Enforce min/max ordering in Clamp, 0 compiler warnings, and SHA-bound owner approval." }
                  ],
                  "tasks": [
                    {
                      "id": "t1-subtract",
                      "title": "Add Subtract method via Roslyn AST",
                      "language": "csharp",
                      "targetFiles": ["modules/MathKit/Calculator.cs"],
                      "dependsOn": [],
                      "instructions": "Add Subtract(int a, int b)"
                    },
                    {
                      "id": "t2-clamp",
                      "title": "Add Clamp method via Roslyn AST",
                      "language": "csharp",
                      "targetFiles": ["modules/MathKit/Calculator.cs"],
                      "dependsOn": ["t1-subtract"],
                      "instructions": "Add Clamp(int value, int min, int max)"
                    }
                  ]
                }
                """;
            return Task.FromResult(new InferenceResult([new AiMessage("assistant", [new AiText(criticJson)])], "stop", null, null, "qwen2.5-coder:14b"));
        }

        public IAsyncEnumerable<InferenceUpdate> GenerateStreaming(InferenceRequest request, ModelId? model, CancellationToken cancellationToken, string? brainId)
            => throw new NotSupportedException();
    }
}
