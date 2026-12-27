using IntoChat.Sdk.UI.Screens;
using Orleans;

namespace IntoChat.Software.Calculator.Contracts;

[GenerateSerializer, Alias("intochat.calculator.entry")]
public sealed record CalculationEntry(
    [property: Id(0)] string Expression,
    [property: Id(1)] double? Value,
    [property: Id(2)] string FormattedResult,
    [property: Id(3)] DateTimeOffset EvaluatedAt,
    [property: Id(4)] string? Error = null)
{
    public bool Succeeded => Error is null;
}

[GenerateSerializer, Signal("calculator.evaluated")]
public sealed record CalculationEvaluated(
    [property: Id(0)] CalculationEntry Entry,
    [property: Id(1)] int TapeLength) : Signal;

[GenerateSerializer, Signal("calculator.history.cleared")]
public sealed record CalculationHistoryCleared : Signal;

[GenerateSerializer, Signal("calculator.ui.evaluate")]
public sealed record EvaluateExpressionCommand([property: Id(0)] string Expression) : Signal;

[GenerateSerializer, Signal("calculator.ui.clear")]
public sealed record ClearCalculatorCommand : Signal;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface ICalculator : IGrainWithStringKey
{
    const string TypeName = "calculator";
    const string DefaultKey = "default";

    Task<CalculationEntry> EvaluateAsync(string expression, CancellationToken ct = default);

    Task<CalculationEntry[]> GetHistoryAsync(CancellationToken ct = default);

    Task ClearHistoryAsync(CancellationToken ct = default);
}

[NeuronAlias("app.calculator"), DefaultNeuronType("app.calculator")]
public interface ICalculatorScreen : IScreen;
