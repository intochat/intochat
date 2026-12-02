using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Synapses;
using DigitalBrain.Testing;
using DigitalBrain.Units;
using OS = DigitalBrain.Testing.TestOS;

namespace DigitalBrain.Testing.Tests.Unit.Host;

public sealed record DeployerState
{
    public int Deploys { get; init; }
}

public interface IDeployer
{
    Task<string> Deploy(string text);
}

[Neuron("svc.deployer")]
public sealed class Deployer(SynapseCompiler? compiler = null, ISynapseHost? host = null) : Neuron<DeployerState>, IDeployer
{
    public async Task<string> Deploy(string text)
    {
        var resolvedCompiler = compiler ?? throw new InvalidOperationException("no compiler");
        var resolvedHost = host ?? throw new InvalidOperationException("no synapse host");
        var source = new SynapseSource(HsSource.Key, new Dictionary<string, string> { ["Budget.cs"] = text }, null);
        if (!resolvedCompiler.Compile(source).Success) { return "compile failed"; }
        var outcome = await resolvedHost.Deploy(Id.Brain, source, new Dictionary<string, IReadOnlyDictionary<string, string>>(), CancellationToken.None);
        return outcome.Status.ToString();
    }
}

public sealed class TestOSServicesFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ANeuronResolvesTheCompilerAndTheHostAndDeploysThroughThem()
    {
        using var platform = TestStamp.Kernel();
        await using var os = OS.Local().Register<Deployer>().Register<HsPayments>();

        Assert.Same(os.Synapses, os.Services.GetService(typeof(ISynapseHost)));
        var status = await os.Get<IDeployer>(NeuronId.Parse("sv1/svc.deployer/a")).Deploy(HsSource.Budget);
        await os.Idle();

        Assert.Equal(nameof(DeployStatus.Deployed), status);
        Assert.Equal(DeployStatus.Deployed, Assert.Single(await os.Synapses.List(NeuronId.Parse("sv1/x/y").Brain, Ct)).Status);
    }
}
