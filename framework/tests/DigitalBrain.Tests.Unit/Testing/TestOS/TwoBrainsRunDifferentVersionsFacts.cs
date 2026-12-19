using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Units;
using DigitalBrain.Testing.Tests.Unit.Host;
using OS = DigitalBrain.Testing.TestOS;
using Xunit;

namespace DigitalBrain.Testing.Tests.Unit.Host;

public sealed class TwoBrainsRunDifferentVersionsFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static BrainId Brain(string name) => NeuronId.Parse($"{name}/x/y").Brain;

    private static IHsPayments Pay(OS os, string brain) => os.Get<IHsPayments>(NeuronId.Parse($"{brain}/hs.payments/p"));

    private static async Task<decimal> Spent(OS os, string brain)
    {
        var state = await ((IBrainObserver)os).State(NeuronId.Parse($"{brain}/hs.week/default"), Ct);
        return state!.Value.GetProperty("spent").GetDecimal();
    }

    [Fact]
    public async Task TwoBrainsRunDifferentVersionsIsolated()
    {
        using var platform = TestStamp.Kernel();
        await using var os = OS.Local().Register<HsPayments>();
        var b1 = Brain("brain-a");
        var b2 = Brain("brain-b");

        await DeployAndApproveVersionAsync(os, b1, HsSource.Budget);
        await DeployAndApproveVersionAsync(os, b2, HsSource.Cap200);
        await os.Idle();

        await Pay(os, "brain-a").Charge(50m);
        await os.Idle();
        Assert.Equal(50m, await Spent(os, "brain-a"));

        await Pay(os, "brain-b").Charge(50m);
        await os.Idle();
        Assert.Equal(100m, await Spent(os, "brain-b"));

        Assert.Equal(DeployStatus.Retired, (await os.Synapses.Retire(b1, HsSource.Key, Ct)).Status);
        await os.Idle();

        await Pay(os, "brain-b").Charge(25m);
        await os.Idle();
        Assert.Equal(150m, await Spent(os, "brain-b"));
    }

    private static async Task DeployAndApproveVersionAsync(OS os, BrainId brain, string source)
    {
        var outcome = await os.Synapses.Deploy(brain, HsSource.Of(source), new Dictionary<string, IReadOnlyDictionary<string, string>>(), Ct);
        Assert.Equal(DeployStatus.Deployed, outcome.Status);
        await os.Confirmations.Approve(outcome.Installs["hs.week"].Reason!);
    }
}
