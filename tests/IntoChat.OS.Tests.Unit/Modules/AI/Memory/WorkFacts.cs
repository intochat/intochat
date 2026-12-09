using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI.Memory;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Memory;

public sealed class WorkFacts
{
    private static readonly BrainId Brain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task BeginResumesRunningWorkAndCompleteAndFailAreDurablePhases()
    {
        await using var os = TestOS.Local(o => o.DefaultBrain = Brain);
        os.Register<WorkNeuron>();
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", Brain));
        var work = os.Brain.Get<IWork>();

        var first = await work.Begin("import", "calendar", "Calendar", 10, "conversations/main", Ct);
        Assert.Equal("running", first.Phase);
        Assert.Equal(0, first.Done);

        await work.Advance(first.WorkId, 4, 120, Ct);
        var resumed = await work.Begin("import", "calendar", "Calendar", 10, "conversations/main", Ct);
        Assert.Equal(first.WorkId, resumed.WorkId);
        Assert.Equal(4, resumed.Done);
        Assert.Equal(120, resumed.Cursor);

        await work.Complete(first.WorkId, Ct);
        var completed = Assert.Single(await work.List(Ct));
        Assert.Equal("completed", completed.Phase);
        Assert.Equal(10, completed.Done);

        var restarted = await work.Begin("import", "calendar", "Calendar", 10, "conversations/main", Ct);
        Assert.Equal(0, restarted.Done);
        Assert.Equal("running", restarted.Phase);

        await work.Fail(restarted.WorkId, "disk full", Ct);
        var failed = Assert.Single(await work.List(Ct));
        Assert.Equal("failed", failed.Phase);
        Assert.Equal("disk full", failed.Error);
    }
}
