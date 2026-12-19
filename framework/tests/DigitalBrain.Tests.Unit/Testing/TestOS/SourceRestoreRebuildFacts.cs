using DigitalBrain.Confirmation;
using DigitalBrain.Units;
using static DigitalBrain.Testing.Tests.Unit.Host.SourceRestoreFacts;

namespace DigitalBrain.Testing.Tests.Unit.Host;

public sealed class SourceRestoreRebuildFacts
{
    [Fact]
    public async Task SourceRestoreBoundaryAndInstallPlan()
    {
        await ResolvingAfterRestartSucceedsWithoutRecompile();
        await AStoredBuildOutsideTheBoundaryIsNotRestoredAndIsListedAsRebuildRequired();
        await ARecordWithoutSlotsStillResolves();
        await ApprovingAnAskRaisedBeforeARestartRestoresTheAliasAndInstallsIt();
        await AnInstallPlanCarriesItsKindAndAlias();
        await ARestoreOfAnUnknownAliasIsFalse();
    }

    private static async Task ResolvingAfterRestartSucceedsWithoutRecompile()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        _ = await DeployApproved(os, "sr8");
        await os.Restart();

        using var handle = await os.Resolver.Resolve(Brain("sr8"), "hs.week", UnitView.Live, Ct);
        Assert.NotNull(handle);
        Assert.Contains("hs.week", handle.Catalog.States.Keys);
    }

    private static async Task AStoredBuildOutsideTheBoundaryIsNotRestoredAndIsListedAsRebuildRequired()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        _ = await DeployApproved(os, "sr9");
        var deployment = os.Get<IUnitDeployment>(NeuronId.Parse($"sr9/synapse.deployment/{HsSource.Key}"));
        var liveRef = (await deployment.Ref(UnitView.Live, Ct))!;

        await deployment.Refuse(liveRef.Value.Hash, "System.Runtime.CompilerServices.RuntimeHelpers.Box", Ct);
        await os.Idle();

        Assert.Null(await os.Resolver.Resolve(Brain("sr9"), "hs.week", UnitView.Live, Ct));

        var listed = Assert.Single(await os.Synapses.List(Brain("sr9"), Ct));
        Assert.Equal(DeployStatus.RebuildRequired, listed.Status);
        Assert.Contains("System.Runtime.CompilerServices.RuntimeHelpers.Box", listed.Reason, StringComparison.Ordinal);
    }

    private static async Task ARecordWithoutSlotsStillResolves()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        _ = await DeployApproved(os, "sr11");
        await os.Restart();

        using var handle = await os.Resolver.Resolve(Brain("sr11"), "hs.week", UnitView.Live, Ct);
        Assert.NotNull(handle);
    }

    private static async Task ApprovingAnAskRaisedBeforeARestartRestoresTheAliasAndInstallsIt()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        var outcome = await os.Synapses.Deploy(Brain("sr12"), HsSource.Of(HsSource.Budget), None, Ct);
        Assert.Equal(InstallStatus.Pending, outcome.Installs["hs.week"].Status);
        await os.Idle();

        await os.Restart();
        await os.Confirmations.Approve(outcome.Installs["hs.week"].Reason!);
        await os.Idle();

        var journal = os.Journal(Brain("sr12")).Signals(NeuronId.Parse("sr12/synapse.installs/default"));
        Assert.DoesNotContain(journal, s => s.Signal is InstallDenied);
        Assert.Contains(journal, s => s.Signal is Installed { Alias: "hs.week" });
        using var handle = await os.Resolver.Resolve(Brain("sr12"), "hs.week", UnitView.Live, Ct);
        Assert.NotNull(handle);
    }

    private static async Task AnInstallPlanCarriesItsKindAndAlias()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        var outcome = await os.Synapses.Deploy(Brain("sr13"), HsSource.Of(HsSource.Budget), None, Ct);
        await os.Idle();

        var asked = Assert.Single(os.Confirmations.Waiting, r => r.PlanId == outcome.Installs["hs.week"].Reason);
        Assert.Equal((ConfirmationPlan.SynapseInstallKind, "synapse.install", "hs.week"), (asked.Plan.Kind, asked.Plan.Kind, asked.Plan.Subject));
        Assert.StartsWith("install:hs.week:", asked.PlanId, StringComparison.Ordinal);
    }

    private static async Task ARestoreOfAnUnknownAliasIsFalse()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        _ = await DeployApproved(os, "sr5");

        Assert.Null(await os.Resolver.Resolve(Brain("sr5"), "hs.nothing", UnitView.Live, Ct));
    }
}
