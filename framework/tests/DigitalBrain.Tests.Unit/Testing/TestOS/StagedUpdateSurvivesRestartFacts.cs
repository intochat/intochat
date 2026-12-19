using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Units;
using OS = DigitalBrain.Testing.TestOS;
using Xunit;

namespace DigitalBrain.Testing.Tests.Unit.Host;

public sealed class StagedUpdateSurvivesRestartFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static BrainId Brain(string name) => NeuronId.Parse($"{name}/x/y").Brain;

    [Fact]
    public async Task StagedBuildSurvivesRestartAndPromotesOnApproval()
    {
        using var platform = TestStamp.Kernel();
        await using var os = OS.Local().Register<HsPayments>();
        var brain = Brain("staged-test");

        var outcome1 = await os.Synapses.Deploy(brain, HsSource.Of(HsSource.Budget), new Dictionary<string, IReadOnlyDictionary<string, string>>(), Ct);
        Assert.Equal(DeployStatus.Deployed, outcome1.Status);
        await os.Confirmations.Approve(outcome1.Installs["hs.week"].Reason!);
        await os.Idle();

        var outcome2 = await os.Synapses.Deploy(brain, HsSource.Of(HsSource.WithDailySchedule), new Dictionary<string, IReadOnlyDictionary<string, string>>(), Ct);
        Assert.Equal(DeployStatus.Staged, outcome2.Status);
        var planId = outcome2.Installs["hs.week"].Reason!;
        Assert.NotNull(planId);

        await os.Restart();
        await AssertStagedAndPromoteAsync(os, brain, outcome1.Hash!, outcome2.Hash!, planId);
    }

    private static async Task AssertStagedAndPromoteAsync(OS os, BrainId brain, string hash1, string hash2, string planId)
    {
        var deployment = os.Get<IUnitDeployment>(NeuronId.Parse($"{brain}/synapse.deployment/{HsSource.Key}"));
        Assert.Equal(hash2, (await deployment.Ref(UnitView.Proposed, Ct))!.Value.Hash);
        var listed = Assert.Single(await os.Synapses.List(brain, Ct));
        Assert.Equal((DeployStatus.Staged, hash1, hash2), (listed.Status, listed.Hash, listed.StagedHash));

        await os.Confirmations.Approve(planId);
        await os.Idle();

        Assert.Equal(hash2, (await deployment.Ref(UnitView.Live, Ct))!.Value.Hash);
        Assert.Equal(hash2, (await deployment.Ref(UnitView.Proposed, Ct))!.Value.Hash);
        var listedAfter = Assert.Single(await os.Synapses.List(brain, Ct));
        Assert.Equal((DeployStatus.Deployed, hash2, (string?)null), (listedAfter.Status, listedAfter.Hash, listedAfter.StagedHash));
    }
}
