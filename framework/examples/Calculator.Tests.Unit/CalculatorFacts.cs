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

        var reply = await host.Brain.AskAsync<CalculationCompleted>(new CalculateRequested(left, op, right), ct);
        Assert.Equal(expected, reply.Signal.Result);
        await host.Brain.LearnAsync(reply.Cause, Outcome.Success, ct);
        await host.Brain.AssertPersonalDeltaPositiveAsync(new SynapseId("calc:route"), ct);
    }

    [Fact]
    public async Task DivisorNotZeroVetoBlocksDivisionByZeroBeforeCalculatorRuns()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("calc-veto");
        _ = await CalculatorBrainWiring.MountCalculatorAsync(host.Brain, ct);

        var wave = await host.PropagateAndRecordAsync(new CalculateRequested(10, CalculatorOp.Divide, 0), ct);
        Assert.DoesNotContain(wave, static i => i.Signal is CalculationCompleted);
    }
}
