using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI.Memory;

namespace IntoChat.OS.Tests.Unit.Modules.AI;

public sealed class WorkNeuronFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WorkNeuron_ExecutesRunningBlockedUnblockedCodeChangedAndCompletedLifecycle()
    {
        await using var os = TestOS.Local(o => o.DefaultBrain = OwnerBrain);
        os.Register<WorkNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var events = new List<WorkEvent>();
        Task Record<T>(T evt) where T : WorkEvent
        {
            events.Add(evt);
            return Task.CompletedTask;
        }

        await using var s1 = await os.ClusterListeners.Listen<WorkEvent.Started>("w-start", (_, e, _) => Record(e));
        await using var s2 = await os.ClusterListeners.Listen<WorkEvent.Progressed>("w-prog", (_, e, _) => Record(e));
        await using var s3 = await os.ClusterListeners.Listen<WorkEvent.Blocked>("w-block", (_, e, _) => Record(e));
        await using var s4 = await os.ClusterListeners.Listen<WorkEvent.Unblocked>("w-unblock", (_, e, _) => Record(e));
        await using var s5 = await os.ClusterListeners.Listen<WorkEvent.CodeChanged>("w-code", (_, e, _) => Record(e));
        await using var s6 = await os.ClusterListeners.Listen<WorkEvent.Finished>("w-fin", (_, e, _) => Record(e));

        var work = os.Brain.Get<IWork>();
        var begun = await work.Begin("ino.test", "job-1", "Refactor persistence", 10, "conversations/main", Ct);
        await os.Idle();

        Assert.Equal("running", begun.Phase);
        Assert.Equal(0, begun.Done);
        Assert.Equal(10, begun.Total);
        Assert.IsType<WorkPhaseState.RunningPhase>(begun.State);

        await work.Advance(begun.WorkId, 4, cursor: 42, ct: Ct);
        await os.Idle();

        var blocked = await work.Block(
            begun.WorkId,
            new WorkBlockReason.ApprovalBlock("Approve production migration?", "sha256:abc"),
            resumeCursor: 42,
            ct: Ct);
        await os.Idle();

        Assert.Equal("blocked", blocked.Phase);
        Assert.Equal("Approve production migration?", blocked.BlockedPrompt);
        Assert.IsType<WorkPhaseState.BlockedPhase>(blocked.State);

        var resumed = await work.Unblock(begun.WorkId, "approved", Ct);
        await os.Idle();

        Assert.Equal("running", resumed.Phase);
        Assert.Null(resumed.BlockedPrompt);
        Assert.Equal(4, resumed.Done);
        Assert.Equal(42, resumed.Cursor);

        await work.PublishEvent(
            begun.WorkId,
            new WorkEvent.CodeChanged(
                begun.WorkId,
                "agent.coder",
                "conversations/main",
                DateTimeOffset.UtcNow,
                ["src/Modules/AI/Memory/WorkNeuron.cs"],
                "Added DurableGrain WorkNeuron"),
            Ct);
        await os.Idle();

        await work.Complete(begun.WorkId, Ct);
        await os.Idle();

        var inspected = await work.Inspect(begun.WorkId, Ct);
        Assert.NotNull(inspected);
        Assert.Equal("completed", inspected!.Phase);
        Assert.Equal(10, inspected.Done);
        Assert.IsType<WorkPhaseState.CompletedPhase>(inspected.State);

        Assert.Contains(events, static e => e is WorkEvent.Started);
        Assert.Contains(events, static e => e is WorkEvent.Progressed { Done: 4, Cursor: 42 });
        Assert.Contains(events, static e => e is WorkEvent.Blocked);
        Assert.Contains(events, static e => e is WorkEvent.Unblocked { ResolutionPayload: "approved" });
        Assert.Contains(events, static e => e is WorkEvent.CodeChanged);
        Assert.Contains(events, static e => e is WorkEvent.Finished);
    }
}
