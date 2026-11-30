using System.Collections.Immutable;
using System.Text.Json;
using DigitalBrain.Flows;
using IntoChat.OS.Modules.Apps.Flows;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Flows;

// A run stored while flow.engineer ran nine stages keeps all it did; only its step names move onto work, approval-gate and publish.
public sealed class EngineerStepMappingFacts
{
    private const string StoredRun = """
        {"runId":"r1","repository":"os","goal":"Add Multiply","instanceCount":2,"selectedInstanceIndex":1,
         "approval":{"planId":"app:engineer:r1:abc123","expires":"2026-12-01T00:00:00+00:00"},
         "instances":[{"instanceIndex":0,"completedTaskIds":["t1"],"status":"failed"},{"instanceIndex":1,"completedTaskIds":["t1"],"status":"verified"}]}
        """;

    private static readonly string[] WorkStages = ["brainstorm-and-plan", "prepare-worktree", "implement-tasks", "build-and-test", "live-verify"];

    [Fact]
    public void A_run_waiting_at_the_approval_gate_keeps_its_wait_and_its_plan_and_has_work_done()
    {
        var stored = State(FlowStatus.Waiting, [.. WorkStages], current: "approval-gate", new Waiting("approval-gate", WaitReason.Approval, null, "app:engineer:r1:abc123"));

        var mapped = EngineerStepMapping.Map(stored)!;

        Assert.Equal([EngineerFlow.Work], mapped.Done);
        Assert.Equal("approval-gate", mapped.Current);
        Assert.Equal(stored.Waiting, mapped.Waiting);
        Assert.Equal(FlowStatus.Waiting, mapped.Status);
        AssertKeptEverything(stored, mapped);
    }

    [Fact]
    public void A_run_mid_work_runs_work_again_with_its_worktrees_and_commits()
    {
        var stored = State(FlowStatus.Running, ["brainstorm-and-plan", "prepare-worktree", "implement-tasks"], current: "build-and-test", waiting: null);

        var mapped = EngineerStepMapping.Map(stored)!;

        Assert.Empty(mapped.Done);
        Assert.Equal(EngineerFlow.Work, mapped.Current);
        Assert.Null(mapped.Waiting);
        AssertKeptEverything(stored, mapped);
    }

    [Fact]
    public void A_run_waiting_for_its_plan_ratification_waits_for_it_again_in_work()
    {
        var stored = State(FlowStatus.Waiting, [], current: "brainstorm-and-plan", new Waiting("brainstorm-and-plan", WaitReason.External, null, "plan:ratify:r1"));

        var mapped = EngineerStepMapping.Map(stored)!;

        Assert.Empty(mapped.Done);
        Assert.Null(mapped.Current);
        Assert.Null(mapped.Waiting);
        Assert.Equal(FlowStatus.Running, mapped.Status);
        AssertKeptEverything(stored, mapped);
    }

    [Fact]
    public void A_run_mid_publish_runs_publish_again_and_a_published_run_has_every_step_done()
    {
        var midPublish = EngineerStepMapping.Map(State(FlowStatus.Running, [.. WorkStages, "approval-gate", "push"], current: "pr", waiting: null))!;
        Assert.Equal([EngineerFlow.Work, EngineerFlow.ApprovalGate], midPublish.Done);
        Assert.Equal(EngineerFlow.PublishStep, midPublish.Current);

        var published = EngineerStepMapping.Map(State(FlowStatus.Completed, [.. WorkStages, "approval-gate", "push", "pr", "clean"], current: null, waiting: null))!;
        Assert.Equal(EngineerFlow.Names, published.Done);
        Assert.Equal(FlowStatus.Completed, published.Status);
    }

    [Fact]
    public void A_run_already_on_the_three_steps_is_left_alone()
    {
        Assert.Null(EngineerStepMapping.Map(State(FlowStatus.Waiting, [EngineerFlow.Work], current: EngineerFlow.ApprovalGate, new Waiting(EngineerFlow.ApprovalGate, WaitReason.Approval, null, "p"))));
    }

    private static void AssertKeptEverything(FlowState<EngineerRun> stored, FlowState<EngineerRun> mapped)
    {
        Assert.Same(stored.Inner, mapped.Inner);
        Assert.Equal(stored.FlowId, mapped.FlowId);
        Assert.Equal(stored.Owner, mapped.Owner);
        Assert.Equal(2, mapped.Inner.Instances.Length);
        Assert.Equal("app:engineer:r1:abc123", mapped.Inner.Approval?.PlanId);
        Assert.Equal(1, mapped.Inner.SelectedInstanceIndex);
    }

    private static FlowState<EngineerRun> State(FlowStatus status, string[] done, string? current, Waiting? waiting)
        => new FlowState<EngineerRun>() with
        {
            FlowId = "brain-a/r1",
            Title = "Add Multiply",
            Owner = "owner",
            Status = status,
            Done = [.. done],
            Current = current,
            Waiting = waiting,
            Relations = ImmutableList<FlowRelation>.Empty,
            Inner = JsonSerializer.Deserialize<EngineerRun>(StoredRun, EngineerFlow.Json)!,
        };
}
