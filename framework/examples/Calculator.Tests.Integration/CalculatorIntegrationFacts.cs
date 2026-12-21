using DigitalBrain.Testing;
using DigitalBrain.Testing.Silo;
using Xunit;

namespace DigitalBrain.Examples.Calculator.Tests.Integration;

public sealed class CalculatorIntegrationFacts
{
    [Fact]
    public async Task CalculatorRunsEndToEndThroughSiloConformanceFixture()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = new SiloConformanceFixture();
        var host = fixture.CreateHost("calc-integration");
        _ = await CalculatorBrainWiring.MountCalculatorAsync(host.Brain, ct);

        var sum = await host.Brain.AskAsync<CalculationCompleted>(new CalculateRequested(12, CalculatorOp.Add, 30), ct: ct);
        Assert.Equal(42, sum.Result);

        var blockedWave = await host.StimulateAndRecordAsync(new CalculateRequested(42, CalculatorOp.Divide, 0), ct: ct);
        Assert.DoesNotContain(blockedWave, static e => e.Payload is CalculationCompleted);
    }
}
