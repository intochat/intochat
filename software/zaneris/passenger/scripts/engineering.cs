using System.Runtime.CompilerServices;
using DigitalBrain;

namespace IntoChat.Software.Zaneris.Passenger;

public sealed record SymbolEditRequested(string SymbolName, string FilePath) : Signal;

public sealed record SymbolInspectionPlanReady(string SymbolName, string FilePath, string[] OrderedSteps) : Signal;

public sealed class PassengerEngineeringNeuron(NeuronId id) : INeuron
{
    public NeuronId Id { get; } = id;

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (signals.Span[i] is not SymbolEditRequested req) { continue; }
            yield return new SymbolInspectionPlanReady(
                req.SymbolName,
                req.FilePath,
                ["find_symbol", "usages", "edit", $"diagnostics:{req.FilePath}"]);
        }

        await Task.CompletedTask;
    }
}
