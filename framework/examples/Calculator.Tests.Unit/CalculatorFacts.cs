using DigitalBrain.Testing;
using Xunit;

namespace DigitalBrain.Examples.Calculator.Tests.Unit;

public sealed class CalculatorFacts
{
    [Theory]
    [InlineData(6, CalculatorOp.Add, 4, 10)]
    [InlineData(10, CalculatorOp.Subtract, 3, 7)]
    [InlineData(5, CalculatorOp.Multiply, 6, 30)]
    [InlineData(20, CalculatorOp.Divide, 4, 5)]
    public async Task CalculatorNeuronComputesValidOperations(double left, CalculatorOp op, double right, double expected)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("calc-unit");
        _ = await CalculatorBrainWiring.MountCalculatorAsync(host.Brain, ct);

        var reply = await host.Brain.AskAsync<CalculationCompleted>(new CalculateRequested(left, op, right), ct: ct);
        Assert.Equal(expected, reply.Result);
    }

    [Fact]
    public async Task DivisorNotZeroVetoBlocksDivisionByZeroBeforeCalculatorRuns()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("calc-veto");
        var neuronId = await CalculatorBrainWiring.MountCalculatorAsync(host.Brain, ct);

        var wave = await host.StimulateAndRecordAsync(new CalculateRequested(10, CalculatorOp.Divide, 0), ct: ct);
        var veto = WaveAssertions.AssertVetoed(wave, neuronId);
        Assert.Contains("zero", veto.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(wave, static e => e.Payload is CalculationCompleted);
    }
}
