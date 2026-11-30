using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Flows;
using DigitalBrain.Rules;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using IntoChat.OS.Tests.Support.Fakes.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Flows;

// An engineering run end to end on TestOS, worked by the scripted Engineer specialist on one seat per candidate: N worktrees, the
// tournament and the SHA-bound approval, the plan the specialist drafts or a person ratifies, ratified cleanup targets, the
// session journal and AST-safe repairs. What used to be the nine-stage pipeline's facts, on the specialist path.
public sealed class EngineerSpecialistRunFacts : IDisposable
{
    private const string Calculator = "code/Calculator.cs";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "intochat-engineer-run-" + Guid.NewGuid().ToString("N")[..8]);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        try
        {
            if (!Directory.Exists(_root)) { return; }
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            {
                try { File.SetAttributes(file, FileAttributes.Normal); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }

            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string Multiply(int candidate) => EngineerSpecialistHost.Calculator($"    // Candidate {candidate + 1}\n    public static int Multiply(int a, int b) => a * b;");

    private static string Subtracting(int candidate) => EngineerSpecialistHost.Calculator($"    // Candidate {candidate + 1}\n    public static int Multiply(int a, int b) => a - b;");

    // Red while Multiply subtracts.
    private static EngineerSpecialistHost.GreenBuild RedWhileSubtracting() => new()
    {
        Fails = static tree => File.ReadAllText(Path.Combine(tree, "code", "Calculator.cs")).Contains("=> a - b", StringComparison.Ordinal),
    };

    private static EngineerSpecialistScript EachCandidateImplements(string runKey, int candidates)
    {
        var script = new EngineerSpecialistScript(runKey);
        for (var candidate = 0; candidate < candidates; candidate++)
        {
            script.Implements(candidate, Calculator, Multiply(candidate), $"Added Multiply on candidate {candidate + 1}.").Done();
        }

        return script;
    }

    [Fact]
    public async Task TwoCandidatesAreWorkedInTheirOwnWorktreesAndOnlyThePersonApprovedCommitIsPublished()
    {
        var (bareOrigin, _, workTree) = EngineerSpecialistHost.Repository(Path.Combine(_root, "e2e"), WorkTreeBackendKind.ContainerVolume);
        var script = EachCandidateImplements("engflow01", 2);
        var build = new EngineerSpecialistHost.GreenBuild();
        var live = new EngineerSpecialistHost.GreenLive();
        await using var host = EngineerSpecialistHost.Start(script, new(workTree, build, live));

        var flowId = await host.Start("Add Multiply to Calculator", candidates: 2, backend: "ContainerVolume");
        var waiting = await host.Settled(flowId);

        Assert.True(waiting is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.ApprovalGate }, host.Describe(waiting));
        script.Script.ShouldBeFinished();
        Assert.StartsWith("app:engineer:engflow01:", waiting.ConfirmationPlanId, StringComparison.Ordinal);

        // Two seats, two worktrees, two commits; each passed build, live and self-review for its own head, and nothing is pushed.
        var before = await host.Run(flowId);
        Assert.Equal(2, before.Instances.Length);
        Assert.NotEqual(before.Instances[0].Lease!.TreePath, before.Instances[1].Lease!.TreePath);
        Assert.NotEqual(before.Instances[0].Commit!.Commit, before.Instances[1].Commit!.Commit);
        Assert.All(before.Instances, static instance =>
        {
            Assert.Equal(EngineerSpecialist.Ready, instance.Status);
            Assert.True(instance.Build?.Succeeded);
            Assert.True(instance.Live?.Succeeded);
            Assert.False(instance.SelfReview?.HasBlocking);
        });
        Assert.Equal(2, build.Calls);
        Assert.Equal(2, live.Calls);
        Assert.Equal(2, before.SeatRunIds.Length);
        Assert.All(before.SeatRunIds, static id => Assert.NotEmpty(id));
        Assert.Equal("", EngineerSpecialistHost.Git(bareOrigin, "branch", "--list", "ino/*").Trim());
        Assert.EndsWith(":" + before.SelectedInstance!.Commit!.Commit.Value, waiting.ConfirmationPlanId, StringComparison.Ordinal);

        await host.Inbox.Resolve(waiting.ConfirmationPlanId!, approve: true);
        var completed = await host.Settled(flowId);

        Assert.True(completed.Status == FlowStatus.Completed, host.Describe(completed));
        Assert.Equal(EngineerFlow.Names, completed.Done);
        var after = await host.Run(flowId);
        var winner = after.SelectedInstance!;
        Assert.Equal("owner", after.Approval?.ApprovedBy);
        Assert.Equal($"refs/heads/{winner.Lease!.BranchName}", after.Publication?.PushedRef);
        Assert.True(after.Publication?.PullRequestCompleted);
        Assert.True(after.Publication?.Cleaned);
        Assert.All(after.Instances, static i => Assert.False(Directory.Exists(i.Lease!.TreePath)));
        Assert.Equal(winner.Commit!.Commit.Value, EngineerSpecialistHost.Git(bareOrigin, "rev-parse", after.Publication!.PushedRef!).Trim());
    }

    [Fact]
    public async Task AnAgentDelegatesARunAndTheRunsDoorAndTheStudioInspectItAtTheApprovalGate()
    {
        var (_, _, workTree) = EngineerSpecialistHost.Repository(Path.Combine(_root, "delegate"), WorkTreeBackendKind.ContainerVolume);
        var script = EachCandidateImplements("inodeleg01", 2);
        await using var host = EngineerSpecialistHost.Start(script, new(workTree, new EngineerSpecialistHost.GreenBuild(), new EngineerSpecialistHost.GreenLive()));
        var brain = EngineerSpecialistHost.Brain;

        EngineerRunSummary started;
        using (host.Os.Edge.Enter(host.Os.Edge.Agent(new Actor.Person("owner", "owner"), brain)))
        {
            started = await host.Runs.StartEngineerRun(
                new EngineerDelegationRequest(RepoSlug: "os", Goal: "Add Multiply via Ino delegation", ParallelInstances: 2, Backend: "ContainerVolume", RunId: "inodeleg01"),
                Ct);
        }

        Assert.True(started.Ok, started.SummaryText);
        Assert.Equal("owner/flow.engineer/inodeleg01", started.FlowId);
        var waiting = await host.Settled(started.FlowId);
        Assert.True(waiting is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.ApprovalGate }, host.Describe(waiting));

        var summary = await host.Runs.InspectEngineerRun(started.FlowId, Ct);
        Assert.Equal(FlowStatus.Waiting, summary.Status);
        Assert.Equal(EngineerFlow.ApprovalGate, summary.CurrentStage);
        Assert.Equal(2, summary.ParallelInstances);
        Assert.Equal("ContainerVolume", summary.Backend);
        Assert.Equal(2, summary.Instances.Length);
        Assert.Equal(waiting.ConfirmationPlanId, summary.ConfirmationPlanId);
        Assert.NotNull(summary.Card);
        Assert.Equal("approval", summary.Card!.Kind);
        Assert.Contains("neuron://owner/apps/tasks#owner/flow.engineer/inodeleg01", summary.EngineerAppUri, StringComparison.Ordinal);

        var studio = host.Os.Get<IStudio>(new NeuronId(brain, "ino.studio", "ino/studio"));
        var status = await studio.ChangeStatus("inodeleg01", Ct);
        Assert.True(status.Ok, status.Text);
        Assert.Equal("approval", status.Card!.Kind);
        await host.Flows.Cancel(started.FlowId, "test cleanup", Ct);
    }

    [Fact]
    public async Task WhenOneCandidateIsRedThePassingOneIsOfferedAndTheRedOneCannotBePromoted()
    {
        var (_, _, workTree) = EngineerSpecialistHost.Repository(Path.Combine(_root, "failover"));
        var script = new EngineerSpecialistScript("tournfail1")
            // Candidate w1 leaves its build red and ends its turn; w2 passes every gate.
            .WriteFile(0, Calculator, Subtracting(0)).Commit(0, "Added Multiply.").Build(0)
            .RequestApproval(0)
            .Done("w1 is red.")
            .Implements(1, Calculator, Multiply(1)).Done();
        await using var host = EngineerSpecialistHost.Start(script, new(workTree, RedWhileSubtracting(), new EngineerSpecialistHost.GreenLive()));

        var flowId = await host.Start("Add Multiply to Calculator", candidates: 2);
        var waiting = await host.Settled(flowId);

        Assert.True(waiting is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.ApprovalGate }, host.Describe(waiting));
        script.Script.ShouldBeFinished();
        Assert.Contains("build-and-test failed for the head commit", host.Results(EngineerSpecialistScript.Workbench + "request_approval")[0], StringComparison.Ordinal);
        var summary = await host.Runs.InspectEngineerRun(flowId, Ct);
        Assert.Equal(1, summary.SelectedCandidateIndex);
        var w2 = summary.Instances.Single(static i => i.InstanceIndex == 1).CommitSha!;
        Assert.Equal(w2, summary.WinningCommitSha);
        Assert.EndsWith(":" + w2, waiting.ConfirmationPlanId, StringComparison.Ordinal);

        // A person cannot promote the red candidate: the approval stays bound to w2's commit.
        await Assert.ThrowsAsync<InvalidOperationException>(() => host.Runs.SelectEngineerCandidate(flowId, 0, Ct));
        var pending = Assert.Single((await host.Inbox.Read()).Pending);
        Assert.Equal(waiting.ConfirmationPlanId, pending.PlanId);
        Assert.Equal(w2, pending.Plan.Subject);
        await host.Flows.Cancel(flowId, "test cleanup", Ct);
    }

    // A seat works only its own candidate: w1 cannot write, commit or ask approval for w2's worktree, so no candidate of the
    // tournament carries another seat's work.
    [Fact]
    public async Task ASeatCannotReachAnotherCandidatesWorktreeOrWorkbench()
    {
        var (_, _, workTree) = EngineerSpecialistHost.Repository(Path.Combine(_root, "crossseat"));
        var script = new EngineerSpecialistScript("crossseat1")
            .Implements(0, Calculator, Multiply(0))
            .WriteFile(1, Calculator, Subtracting(1))
            .Commit(1, "w1 commits on w2.")
            .Done("w1 is done.")
            .Implements(1, Calculator, Multiply(1)).Done();
        await using var host = EngineerSpecialistHost.Start(script, new(workTree, new EngineerSpecialistHost.GreenBuild(), new EngineerSpecialistHost.GreenLive()));

        var flowId = await host.Start("Add Multiply to Calculator", candidates: 2);
        var waiting = await host.Settled(flowId);

        Assert.True(waiting is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.ApprovalGate }, host.Describe(waiting));
        script.Script.ShouldBeFinished();
        Assert.Contains("only this run's own Engineer conversation calls its workbench", host.Results(EngineerSpecialistScript.Worktree + "write_file")[1], StringComparison.Ordinal);
        Assert.Contains("only this run's own Engineer conversation calls its workbench", host.Results(EngineerSpecialistScript.Workbench + "commit")[1], StringComparison.Ordinal);
        var summary = await host.Runs.InspectEngineerRun(flowId, Ct);
        Assert.All(summary.Instances, static i => Assert.False(string.IsNullOrWhiteSpace(i.CommitSha)));
        await host.Flows.Cancel(flowId, "test cleanup", Ct);
    }

    [Fact]
    public async Task APersonSwitchingCandidatesRebindsTheApprovalToEachHeadShaAndThePromotedCommitIsPublished()
    {
        var (bareOrigin, _, workTree) = EngineerSpecialistHost.Repository(Path.Combine(_root, "switch"));
        var script = EachCandidateImplements("tournswitch1", 2);
        await using var host = EngineerSpecialistHost.Start(script, new(workTree, new EngineerSpecialistHost.GreenBuild(), new EngineerSpecialistHost.GreenLive()));
        var flowId = await host.Start("Add Multiply to Calculator", candidates: 2);
        var waiting = await host.Settled(flowId);
        Assert.True(waiting is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.ApprovalGate }, host.Describe(waiting));

        var first = await host.Runs.InspectEngineerRun(flowId, Ct);
        var sha0 = first.Instances.Single(static i => i.InstanceIndex == 0).CommitSha!;
        var sha1 = first.Instances.Single(static i => i.InstanceIndex == 1).CommitSha!;
        Assert.NotEqual(sha0, sha1);
        var offered = first.SelectedCandidateIndex == 0 ? sha0 : sha1;
        Assert.EndsWith(":" + offered, first.ConfirmationPlanId!, StringComparison.Ordinal);

        // Each switch withdraws the earlier confirmation and raises one bound to the new head commit.
        var previous = first.ConfirmationPlanId;
        foreach (var (candidate, sha) in new[] { (1, sha1), (0, sha0), (1, sha1) })
        {
            var switched = await host.Runs.SelectEngineerCandidate(flowId, candidate, Ct);
            await host.Os.Idle();
            Assert.Equal(candidate, switched.SelectedCandidateIndex);
            Assert.Equal(sha, switched.WinningCommitSha);
            Assert.EndsWith(":" + sha, switched.ConfirmationPlanId!, StringComparison.Ordinal);
            if (previous is not null && !previous.EndsWith(":" + sha, StringComparison.Ordinal))
            {
                Assert.NotEqual(previous, switched.ConfirmationPlanId);
            }

            previous = switched.ConfirmationPlanId;
        }

        var pending = Assert.Single((await host.Inbox.Read()).Pending);
        Assert.Equal(previous, pending.PlanId);
        Assert.Equal(sha1, pending.Plan.Subject);

        await host.Inbox.Resolve(previous!, approve: true);
        var completed = await host.Settled(flowId);
        Assert.True(completed.Status == FlowStatus.Completed, host.Describe(completed));
        var done = await host.Runs.InspectEngineerRun(flowId, Ct);
        Assert.Equal(sha1, done.WinningCommitSha);
        Assert.Equal(sha1, EngineerSpecialistHost.Git(bareOrigin, "rev-parse", done.PushedRef!).Trim());
    }

    [Fact]
    public async Task ThePlanTheSpecialistDraftsIsRefusedWhenTwoSlicesOwnOneFile()
    {
        var (_, _, workTree) = EngineerSpecialistHost.Repository(Path.Combine(_root, "overlap"));
        var script = new EngineerSpecialistScript("overlap1")
            .DraftPlan("Two slices on one file.", ("s1", "Edit Calculator A", [Calculator]), ("s2", "Edit Calculator B", [Calculator]))
            .Read()
            .Done("The plan was refused.");
        await using var host = EngineerSpecialistHost.Start(script, new(workTree, new EngineerSpecialistHost.GreenBuild(), new EngineerSpecialistHost.GreenLive()));
        var flowId = await host.Start("Add Multiply to Calculator");
        var ended = await host.Settled(flowId);

        Assert.True(ended.Status == FlowStatus.Failed, host.Describe(ended));
        script.Script.ShouldBeFinished();
        var refused = Assert.Single(host.Results(EngineerSpecialistScript.Workbench + "draft_plan"));
        Assert.Contains("s1", refused, StringComparison.Ordinal);
        Assert.Contains("s2", refused, StringComparison.Ordinal);
        // The run's plan is the one it had: one slice.
        var view = JsonSerializer.Deserialize<WorkbenchView>(Assert.Single(host.Results(EngineerSpecialistScript.Workbench + "read")), EngineerFlow.Json)!;
        Assert.Single(view.Slices);
        Assert.Single((await host.Run(flowId)).RatifiedPlan!.Slices);
    }

    [Fact]
    public async Task ThreeDisjointSlicesAreWorkedOnOneCandidateTheCleanupTargetsAreDeletedAndTheSessionJournalRecordsIt()
    {
        var (_, _, workTree) = EngineerSpecialistHost.Repository(Path.Combine(_root, "slices"), seed: new Dictionary<string, string>
        {
            ["code/LegacyTrash.cs"] = "namespace Demo; public static class LegacyTrash {}\n",
        });
        EngineerTaskSlice[] slices =
        [
            new("slice-add", "Create Adder helper", ["code/Adder.cs"], [], AssignedAgentKey: "@engineer", Language: "csharp", Instructions: "Create Adder"),
            new("slice-mul", "Create Multiplier helper", ["code/Multiplier.cs"], [], AssignedAgentKey: "@engineer", Language: "csharp", Instructions: "Create Multiplier"),
            new("slice-clamp", "Create Clamper helper", ["code/Clamper.cs"], [], AssignedAgentKey: "@engineer", Language: "csharp", Instructions: "Create Clamper"),
        ];
        var script = new EngineerSpecialistScript("parallel3")
            .WriteFile(0, "code/Adder.cs", "namespace Demo;\npublic static class Adder { public static int Add(int a, int b) => a + b; }\n")
            .WriteFile(0, "code/Multiplier.cs", "namespace Demo;\npublic static class Multiplier { public static int Mul(int a, int b) => a * b; }\n")
            .WriteFile(0, "code/Clamper.cs", "namespace Demo;\npublic static class Clamper { public static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v; }\n")
            // A slice writes only its own files: Calculator.cs belongs to none of them.
            .WriteFile(0, Calculator, Multiply(0))
            .Commit(0, "Added three helpers.").Build(0).VerifyLive(0).SelfReview(0).RequestApproval(0)
            .Done("Added three helpers and removed the legacy file.");
        var memory = new FakeWorkingMemory();
        var journal = new FakeSessionJournal();
        await using var host = EngineerSpecialistHost.Start(script, new(workTree, new EngineerSpecialistHost.GreenBuild(), new EngineerSpecialistHost.GreenLive(),
            More: services =>
            {
                services.AddSingleton<IWorkingMemory>(memory);
                services.AddSingleton<ISessionJournal>(journal);
            }));

        var flowId = await host.Start("Clean up legacy trash and create three math helpers", cleanupTargets: ["code/LegacyTrash.cs"], slices: slices);
        var waiting = await host.Settled(flowId);

        Assert.True(waiting is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.ApprovalGate }, host.Describe(waiting));
        script.Script.ShouldBeFinished();
        Assert.Contains("OwnedPaths", host.Results(EngineerSpecialistScript.Worktree + "write_file")[3], StringComparison.Ordinal);
        var run = await host.Run(flowId);
        Assert.Equal(["slice-add", "slice-mul", "slice-clamp"], run.RatifiedPlan!.Slices.Select(static s => s.SliceId));
        Assert.Equal(["code/LegacyTrash.cs"], run.RatifiedPlan.CleanupTargets);
        var candidate = Assert.Single(run.Instances);

        // The ratified cleanup target was removed before the seat started, and the commit carries the removal.
        Assert.Equal(["code/LegacyTrash.cs"], candidate.DeletedFiles ?? []);
        Assert.False(File.Exists(Path.Combine(candidate.Lease!.TreePath, "code", "LegacyTrash.cs")));
        Assert.Equal(
            ["code/Adder.cs", "code/Clamper.cs", "code/LegacyTrash.cs", "code/Multiplier.cs"],
            candidate.Commit!.ChangedFiles.Select(static f => f.Value).Order(StringComparer.Ordinal));
        Assert.Contains("-namespace Demo; public static class LegacyTrash {}", candidate.Commit.HostRenderedDiff, StringComparison.Ordinal);
        Assert.DoesNotContain("Multiply", await File.ReadAllTextAsync(Path.Combine(candidate.Lease.TreePath, "code", "Calculator.cs"), Ct), StringComparison.Ordinal);

        // The brain's working memory went into the seat's goal, and the approval gate wrote the session milestone.
        Assert.True(memory.StartupPackReadCount >= 1);
        var milestone = Assert.Single(journal.Milestones);
        Assert.Equal("Clean up legacy trash and create three math helpers", milestone.Goal);
        Assert.Contains(milestone.Deliverables!, static d => d.Contains("Slice slice-add", StringComparison.Ordinal));
        Assert.Contains(milestone.Deliverables!, static d => d.Contains("Deleted dead target: code/LegacyTrash.cs", StringComparison.Ordinal));
        Assert.Contains(milestone.OpenThreads!, d => d.Contains(waiting.ConfirmationPlanId!, StringComparison.Ordinal));
        await host.Flows.Cancel(flowId, "test cleanup", Ct);
    }

    [Fact]
    public async Task ARunWaitsForAPersonToRatifyItsPlanRefusesOverlappingSlicesAndThenWorksTheRatifiedPlan()
    {
        var (_, _, workTree) = EngineerSpecialistHost.Repository(Path.Combine(_root, "ratify"), seed: new Dictionary<string, string>
        {
            ["code/DeadHelper.cs"] = "namespace Demo; public static class DeadHelper {}\n",
        });
        var script = new EngineerSpecialistScript("ratify01").Implements(0, Calculator, Multiply(0)).Done();
        await using var host = EngineerSpecialistHost.Start(script, new(workTree, new EngineerSpecialistHost.GreenBuild(), new EngineerSpecialistHost.GreenLive()));

        var flowId = await host.Start("Delete DeadHelper and add Multiply to Calculator", requireRatification: true, cleanupTargets: ["code/DeadHelper.cs"]);
        var paused = await host.Settled(flowId);
        Assert.StartsWith("plan:ratify:", paused.ConfirmationPlanId, StringComparison.Ordinal);
        var atPlan = await host.Runs.InspectEngineerRun(flowId, Ct);
        Assert.Equal(FlowStatus.Waiting, atPlan.Status);
        Assert.True(atPlan.AwaitingPlanRatification);
        Assert.Contains(atPlan.Collaborators!, static c => c.Kind == "person");
        // No worktree, no seat and no edit before the person ratifies.
        Assert.Empty(script.Script.Calls);
        Assert.DoesNotContain((await host.Run(flowId)).Instances, static i => i.Lease is not null);

        var overlap = await Assert.ThrowsAsync<RuleViolationException>(() => host.Runs.RatifyEngineerPlan(
            flowId, ["code/DeadHelper.cs"], [new EngineerTaskSlice("s1", "A", [Calculator], []), new EngineerTaskSlice("s2", "B", [Calculator], [])], Ct));
        Assert.Contains("overlapping_file_slices", overlap.Rejected.Rules);
        Assert.Empty(script.Script.Calls);

        _ = await host.Runs.RatifyEngineerPlan(flowId, ["code/DeadHelper.cs"], [new EngineerTaskSlice("s1-mul", "Add Multiply", [Calculator], [], AssignedAgentKey: "@engineer")], Ct);
        var waiting = await host.Settled(flowId);

        Assert.True(waiting is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.ApprovalGate }, host.Describe(waiting));
        script.Script.ShouldBeFinished();
        var atApproval = await host.Runs.InspectEngineerRun(flowId, Ct);
        Assert.False(atApproval.AwaitingPlanRatification);
        Assert.True(atApproval.RatifiedPlan?.Ratified);
        Assert.Equal(["code/DeadHelper.cs"], atApproval.Instances[0].DeletedFiles!);
        Assert.Contains("code/DeadHelper.cs", atApproval.Instances[0].ChangedFiles);
        Assert.Contains(Calculator, atApproval.Instances[0].ChangedFiles);
        await host.Flows.Cancel(flowId, "test cleanup", Ct);
    }

    // A C# error is refused at commit (EditPassesGates); the specialist reads the diagnostics, repairs it with an AST-safe Roslyn edit,
    // and the repaired head reaches approval. This is the self-repair the native harness used to do in its own loop.
    [Fact]
    public async Task ARoslynErrorIsRefusedAtCommitAndTheSpecialistRepairsItThroughTheRoslynTools()
    {
        var (_, _, workTree) = EngineerSpecialistHost.Repository(Path.Combine(_root, "repair"));
        var broken = EngineerSpecialistHost.Calculator("    public static int Subtract(int a, int b) => \"not_an_int\";");
        var script = new EngineerSpecialistScript("repair1")
            .Call(EngineerSpecialistScript.Worktree + "roslyn_symbols", new { key = "repair1", candidate = 0, filter = "Calculator" })
            .WriteFile(0, Calculator, broken)
            .Commit(0, "Added Subtract.")
            .Call(EngineerSpecialistScript.Worktree + "roslyn_diagnostics", new { key = "repair1", candidate = 0, path = Calculator })
            .Call(EngineerSpecialistScript.Worktree + "roslyn_batch_edit", new
            {
                key = "repair1",
                candidate = 0,
                edits = new[] { new { kind = "add_or_replace_member", path = Calculator, typeName = "Calculator", memberName = "Subtract", source = "public static int Subtract(int a, int b) => a - b;" } },
            })
            .Commit(0, "Subtract subtracts.").Build(0).VerifyLive(0).SelfReview(0).RequestApproval(0)
            .Done("Added Subtract.");
        await using var host = EngineerSpecialistHost.Start(script, new(workTree, new EngineerSpecialistHost.GreenBuild(), new EngineerSpecialistHost.GreenLive()));

        var flowId = await host.Start("Add Subtract to Calculator");
        var waiting = await host.Settled(flowId);

        Assert.True(waiting is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.ApprovalGate }, host.Describe(waiting));
        script.Script.ShouldBeFinished();
        Assert.Contains("Calculator", Assert.Single(host.Results(EngineerSpecialistScript.Worktree + "roslyn_symbols")), StringComparison.Ordinal);
        var commits = host.Results(EngineerSpecialistScript.Workbench + "commit");
        Assert.Contains("the edit does not pass the gates: Roslyn error CS0029", commits[0], StringComparison.Ordinal);
        Assert.Contains("CS0029", Assert.Single(host.Results(EngineerSpecialistScript.Worktree + "roslyn_diagnostics")), StringComparison.Ordinal);
        Assert.Contains("\"ok\":true", Assert.Single(host.Results(EngineerSpecialistScript.Worktree + "roslyn_batch_edit")), StringComparison.Ordinal);

        var winner = Assert.Single((await host.Run(flowId)).Instances);
        Assert.Contains("public static int Subtract(int a, int b) => a - b;", winner.Commit!.HostRenderedDiff, StringComparison.Ordinal);
        Assert.DoesNotContain("not_an_int", winner.Commit.HostRenderedDiff, StringComparison.Ordinal);
        Assert.DoesNotContain(winner.RoslynDiagnostics ?? [], static d => d.Severity == "Error");
        Assert.EndsWith(":" + winner.Commit.Commit.Value, waiting.ConfirmationPlanId, StringComparison.Ordinal);
        await host.Flows.Cancel(flowId, "test cleanup", Ct);
    }

    private sealed class FakeWorkingMemory : IWorkingMemory
    {
        public int StartupPackReadCount { get; private set; }

        public int BriefReadCount { get; private set; }

        public Task<WorkingMemorySnapshot> Read() => Task.FromResult(new WorkingMemorySnapshot());

        public Task<WorkingMemoryStartupPack> ReadStartupPack()
        {
            StartupPackReadCount++;
            return Task.FromResult(new WorkingMemoryStartupPack
            {
                Revision = 1,
                Soul = "Ino surgical engineering persona.",
                User = "Prefers zero-bloat DDD records.",
                Project = "IntoChat OS repository",
                Scratchpad = new WorkingMemoryScratchpad(["Wave 5 InoNativeHarness"], ["Windows net11.0"], []),
                AvailableBriefs = [new ContextBriefSummary("os-conventions", "os Coding Conventions", "project", 64, DateTimeOffset.UtcNow)],
            });
        }

        public Task<WorkingMemoryStartupPack> FreezeSession(string sessionId) => ReadStartupPack();

        public Task<WorkingMemoryScratchpad> UpsertScratchpad(WorkingMemorySection section, string entry, string? replaceMatching = null)
            => Task.FromResult(new WorkingMemoryScratchpad());

        public Task<WorkingMemoryScratchpad> RemoveScratchpad(WorkingMemorySection section, string match)
            => Task.FromResult(new WorkingMemoryScratchpad());

        public Task<WorkingMemoryScratchpad> SetScratchpad(WorkingMemoryScratchpad scratchpad)
            => Task.FromResult(scratchpad);

        public Task<WorkingMemorySlice> SetSlice(WorkingMemorySliceKind kind, string content)
            => Task.FromResult(new WorkingMemorySlice(kind, content, DateTimeOffset.UtcNow));

        public Task<WorkingMemorySlice?> GetSlice(WorkingMemorySliceKind kind)
            => Task.FromResult<WorkingMemorySlice?>(null);

        public Task<ContextBriefSummary> PutBrief(string key, string title, string category, string content)
            => Task.FromResult(new ContextBriefSummary(key, title, category, content.Length, DateTimeOffset.UtcNow));

        public Task<bool> RemoveBrief(string key) => Task.FromResult(true);

        public Task<ContextBrief?> GetBrief(string key)
        {
            BriefReadCount++;
            return Task.FromResult<ContextBrief?>(new ContextBrief(
                key,
                "os Coding Conventions",
                "project",
                "Prefer pure static methods and zero compiler warnings.",
                DateTimeOffset.UtcNow));
        }

        public Task<ContextBriefSummary[]> ListBriefs(string? category = null)
            => Task.FromResult<ContextBriefSummary[]>([]);
    }

    private sealed class FakeSessionJournal : ISessionJournal
    {
        public List<SessionMilestone> Milestones { get; } = [];

        public Task<SessionJournalBlock> OpenSession(string? conversationId = null, string? goal = null, string? projectBrief = null, string? date = null)
            => Task.FromResult(new SessionJournalBlock { SessionNumber = 1, Goal = goal ?? "" });

        public Task<SessionJournalBlock> RecordMilestone(SessionMilestone milestone)
        {
            lock (Milestones)
            {
                Milestones.Add(milestone);
            }

            return Task.FromResult(new SessionJournalBlock
            {
                SessionNumber = 1,
                Goal = milestone.Goal ?? "",
                ProjectBrief = milestone.ProjectBrief,
                Deliverables = milestone.Deliverables ?? [],
                Decisions = milestone.Decisions ?? [],
                OpenThreads = milestone.OpenThreads ?? [],
            });
        }

        public Task<SessionJournalBlock> FinalizeSession(int? sessionNumber = null, string? date = null, string[]? openThreads = null)
            => Task.FromResult(new SessionJournalBlock { SessionNumber = sessionNumber ?? 1, Status = SessionBlockStatus.Finalized });

        public Task FollowAgent(string agentKey) => Task.CompletedTask;

        public Task<SessionJournalDay?> ReadDay(string? date = null) => Task.FromResult<SessionJournalDay?>(null);

        public Task<SessionReturningView> ReadReturningView(string? todayDate = null) => Task.FromResult(new SessionReturningView());

        public Task<string[]> ListDates() => Task.FromResult<string[]>([]);
    }
}
