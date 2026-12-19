using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI.Swarm;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Swarm;

public sealed class SwarmBoardNeuronFacts
{
    private static readonly BrainId OwnerBrain = new("owner-swarm-board");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SwarmBoard_Initialize_UpsertMember_Post_And_ReadSince_WorkDeterministically()
    {
        await using var os = TestOS.Local(o => o.DefaultBrain = OwnerBrain);
        os.Register<SwarmBoardNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var board = os.Get<ISwarmBoard>(new NeuronId(OwnerBrain, "ai.swarm-board", "wave-3"));
        var init = await board.Initialize(new SwarmGoal("work-root-1", "Ship Wave 3", "conversations/main"), Ct);
        Assert.Equal("wave-3", init.SwarmId);
        Assert.Equal("Ship Wave 3", init.Goal?.Title);

        var worker = await board.UpsertMember(new SwarmMember("w3-board", "worker", "neon-low", "waiting"), Ct);
        Assert.Equal("w3-board", worker.Name);
        Assert.Equal("waiting", worker.State);

        var p1 = await board.Post("coordinator", ["@w3-board"], "brief", "Implement ISwarmBoard", "work-child-1", Ct);
        var p2 = await board.Post("w3-board", ["@coordinator"], "result", "[done] ISwarmBoard green", "work-child-1", Ct);

        Assert.Equal(1, p1.Seq);
        Assert.Equal(["w3-board"], p1.Mentions);
        Assert.Equal(2, p2.Seq);

        var since1 = await board.ReadSince(1, 10, Ct);
        Assert.Single(since1);
        Assert.Equal(2, since1[0].Seq);

        var snap = await board.Snapshot(Ct);
        Assert.Equal(2, snap.HeadSeq);
        Assert.Equal(2, snap.Board.Length);
        var updatedWorker = Assert.Single(snap.Members, static m => m.Name == "w3-board");
        Assert.Equal(2, updatedWorker.LastSeq);
        Assert.Equal("work-child-1", updatedWorker.CurrentWorkId);
    }
}
