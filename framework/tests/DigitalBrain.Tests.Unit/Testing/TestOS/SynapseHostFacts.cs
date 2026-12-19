using DigitalBrain.Modules;
using DigitalBrain.Units;
using OS = DigitalBrain.Testing.TestOS;

namespace DigitalBrain.Testing.Tests.Unit.Host;

[Collection(AlcUnloadCollection.Name)]
public sealed class SynapseHostFacts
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
    public async Task DeployCompilesLoadsInstallsAndRuns()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        var outcome = await DeployApproved(os, "hs1");
        var pay = Pay(os, "hs1");

        await pay.Charge(250m);
        await pay.Charge(100m);
        await os.Idle();

        Assert.Equal(350m, await Spent(os, "hs1"));
        var listed = Assert.Single(await os.Synapses.List(Brain("hs1"), Ct));
        Assert.Equal("hs.week", Assert.Single(listed.Aliases));
        Assert.Equal(DeployStatus.Deployed, listed.Status);
        Assert.Equal(outcome.Hash, listed.Hash);
        var deployment = os.Get<IUnitDeployment>(NeuronId.Parse($"hs1/synapse.deployment/{HsSource.Key}"));
        Assert.Equal(outcome.Hash, (await deployment.Build(outcome.Hash!, Ct))?.Ref.Hash);
        Assert.Equal(DeployStatus.Unchanged, (await os.Synapses.Deploy(Brain("hs1"), HsSource.Of(HsSource.Budget), None, Ct)).Status);
        Assert.Empty(os.Failures);
    }

    [Fact]
    public async Task ACompileErrorDeploysNothing()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        var first = await DeployApproved(os, "hs2");

        var broken = await os.Synapses.Deploy(Brain("hs2"), HsSource.Of(HsSource.Broken), None, Ct);

        Assert.Equal(DeployStatus.Failed, broken.Status);
        Assert.Contains(broken.Diagnostics, d => d.File == "Budget.cs" && d.Line == 22);
        Assert.Empty(broken.Installs);
        await CollectAsync(os.Loader);
        Assert.Empty(os.Loader.Lingering());
        Assert.Equal(first.Hash, Assert.Single(await os.Synapses.List(Brain("hs2"), Ct)).Hash);
        await Pay(os, "hs2").Charge(50m);
        await os.Idle();
        Assert.Equal(50m, await Spent(os, "hs2"));
    }

    [Fact]
    public async Task ANeedNeutralUpdateSwapsSilently()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        await DeployApproved(os, "hs3");
        var asked = os.Confirmations.Requested.Count;

        var update = await os.Synapses.Deploy(Brain("hs3"), HsSource.Of(HsSource.Cap200), None, Ct);
        await os.Idle();

        Assert.Equal(DeployStatus.Deployed, update.Status);
        Assert.Equal(InstallStatus.Unchanged, update.Installs["hs.week"].Status);
        Assert.Equal(asked, os.Confirmations.Requested.Count);
        Assert.Equal(update.Hash, Assert.Single(await os.Synapses.List(Brain("hs3"), Ct)).Hash);
        await Pay(os, "hs3").Charge(50m);
        await os.Idle();
        Assert.Equal(100m, await Spent(os, "hs3"));
        await CollectAsync(os.Loader);
        Assert.Empty(os.Loader.Lingering());
        Assert.Empty(os.Failures);
    }

    [Fact]
    public async Task TwoSourcesCannotClaimOneAlias()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        var first = await DeployApproved(os, "hs6");

        await Task.Run(() => AssertRivalRefused(os, first.Hash!), Ct);
        await os.Idle();
        await CollectAsync(os.Loader);
        Assert.Empty(os.Loader.Lingering());
        await Pay(os, "hs6").Charge(50m);
        await os.Idle();
        Assert.Equal(50m, await Spent(os, "hs6"));
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static async Task AssertRivalRefused(OS os, string firstHash)
    {
        var rival = await os.Synapses.Deploy(Brain("hs6"), HsSource.Of(HsSource.Rival, "Me.Rival"), None, Ct);

        Assert.Equal(DeployStatus.Refused, rival.Status);
        Assert.Contains("'hs.week'", rival.Reason, StringComparison.Ordinal);
        Assert.Contains(HsSource.Key, rival.Reason, StringComparison.Ordinal);
        Assert.Empty(rival.Installs);
        Assert.Equal(firstHash, Assert.Single(await os.Synapses.List(Brain("hs6"), Ct)).Hash);
        var rivalDeployment = os.Get<IUnitDeployment>(NeuronId.Parse("hs6/synapse.deployment/Me.Rival"));
        Assert.Null(await rivalDeployment.Ref(UnitView.Live, Ct));
    }
}
