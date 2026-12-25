using IntoChat.Contracts;
using Orleans;

namespace IntoChat.UI.Host.Contracts.WorkspaceApps;

[GenerateSerializer, Alias("intochat.calculator.entry")]
public sealed record CalculatorEntry(
    [property: Id(0)] string Expression,
    [property: Id(1)] double? Result,
    [property: Id(2)] string FormattedResult,
    [property: Id(3)] string? Error = null);

[NeuronAlias("calculator.engine"), DefaultNeuronType("calculator.engine"), DefaultNeuronKey("default")]
public interface ICalculatorEngine : IGrainWithStringKey
{
    Task<CalculatorEntry> Evaluate(string expression, CancellationToken ct = default);

    Task<CalculatorEntry[]> History(CancellationToken ct = default);

    Task ClearHistory(CancellationToken ct = default);
}
