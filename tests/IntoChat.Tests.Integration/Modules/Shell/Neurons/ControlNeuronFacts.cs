using IntoChat.Testing;
using IntoChat.Tests;

namespace IntoChat.Modules.Flutter.Tests;

// The plain Flutter neurons (06-04), one fact body per behaviour. The Unit tier runs each on TestOS; the Integration tier
// compiles this same file and runs each on TestOS and on SiloHost.Local, so the same fact holds on both runtimes (R4-05).
public sealed class ControlNeuronFacts(FlutterFixture fixture) : IClassFixture<FlutterFixture>
{
    private static readonly TimeSpan Within = TimeSpan.FromSeconds(20);

    public static TheoryData<NeuronRuntimeKind> Kinds => FlutterFixture.Kinds;

    [Theory, MemberData(nameof(Kinds))]
    public async Task ComputeNeuronReturnsDefaultUsageAndRecordsNewUsage(NeuronRuntimeKind kind)
    {
        var runtime = await fixture.Runtime(kind);
        using var person = runtime.As(Who.Person);
        // The person reads only the brain's own compute neuron, keyed compute (task 7 ruling: ComputeNeuron.EnsureAuthorized).
        var id = runtime.Id("ui.compute", "compute");
        var compute = runtime.Get<IntoChat.Modules.Flutter.Compute.ICompute>(id);

        var initial = await compute.Read();
        Assert.Equal(0L, initial.SpentMicros);
        Assert.Empty(initial.Rows);

        var updated = await compute.Record("creator", 500_000L);
        Assert.Equal(500_000L, updated.SpentMicros);
        Assert.Contains(updated.Rows, r => r.Key == "creator" && r.Micros == 500_000L && r.Count == 1L);
    }
}
