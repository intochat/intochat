using System.Runtime.CompilerServices;
using DigitalBrain;

namespace IntoChat.Software.IntoChat.Calculator;

public sealed record CalcEvaluateRequested(double Left, string Operator, double Right) : Signal;

public sealed record CalcResultReady(double Value, string Display) : Signal;

public sealed class CalculatorScreenNeuron(NeuronId id) : INeuron
{
    public NeuronId Id { get; } = id;

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (signals.Span[i] is not CalcEvaluateRequested req) { continue; }
            if (req.Operator == "/" && req.Right == 0d) { continue; }
            var value = req.Operator switch
            {
                "+" => req.Left + req.Right,
                "-" => req.Left - req.Right,
                "*" => req.Left * req.Right,
                "/" => req.Left / req.Right,
                _ => 0d,
            };
            yield return new CalcResultReady(value, value.ToString("G12"));
        }

        await Task.CompletedTask;
    }
}
