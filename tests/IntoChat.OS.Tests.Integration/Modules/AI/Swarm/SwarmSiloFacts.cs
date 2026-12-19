using DigitalBrain;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Apps.Tests.Integration.Ino;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Swarm;

namespace IntoChat.OS.Tests.Integration.Modules.AI.Swarm;

[Collection(nameof(InoSiloCollection))]
public sealed class SwarmSiloFacts(InoSiloFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SwarmBoardNeuron_DurableJournaling_And_IWork_CooperateOnRealOrleansSilo()
    {
        var brain = fixture.NewBrain("silo-swarm-board");
        var brainId = new BrainId(brain);
        using var person = fixture.AsPerson(brain);

        var work = SiloNeurons.Get<IWork>(fixture.Services, new NeuronId(brainId, "ai.work", IWork.DefaultKey));
        var root = await work.Begin("swarm.silo", "wave3", "Silo Swarm Goal", 1, "conversations/main", Ct);

        var board = SiloNeurons.Get<ISwarmBoard>(fixture.Services, new NeuronId(brainId, "ai.swarm-board", "silo-wave3"));
        var init = await board.Initialize(new SwarmGoal(root.WorkId, "Silo Swarm Goal", "conversations/main"), Ct);
        Assert.Equal("silo-wave3", init.SwarmId);

        await board.UpsertMember(new SwarmMember("w3-silo", "worker", "neon-low", "waiting", root.WorkId), Ct);
        var post = await board.Post("coordinator", ["@w3-silo"], "brief", "Execute silo check", root.WorkId, Ct);
        Assert.Equal(1, post.Seq);

        var snap = await board.Snapshot(Ct);
        Assert.Equal(1, snap.HeadSeq);
        Assert.Single(snap.Board);
        Assert.Single(snap.Members);

        await work.Complete(root.WorkId, Ct);
        var completed = await work.Inspect(root.WorkId, Ct);
        Assert.NotNull(completed);
        Assert.True(completed!.IsCompleted);
    }
}
