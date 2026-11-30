using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Flows;
using DigitalBrain.Rules;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Tests.Support.Fakes.AI;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Flows;

// The Engineer specialist's worktree edits (IWorktreeEdits) on a real run: a write outside the ratified slice, a write while a
// re-drafted plan waits for a person, and a write from any conversation but the run's own seat are refused, and nothing changes.
public sealed class WorktreeEditsFacts : IDisposable
{
    private const string Calculator = "code/Calculator.cs";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "intochat-worktree-edits-" + Guid.NewGuid().ToString("N")[..8]);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string WriteFile => EngineerSpecialistScript.Worktree + "write_file";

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

    private static readonly string Multiply = EngineerSpecialistHost.Calculator("    public static int Multiply(int a, int b) => a * b;");

    [Fact]
    public async Task AWriteOutsideTheRatifiedSliceIsRefusedAndOnlyTheSliceIsCommitted()
    {
        var (_, _, workTree) = EngineerSpecialistHost.Repository(Path.Combine(_root, "outside"));
        var script = new EngineerSpecialistScript("edits01")
            .WriteFile(0, "code/Other.cs", "namespace Demo;\npublic static class Other { }\n")
            .ReplaceInFile(0, "code/Other.cs", "Other", "Another")
            .Implements(0, Calculator, Multiply, "Added Multiply.")
            .Done("Added Multiply.");
        await using var host = EngineerSpecialistHost.Start(script, new(workTree, new EngineerSpecialistHost.GreenBuild(), new EngineerSpecialistHost.GreenLive()));

        var flowId = await host.Start("Add Multiply to Calculator");
        var waiting = await host.Settled(flowId);

        Assert.True(waiting is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.ApprovalGate }, host.Describe(waiting));
        script.Script.ShouldBeFinished();
        var refused = Assert.Single(host.Results(EngineerSpecialistScript.Worktree + "replace_in_file"));
        Assert.Contains("outside this slice's OwnedPaths", refused, StringComparison.Ordinal);
        Assert.Contains("outside this slice's OwnedPaths", host.Results(WriteFile)[0], StringComparison.Ordinal);

        var winner = Assert.Single((await host.Run(flowId)).Instances);
        Assert.Equal([Calculator], winner.Commit!.ChangedFiles.Select(static f => f.Value));
        Assert.Equal([Calculator], winner.Touched ?? []);
        Assert.False(File.Exists(Path.Combine(winner.Lease!.TreePath, "code", "Other.cs")));
        await host.Flows.Cancel(flowId, "test cleanup", TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task APlanTheSpecialistDraftsAgainWaitsForAPersonBeforeAnyEdit()
    {
        var (_, _, workTree) = EngineerSpecialistHost.Repository(Path.Combine(_root, "redraft"));
        var script = new EngineerSpecialistScript("edits02")
            .DraftPlan("Touch Calculator.cs only.", ("s1", "Add Multiply", [Calculator]))
            .WriteFile(0, Calculator, Multiply)
            .Commit(0, "Added Multiply.")
            .Done("The plan waits for a person.");
        await using var host = EngineerSpecialistHost.Start(script, new(workTree, new EngineerSpecialistHost.GreenBuild(), new EngineerSpecialistHost.GreenLive()));

        var flowId = await host.Start("Add Multiply to Calculator", requireRatification: true);
        var ratification = await host.Settled(flowId);
        Assert.StartsWith("plan:ratify:", ratification.ConfirmationPlanId, StringComparison.Ordinal);
        // Before a person ratified the plan no worktree exists and no seat was said anything.
        Assert.DoesNotContain((await host.Run(flowId)).Instances, static i => i.Lease is not null);
        Assert.Empty(script.Script.Calls);

        await host.Runs.RatifyEngineerPlan(flowId, ct: TestContext.Current.CancellationToken);
        var ended = await host.Settled(flowId);

        Assert.True(ended.Status == FlowStatus.Failed, host.Describe(ended));
        script.Script.ShouldBeFinished();
        Assert.Contains("waits for a person to ratify it", Assert.Single(host.Results(EngineerSpecialistScript.Workbench + "draft_plan")), StringComparison.Ordinal);
        Assert.Contains("a person has not ratified the plan yet", Assert.Single(host.Results(WriteFile)), StringComparison.Ordinal);
        Assert.Contains("a person has not ratified the plan yet", Assert.Single(host.Results(EngineerSpecialistScript.Workbench + "commit")), StringComparison.Ordinal);
        var run = await host.Run(flowId);
        Assert.False(run.RatifiedPlan?.Ratified);
        var candidate = Assert.Single(run.Instances);
        Assert.Empty(candidate.Touched ?? []);
        Assert.Null(candidate.Commit);
        Assert.DoesNotContain(EngineerFlow.ApprovalGate, ended.Done);
    }

    [Fact]
    public async Task OnlyTheRunsOwnSeatEditsItsWorktree()
    {
        var (_, _, workTree) = EngineerSpecialistHost.Repository(Path.Combine(_root, "foreign"));
        var script = new EngineerSpecialistScript("edits03").Implements(0, Calculator, Multiply).Done();
        await using var host = EngineerSpecialistHost.Start(script, new(workTree, new EngineerSpecialistHost.GreenBuild(), new EngineerSpecialistHost.GreenLive()));
        var flowId = await host.Start("Add Multiply to Calculator");
        var waiting = await host.Settled(flowId);
        Assert.True(waiting is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.ApprovalGate }, host.Describe(waiting));
        var before = await host.Run(flowId);
        var tree = Path.Combine(Assert.Single(before.Instances).Lease!.TreePath, "code", "Calculator.cs");
        var onDisk = await File.ReadAllTextAsync(tree, TestContext.Current.CancellationToken);
        var owner = new Actor.Person("owner", "owner");
        var brain = EngineerSpecialistHost.Brain;

        foreach (var foreign in new[]
        {
            host.Os.Edge.Agent(owner, brain, "owner/ino/conversations/main"),
            host.Os.Edge.Agent(owner, brain, EngineerSpecialist.SeatConversation(brain, "other01", 0)),
            host.Os.Edge.Person("owner", "owner", brain, "owner/ino/conversations/main"),
            host.Os.Edge.App("tasks", owner, brain),
        })
        {
            using var _ = host.Os.Edge.Enter(foreign);
            var edits = host.Os.Get<IWorktreeEdits>(NeuronId.Parse(flowId));
            var workbench = host.Os.Get<IEngineerWorkbench>(NeuronId.Parse(flowId));

            var write = await Assert.ThrowsAsync<RuleViolationException>(() => edits.WriteFile(0, Calculator, "namespace Hacked;", Ct));
            Assert.Contains("only this run's own Engineer conversation calls its workbench", write.Message, StringComparison.Ordinal);
            await Assert.ThrowsAsync<RuleViolationException>(() => edits.ReplaceInFile(0, Calculator, "Multiply", "Hacked", Ct));
            await Assert.ThrowsAsync<RuleViolationException>(() => workbench.Commit(0, "Hacked.", Ct));
            await Assert.ThrowsAsync<RuleViolationException>(() => workbench.RequestApproval(0, Ct));
        }

        Assert.Equal(onDisk, await File.ReadAllTextAsync(tree, TestContext.Current.CancellationToken));
        var after = await host.Run(flowId);
        Assert.Equal(before.Instances[0].Commit!.Commit, after.Instances[0].Commit!.Commit);
        Assert.Equal(before.Approval?.PlanId, after.Approval?.PlanId);

        // The run's own seat is let through: reading its worktree works for it.
        using (host.Os.Edge.Enter(host.Os.Edge.Agent(owner, brain, EngineerSpecialist.SeatConversation(brain, "edits03", 0))))
        {
            Assert.Contains("Multiply", await host.Os.Get<IWorktreeEdits>(NeuronId.Parse(flowId)).ReadFile(0, Calculator, Ct), StringComparison.Ordinal);
        }

        await host.Flows.Cancel(flowId, "test cleanup", TestContext.Current.CancellationToken);
    }
}
