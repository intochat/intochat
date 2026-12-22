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
    string Id,
    NeuronTarget Source,
    NeuronTarget Target) : ISynapse
{
    public SynapseEffect Evaluate(in SynapseContext context)
        => context.Stimulus.Payload is CalculateRequested { Operation: CalculatorOp.Divide, Right: 0d }
            ? SynapseEffect.Block
            : SynapseEffect.None;
}

public sealed class CalculatorNeuron(NeuronId id) : NeuronBase(id)
{
    public override IAsyncEnumerable<Signal> ReactAsync(
        IReadOnlyList<SignalEnvelope> stimuli,
        CancellationToken ct = default)
        => Compute(stimuli, ct).ToAsyncEnumerable();

    private static IEnumerable<Signal> Compute(
        IReadOnlyList<SignalEnvelope> stimuli,
        CancellationToken ct)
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
                "calc:route",
                NeuronTarget.All,
                NeuronTarget.Of(neuronId),
                0.9f,
                signalType: SignalTypes.Of<CalculateRequested>()),
            ct);

        await brain.ConnectAsync(
            new DivideByZeroVetoSynapse(
                "calc:divisor-not-zero",
                NeuronTarget.All,
                NeuronTarget.Of(neuronId)),
            ct);

        return neuronId;
    }
}
