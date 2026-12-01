using System.Diagnostics;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Confirmation;
using DigitalBrain.Flows;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Host.Execution;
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
/// Live in-process OS end-to-end dogfood journey exercising the unified 3-app loop:
/// <see cref="EngineerApp"/> (<c>app.engineer</c>), <see cref="EngineerFlow"/> (<c>flow.engineer</c>) with the scripted
/// <c>@engineer</c> specialist seated on each of <c>N = 2</c> isolated container-volume git worktrees, making real Roslyn AST
/// edits through <see cref="IWorktreeEdits"/> and passing the workbench's build, live and self-review gates,
/// <see cref="CreatorApp"/> (<c>app.creator</c>) causal signal time-travel (<see cref="CreatorReplay"/> + its state tab's <c>jsonTree</c>),
/// and owner SHA-bound confirmation pushing to a bare Git remote and cleaning both worktrees.
/// </summary>
public sealed class EngineerDogfoodJourneys
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UnifiedEngineerFlowAndCreatorTimeTravelDogfoodLoopPublishesTwoWorktreeRoslynChangeToBareRemote()
    {
        using var tempHome = new TestHome();
        try
        {
            await RunDogfoodLoopAsync(tempHome.Path);
        }
        finally
        {
            ClearReadOnlyAttributes(tempHome.Path);
        }
    }

    private async Task RunDogfoodLoopAsync(string homeRoot)
    {
        var (bareOrigin, sourceRepo, workTreeHome, volumeRoot) = EngineerJourneyKit.SeedMathKit(homeRoot);
        var configuration = EngineerJourneyKit.Configuration();
        var workTree = EngineerJourneyKit.WorkTree(configuration, sourceRepo, bareOrigin, workTreeHome, volumeRoot);

        var confinedInvocations = new List<ConfinementSpec>();
        var auditedRunner = new AuditingConfinedRunner(ConfinedProcessRunners.ForCurrentPlatform(), confinedInvocations);
        var roslyn = new WorktreeRoslynAnalyzer();

        // The @engineer seats, one after the other: each reads its worktree's symbols, makes both Roslyn AST edits, then commits,
        // builds, verifies live, self-reviews and asks for approval. w1 first tries to ask for approval with nothing committed.
        const string runId = "dogfood01";
        var script = new EngineerSpecialistScript(runId);
        script.Read().RequestApproval(0);
        foreach (var candidate in new[] { 0, 1 })
        {
            script.Call(EngineerSpecialistScript.Worktree + "roslyn_symbols", new { key = runId, candidate, filter = "Calculator" })
                .AddMember(candidate, EngineerJourneyKit.CalculatorPath, "Calculator", "Subtract", "public static int Subtract(int a, int b) => a - b;")
                .AddMember(candidate, EngineerJourneyKit.CalculatorPath, "Calculator", "Clamp", "public static int Clamp(int value, int min, int max) => value < min ? min : (value > max ? max : value);")
                .ShipsForApproval(candidate, "Added Subtract and Clamp to MathKit.Calculator with Roslyn AST edits.")
                .Done($"Candidate {candidate} adds Subtract and Clamp.");
        }

        var calls = new EngineerJourneyKit.ModelCalls();
        await using var services = EngineerJourneyKit.Services(script, calls, s =>
        {
            s.AddSingleton(configuration);
            s.AddSingleton<IWorkTree>(workTree);
            s.AddSingleton<IEngineerPlanner>(new DogfoodPlanner());
            s.AddSingleton<IConfinedProcessRunner>(auditedRunner);
            s.AddSingleton<IWorkspaceSandbox>(sp => new EngineerBuildVerifier(configuration, sp.GetRequiredService<IConfinedProcessRunner>()));
            s.AddSingleton<ILiveVerifier>(_ => new EngineerLiveVerifier(configuration, sandboxes: new([FakeCandidateSandbox.Healthy()])));
            s.AddSingleton<IWorktreeRoslyn>(roslyn);
        });

        await using var os = TestOS.Local(o => o.Services = services);
        var brain = new BrainId($"dogfood-{Guid.NewGuid():N}");
        using var owner = os.Edge.Enter(DigitalBrain.Testing.TestCallers.Stand(os.Edge.Person("owner", "owner", brain), DigitalBrain.Access.Standing.Owner));
        os.RegisterEngineering(typeof(CreatorApp));

        // 1. Launch a real 2-worktree ContainerVolume flow.engineer run via IEngineerRuns.
        var runs = os.Get<IEngineerRuns>(IEngineerRuns.Key(brain.Value));
        var started = await runs.StartEngineerRun(new EngineerDelegationRequest(
            RepoSlug: "os",
            Goal: "Add Subtract and Clamp helpers to Calculator",
            ParallelInstances: 2,
            Backend: "ContainerVolume",
            RunId: runId), Ct);
        Assert.True(started.Ok, started.SummaryText);
        await os.Idle();

        var flows = os.Get<IFlows>(IFlows.Key(brain.Value));
        var flowId = started.FlowId;

        // 2. The run seats @engineer on w1, then w2; each seat drives its candidate to request_approval, then the best-ranked ready
        //    candidate waits at approval-gate.
        FlowView? waiting = null;
        for (var poll = 0; poll < 160; poll++)
        {
            await os.Idle();
            var snapshot = await flows.Read(flowId, Ct);
            if (snapshot is { Status: FlowStatus.Waiting or FlowStatus.Failed or FlowStatus.Completed })
            {
                waiting = snapshot;
                break;
            }

            await Task.Delay(50, Ct);
        }

        Assert.NotNull(waiting);
        Assert.True(
            waiting!.Status == FlowStatus.Waiting,
            $"Expected flow.engineer to park at approval-gate, got {waiting.Status}: {waiting.Detail}");
        Assert.Equal("approval-gate", waiting.WaitingStep);
        Assert.NotNull(waiting.ConfirmationPlanId);
        Assert.StartsWith($"app:engineer:{runId}:", waiting.ConfirmationPlanId!, StringComparison.Ordinal);

        // Out of order is refused and changes nothing: approval before any commit names the commit gate.
        EngineerJourneyKit.AssertRefused(script.Results(EngineerSpecialistScript.Workbench + "request_approval")[0], EngineerJourneyKit.Gate.CandidateCommitted);
        Assert.All(script.Results(EngineerSpecialistScript.Worktree + "roslyn_symbols"), static r => Assert.Contains("Calculator", r, StringComparison.Ordinal));
        script.Script.ShouldBeFinished();

        // Each seat talked on its own run conversation, and each candidate's approval request was accepted.
        var approvals = script.Results(EngineerSpecialistScript.Workbench + "request_approval");
        Assert.Equal(3, approvals.Count);
        Assert.All(approvals.Skip(1), EngineerJourneyKit.AssertAccepted);

        // Verify both parallel ContainerVolume worktrees compiled MathKit.csproj in Release through the confined runner and passed Roslyn + Live checks.
        var starter = os.Get<IFlowStarter>(NeuronId.Parse(flowId));
        var headAtGate = await starter.Head();
        using (var gateDoc = JsonDocument.Parse(headAtGate.InnerJson))
        {
            var instances = gateDoc.RootElement.GetProperty("instances");
            Assert.Equal(2, instances.GetArrayLength());
            for (var idx = 0; idx < 2; idx++)
            {
                var inst = instances[idx];
                // Every candidate passed its gates and its seat asked for approval: the run marked it ready.
                Assert.Equal("ready", inst.GetProperty("status").GetString());
                Assert.True(inst.GetProperty("build").GetProperty("succeeded").GetBoolean());
                Assert.True(inst.GetProperty("build").GetProperty("dotnetBuildPassed").GetBoolean());
                Assert.Equal(0, inst.GetProperty("build").GetProperty("warningCount").GetInt32());
                Assert.Equal(0, inst.GetProperty("build").GetProperty("errorCount").GetInt32());
                Assert.True(inst.GetProperty("live").GetProperty("succeeded").GetBoolean());

                var leaseTree = inst.GetProperty("lease").GetProperty("treePath").GetString()!;
                Assert.True(Directory.Exists(leaseTree), $"Worktree #{idx} must exist while waiting at approval-gate.");
            }
        }

        Assert.True(confinedInvocations.Count >= 2, $"Expected the confined runner to execute dotnet build for both parallel worktrees; got {confinedInvocations.Count}.");
        Assert.All(confinedInvocations, static spec =>
        {
            Assert.Equal("dotnet", Path.GetFileNameWithoutExtension(spec.ExecutablePath));
            Assert.Contains(spec.Arguments, static a => a.Replace('\\', '/').EndsWith("modules/MathKit/MathKit.csproj", StringComparison.Ordinal));
        });

        // Nothing is pushed to bare origin before the human owner approves the SHA-bound plan.
        Assert.Equal(string.Empty, RunGit(bareOrigin, ["branch", "--list", "ino/*"]).Trim());

        // 3. Open app.creator in the SAME brain, inspect the live flow & causal signal trace, and time-travel with CreatorReplay + its state tab!
        var creatorId = new NeuronId(brain, "app.creator", "default");
        var creatorScreen = os.Get<IScreen>(creatorId);
        await creatorScreen.Request(new CreatorOpen());
        await creatorScreen.Request(new CreatorRun(flowId));
        await os.Idle();

        var creatorView = await creatorScreen.Read();
        Assert.NotNull(creatorView);
        var creatorViewRaw = creatorView!.View.GetRawText();
        Assert.Contains(flowId, creatorViewRaw, StringComparison.Ordinal);
        Assert.Contains("Add Subtract and Clamp helpers to Calculator", creatorViewRaw, StringComparison.Ordinal);

        await creatorScreen.Request(new CreatorTrace(waiting.TraceId));
        await os.Idle();

        // The replay slider and the signals table are control.* children: their props sit on the child nodes of Creator's published view.
        var tracedView = (await creatorScreen.Read())!.View;
        var maxStep = ChildProps(tracedView, CreatorView.ReplaySliderKey).GetProperty("max").GetDouble();
        Assert.True(maxStep >= 2, $"Expected multiple causal flow signals on Creator timeline; got max={maxStep}.");
        Assert.True(ChildProps(tracedView, CreatorView.InspectorSignalsKey).GetProperty("rows").GetArrayLength() >= 2);

        // Step to First event -> Next event -> Previous event -> Last event on the state tab, verifying its jsonTree node updates live!
        await creatorScreen.Request(new CreatorSelect("tab:state"));
        await creatorScreen.Request(new CreatorReplay("first"));
        await os.Idle();
        var gridAtFirst = await StateTree(creatorScreen);
        Assert.StartsWith("State · Event 1 / ", gridAtFirst.Title, StringComparison.Ordinal);
        Assert.Contains("\"eventIndex\":1", gridAtFirst.Json, StringComparison.Ordinal);

        await creatorScreen.Request(new CreatorReplay("next"));
        await os.Idle();
        var gridAtSecond = await StateTree(creatorScreen);
        Assert.StartsWith("State · Event 2 / ", gridAtSecond.Title, StringComparison.Ordinal);
        Assert.Contains("\"eventIndex\":2", gridAtSecond.Json, StringComparison.Ordinal);
        Assert.NotEqual(gridAtFirst.Json, gridAtSecond.Json);

        await creatorScreen.Request(new CreatorReplay("prev"));
        await os.Idle();
        Assert.Equal(gridAtFirst, await StateTree(creatorScreen));

        await creatorScreen.Request(new CreatorReplay("last"));
        await os.Idle();
        var gridAtLast = await StateTree(creatorScreen);
        Assert.Contains("/", gridAtLast.Title, StringComparison.Ordinal);
        Assert.NotEqual(gridAtFirst.Json, gridAtLast.Json);

        // 4. Approve the SHA-bound confirmation gate as the brain owner, advance push -> pr -> clean, and verify bare remote + cleanup!
        var inbox = os.Get<IConfirmationInbox>(new NeuronId(brain, "runtime.confirmations", IConfirmations.ConfirmationsNeuronKey));
        var pendingItem = Assert.Single((await inbox.Read()).Pending, p => p.PlanId == waiting.ConfirmationPlanId);
        Assert.Equal(EngineerFlow.ConfirmationKind, pendingItem.Plan.Kind);
        await inbox.Resolve(waiting.ConfirmationPlanId!, approve: true);

        FlowView? completed = null;
        for (var poll = 0; poll < 160; poll++)
        {
            await os.Idle();
            var snapshot = await flows.Read(flowId, Ct);
            if (snapshot is { Status: FlowStatus.Completed or FlowStatus.Failed })
            {
                completed = snapshot;
                break;
            }

            await Task.Delay(50, Ct);
        }

        Assert.NotNull(completed);
        Assert.True(
            completed!.Status == FlowStatus.Completed,
            $"Expected flow.engineer to complete after owner approval, got {completed.Status}: {completed.Detail}");
        Assert.Equal(EngineerFlow.Names, completed.Done);

        var headAfter = await starter.Head();
        using var afterDoc = JsonDocument.Parse(headAfter.InnerJson);
        var rootAfter = afterDoc.RootElement;
        Assert.Equal("owner", rootAfter.GetProperty("approval").GetProperty("approvedBy").GetString());
        Assert.True(rootAfter.GetProperty("publication").GetProperty("pullRequestCompleted").GetBoolean());
        Assert.True(rootAfter.GetProperty("publication").GetProperty("cleaned").GetBoolean());

        var pushedRef = rootAfter.GetProperty("publication").GetProperty("pushedRef").GetString()!;
        var selectedIdx = rootAfter.GetProperty("selectedInstanceIndex").GetInt32();
        var instancesAfter = rootAfter.GetProperty("instances");
        string? expectedWinningSha = null;

        for (var idx = 0; idx < instancesAfter.GetArrayLength(); idx++)
        {
            var inst = instancesAfter[idx];
            var treePath = inst.GetProperty("lease").GetProperty("treePath").GetString()!;
            Assert.False(Directory.Exists(treePath), $"Parallel worktree #{idx} ('{treePath}') must be cleaned up after publish.");
            if (inst.GetProperty("instanceIndex").GetInt32() == selectedIdx)
            {
                expectedWinningSha = inst.GetProperty("commit").GetProperty("commit").GetString();
            }
        }

        Assert.False(string.IsNullOrWhiteSpace(expectedWinningSha));
        var remoteCommitSha = RunGit(bareOrigin, ["rev-parse", pushedRef]).Trim();
        Assert.Equal(expectedWinningSha, remoteCommitSha);

        var committedSource = RunGit(bareOrigin, ["show", $"{remoteCommitSha}:modules/MathKit/Calculator.cs"]);
        Assert.Contains("public static int Subtract(int a, int b)", committedSource, StringComparison.Ordinal);
        Assert.Contains("public static int Clamp(int value, int min, int max)", committedSource, StringComparison.Ordinal);

        // Sync CreatorApp after completion and verify SHA-bound receipt.
        await creatorScreen.Request(new CreatorOpen());
        await os.Idle();
        var finalSummary = await runs.InspectEngineerRun(flowId, Ct);
        Assert.NotNull(finalSummary.Receipt);
        Assert.Equal(expectedWinningSha, finalSummary.Receipt!.CommitSha);
        Assert.Empty(await inbox.Read() is var finalInbox ? finalInbox.Pending : []);
    }

    // The props Creator or Engineer drew on its child `key` in a published view.
    private static JsonElement ChildProps(JsonElement view, string key)
        => Nodes(view).Single(n => n.TryGetProperty("kind", out var kind) && kind.GetString() == "neuronRef"
            && n.GetProperty("refKind").GetString() == "child" && n.GetProperty("neuronUri").GetString()!.EndsWith("/" + key, StringComparison.Ordinal))
            .GetProperty("props");

    // The title and JSON of the jsonTree node Creator's state tab draws.
    private static async Task<(string Title, string Json)> StateTree(IScreen creator)
    {
        var tree = Nodes((await creator.Read())!.View).Single(n => n.TryGetProperty("kind", out var kind) && kind.GetString() == "jsonTree");
        return (tree.GetProperty("title").GetString()!, tree.GetProperty("json").GetString()!);
    }

    private static IEnumerable<JsonElement> Nodes(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => [element, .. element.EnumerateObject().SelectMany(property => Nodes(property.Value))],
        JsonValueKind.Array => element.EnumerateArray().SelectMany(Nodes),
        _ => [],
    };

    // The run drafts its plan here: one slice owning Calculator.cs, so both Roslyn edits stay inside it.
    private sealed class DogfoodPlanner : IEngineerPlanner
    {
        public Task<EngineerTaskPlan> PlanAsync(
            string repositoryId,
            string goal,
            IReadOnlyList<string> allowedExtensions,
            int maxChangedFiles,
            CancellationToken ct = default)
            => Task.FromResult(new EngineerTaskPlan(
                Goal: goal,
                ArchitectureSummary: "Add Subtract and Clamp to MathKit.Calculator with Roslyn AST edits in isolated container-volume worktrees.",
                CriticReview: "Zero Roslyn diagnostics, zero Release compiler warnings, and SHA-bound owner approval.",
                Transcript: [new("User", "user", "Goal", goal)],
                Tasks: [new("t1-calculator", "Add Subtract and Clamp", "csharp", [EngineerJourneyKit.CalculatorPath], [], "Add Subtract and Clamp")]));
    }

    // Every build the verifier starts goes through the Host confinement seam with no network.
    private sealed class AuditingConfinedRunner(IConfinedProcessRunner inner, List<ConfinementSpec> sink) : IConfinedProcessRunner
    {
        public Task<ConfinedProcessResult> RunAsync(ConfinementSpec spec, CancellationToken cancellationToken = default)
        {
            Assert.Equal(NetworkPolicy.None, spec.Network);
            lock (sink)
            {
                sink.Add(spec);
            }

            return inner.RunAsync(spec, cancellationToken);
        }

        public ConfinedProcessSession StartSession(ConfinementSpec spec) => inner.StartSession(spec);
    }
}
