using System.Runtime.CompilerServices;
using DigitalBrain.Specifications;
using DigitalBrain.Synapses;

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

public sealed record DivisionByZeroSpecification : ISignalSpecification
{
    public bool IsSatisfiedBy(SignalEnvelope envelope)
        => envelope.Payload is CalculateRequested { Operation: CalculatorOp.Divide, Right: 0d };
}

public sealed class CalculatorNeuron(NeuronId id) : NeuronBase(id)
{
    protected override async IAsyncEnumerable<Signal> ReactAsync(
        SignalEnvelope stimulus,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (stimulus.Payload is not CalculateRequested req) { yield break; }
        var result = req.Operation switch
        {
            CalculatorOp.Add => req.Left + req.Right,
            CalculatorOp.Subtract => req.Left - req.Right,
            CalculatorOp.Multiply => req.Left * req.Right,
            CalculatorOp.Divide => req.Left / req.Right,
            _ => throw new ArgumentOutOfRangeException(nameof(stimulus)),
        };

        await Task.CompletedTask;
        yield return new CalculationCompleted(result);
    }
}

public static class CalculatorBrainWiring
{
    public static async ValueTask<NeuronId> MountCalculatorAsync(IBrain brain, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(brain);
        var neuronId = new NeuronId(brain.Id, new NeuronType("calculator"), new NeuronKey("default"));
        await brain.MountAsync(new CalculatorNeuron(neuronId), ct);

        await brain.ConnectAsync(
            new WeightedSynapse(
                new SynapseId("calc:route"),
                NeuronSpecifications.Any(),
                NeuronSpecifications.ForNeuron(neuronId),
                0.9f,
                SignalSpecifications.OfType<CalculateRequested>()),
            ct);

        await brain.ConnectAsync(
            new VetoSynapse(
                new SynapseId("calc:divisor-not-zero"),
                NeuronSpecifications.Any(),
                NeuronSpecifications.ForNeuron(neuronId),
                new DivisionByZeroSpecification(),
                "Division by zero is forbidden.",
                AuthorityRing.Kernel),
            ct);

        return neuronId;
    }
}
