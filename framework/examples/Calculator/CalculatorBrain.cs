using System.Runtime.CompilerServices;
using DigitalBrain.Engine.Synapses;

namespace DigitalBrain.Examples.Calculator;

public enum CalculatorOp
{
    Add = 0,
    Subtract = 1,
    Multiply = 2,
    Divide = 3,
}

public sealed record CalculateRequested(double Left, CalculatorOp Operation, double Right) : Signal;

public sealed record CalculationCompleted(double Result) : Signal;

public sealed record DivideByZeroVetoSynapse(
    SynapseId Id,
    NeuronTarget Source,
    NeuronTarget Target) : IResonanceSynapse
{
    public ResonanceSynapseEffect Evaluate(in ResonanceSynapseContext context)
        => context.Impulse.Signal is CalculateRequested { Operation: CalculatorOp.Divide, Right: 0d }
            ? ResonanceSynapseEffect.Block
            : ResonanceSynapseEffect.None;
}

public sealed class CalculatorNeuron(NeuronId id) : INeuron
{
    public NeuronId Id { get; } = id;

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (signals.Span[i] is not CalculateRequested req) { continue; }
            var result = req.Operation switch
            {
                CalculatorOp.Add => req.Left + req.Right,
                CalculatorOp.Subtract => req.Left - req.Right,
                CalculatorOp.Multiply => req.Left * req.Right,
                CalculatorOp.Divide => req.Left / req.Right,
                _ => throw new ArgumentOutOfRangeException(nameof(signals)),
            };

            yield return new CalculationCompleted(result);
        }

        await Task.CompletedTask;
    }
}

public static class CalculatorBrainWiring
{
    public static async ValueTask<NeuronId> MountCalculatorAsync(IBrain brain, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(brain);
        var neuronId = new NeuronId(brain.Id, "calculator", "default");
        await brain.MountAsync(new CalculatorNeuron(neuronId), ct);

        await brain.ConnectAsync(
            new WeightedSynapse(
                new SynapseId("calc:route"),
                NeuronTarget.All,
                NeuronTarget.Of(neuronId),
                baseWeight: 0.9f,
                isPlastic: true,
                signalType: SignalTypes.Of<CalculateRequested>()),
            ct);

        await brain.ConnectAsync(
            new DivideByZeroVetoSynapse(
                new SynapseId("calc:divisor-not-zero"),
                NeuronTarget.All,
                NeuronTarget.Of(neuronId)),
            ct);

        return neuronId;
    }
}
