using System.Runtime.CompilerServices;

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
    NeuronSelector Source,
    NeuronSelector Target) : ISynapse
{
    public SynapseEffect Evaluate(in SynapseContext context)
        => context.Stimulus.Payload is CalculateRequested { Operation: CalculatorOp.Divide, Right: 0d }
            ? SynapseEffect.Block
            : SynapseEffect.None;
}

public sealed class CalculatorNeuron(NeuronId id) : NeuronBase(id)
{
    public override async IAsyncEnumerable<Signal> ReactAsync(
        IReadOnlyList<SignalEnvelope> stimuli,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        foreach (var stimulus in stimuli)
        {
            ct.ThrowIfCancellationRequested();
            if (stimulus.Payload is not CalculateRequested req) { continue; }
            var result = req.Operation switch
            {
                CalculatorOp.Add => req.Left + req.Right,
                CalculatorOp.Subtract => req.Left - req.Right,
                CalculatorOp.Multiply => req.Left * req.Right,
                CalculatorOp.Divide => req.Left / req.Right,
                _ => throw new ArgumentOutOfRangeException(nameof(stimuli)),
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
            new Synapse(
                new SynapseId("calc:route"),
                NeuronSelector.Any,
                NeuronSelector.For(neuronId),
                0.9f,
                signalType: SignalTypes.Of<CalculateRequested>()),
            ct);

        await brain.ConnectAsync(
            new DivideByZeroVetoSynapse(
                new SynapseId("calc:divisor-not-zero"),
                NeuronSelector.Any,
                NeuronSelector.For(neuronId)),
            ct);

        return neuronId;
    }
}
