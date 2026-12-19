using DigitalBrain.Modules;
using DigitalBrain.Units;
using OS = DigitalBrain.Testing.TestOS;

namespace DigitalBrain.Testing.Tests.Unit.Host;

[Collection(AlcUnloadCollection.Name)]
public sealed class SynapseHostUpdateFacts
{
    private static CancellationToken Ct => SynapseHostHarness.Ct;
    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> None => SynapseHostHarness.None;
    private static OS Start() => SynapseHostHarness.Start();
    private static BrainId Brain(string name) => SynapseHostHarness.Brain(name);
    private static IHsPayments Pay(OS os, string brain) => SynapseHostHarness.Pay(os, brain);
    private static Task<decimal> Spent(OS os, string brain) => SynapseHostHarness.Spent(os, brain);
    private static Task CollectAsync(IUnitLoader loader) => SynapseHostHarness.CollectAsync(loader);
    private static Task<DeployOutcome> DeployApproved(OS os, string brain) => SynapseHostHarness.DeployApproved(os, brain);

    [Fact]
    public async Task AnUpdateThatAddsAScheduleIsStagedUntilApproved()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        var first = await DeployApproved(os, "hs4");

        var update = await os.Synapses.Deploy(Brain("hs4"), HsSource.Of(HsSource.WithDailySchedule), None, Ct);
        await os.Idle();

        Assert.Equal(DeployStatus.Staged, update.Status);
        var install = update.Installs["hs.week"];
        Assert.Equal(InstallStatus.Pending, install.Status);
        var listed = Assert.Single(await os.Synapses.List(Brain("hs4"), Ct));
        Assert.Equal((DeployStatus.Staged, first.Hash, update.Hash), (listed.Status, listed.Hash, listed.StagedHash));
        Assert.Empty(os.Catalog.NeedsOf("hs.week").Schedules);
        var asked = Assert.Single(os.Confirmations.Waiting);
        Assert.Equal(install.Reason, asked.PlanId);
        Assert.Contains("07:00 UTC", install.Sentence, StringComparison.Ordinal);

        await ApproveScheduleUpdateAndAssertAsync(os, asked.PlanId, update.Hash!);
    }

    private static async Task ApproveScheduleUpdateAndAssertAsync(OS os, string planId, string expectedHash)
    {
        await os.Confirmations.Approve(planId);
        await os.Idle();

        var listed = Assert.Single(await os.Synapses.List(Brain("hs4"), Ct));
        Assert.Equal((DeployStatus.Deployed, expectedHash, (string?)null), (listed.Status, listed.Hash, listed.StagedHash));
        Assert.NotEmpty(os.Catalog.NeedsOf("hs.week").Schedules);
        var deployment4 = os.Get<IUnitDeployment>(NeuronId.Parse($"hs4/synapse.deployment/{HsSource.Key}"));
        Assert.Equal(expectedHash, (await deployment4.Build(expectedHash, Ct))?.Ref.Hash);
        await CollectAsync(os.Loader);
        Assert.Empty(os.Loader.Lingering());
        Assert.Empty(os.Failures);
    }

    [Fact]
    public async Task ADeniedUpdateKeepsTheOldVersion()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        var first = await DeployApproved(os, "hs5");
        var update = await os.Synapses.Deploy(Brain("hs5"), HsSource.Of(HsSource.WithDailySchedule), None, Ct);
        Assert.Equal(DeployStatus.Staged, update.Status);

        await os.Confirmations.Deny(update.Installs["hs.week"].Reason!);
        await os.Idle();

        var listed = Assert.Single(await os.Synapses.List(Brain("hs5"), Ct));
        Assert.Equal((DeployStatus.Deployed, first.Hash, (string?)null), (listed.Status, listed.Hash, listed.StagedHash));
        Assert.Empty(os.Catalog.NeedsOf("hs.week").Schedules);
        var record = await os.Get<IInstalls>(NeuronId.Parse("hs5/synapse.installs/default")).Describe("hs.week", Ct);
        Assert.Equal(os.Catalog.NeedsOf("hs.week").Hash(), record?.NeedsHash);
        await Pay(os, "hs5").Charge(50m);
        await os.Idle();
        Assert.Equal(50m, await Spent(os, "hs5"));
        await CollectAsync(os.Loader);
        Assert.Empty(os.Loader.Lingering());
        Assert.Empty(os.Failures);
    }

    [Fact]
    public async Task RetireFreesTheContext()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        var first = await DeployApproved(os, "hs7");

        var retired = await os.Synapses.Retire(Brain("hs7"), HsSource.Key, Ct);
        await os.Idle();

        Assert.Equal((DeployStatus.Retired, first.Hash), (retired.Status, retired.Hash));
        Assert.False(os.Catalog.States.ContainsKey("hs.week"));
        Assert.Null(await os.Get<IInstalls>(NeuronId.Parse("hs7/synapse.installs/default")).Describe("hs.week", Ct));
        Assert.Empty(await os.Synapses.List(Brain("hs7"), Ct));
        var deployment7 = os.Get<IUnitDeployment>(NeuronId.Parse($"hs7/synapse.deployment/{HsSource.Key}"));
        Assert.Null(await deployment7.Ref(UnitView.Live, Ct));
        await CollectAsync(os.Loader);
        Assert.Empty(os.Loader.Lingering());
        Assert.Equal(DeployStatus.Refused, (await os.Synapses.Retire(Brain("hs7"), HsSource.Key, Ct)).Status);
        Assert.Empty(os.Failures);
    }

    [Fact]
    public async Task ADeployOverAStageCancelsItsAsk()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        await DeployApproved(os, "hs8");
        var installs = NeuronId.Parse("hs8/synapse.installs/default");
        var first = await os.Synapses.Deploy(Brain("hs8"), HsSource.Of(HsSource.WithDailySchedule), None, Ct);
        Assert.Equal(DeployStatus.Staged, first.Status);
        var firstPlan = first.Installs["hs.week"].Reason!;

        var second = await os.Synapses.Deploy(Brain("hs8"), HsSource.Of(HsSource.WithEveningSchedule), None, Ct);
        await os.Idle();

        Assert.Equal(DeployStatus.Staged, second.Status);
        var pending = await os.Get<IInstalls>(installs).Pending(Ct);
        Assert.DoesNotContain(pending, p => p.PlanId == firstPlan);
        Assert.Contains(pending, p => p.PlanId == second.Installs["hs.week"].Reason);
        Assert.Contains(os.Journal(installs.Brain).Signals(installs), s => s.Signal is InstallDenied { Reason: "superseded" } d && d.PlanId == firstPlan);
        Assert.Equal(second.Hash, Assert.Single(await os.Synapses.List(Brain("hs8"), Ct)).StagedHash);
        await CollectAsync(os.Loader);
        Assert.Empty(os.Loader.Lingering());
        Assert.Empty(os.Failures);
    }

    [Fact]
    public async Task AnAutoApprovedInstallCompletesWithoutDeadlock()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        os.Confirmations.ApproveAll();
        var installs = os.Get<IInstalls>(NeuronId.Parse("hs9/synapse.installs/default"));

        var deployed = await os.Synapses.Deploy(Brain("hs9"), HsSource.Of(HsSource.Budget), None, Ct);
        await os.Idle();
        var staged = await os.Synapses.Deploy(Brain("hs9"), HsSource.Of(HsSource.WithDailySchedule), None, Ct);
        await os.Idle();

        Assert.Equal(DeployStatus.Deployed, deployed.Status);
        Assert.Equal(DeployStatus.Staged, staged.Status);
        Assert.Equal(os.Catalog.NeedsOf("hs.week").Hash(), (await installs.Describe("hs.week", Ct))?.NeedsHash);
        var listed = Assert.Single(await os.Synapses.List(Brain("hs9"), Ct));
        Assert.Equal((DeployStatus.Deployed, staged.Hash), (listed.Status, listed.Hash));
        await CollectAsync(os.Loader);
        Assert.Empty(os.Loader.Lingering());
        Assert.Empty(os.Failures);
    }
}
