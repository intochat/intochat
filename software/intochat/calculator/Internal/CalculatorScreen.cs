using IntoChat.Software.Calculator.Contracts;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Calculator.Internal;

[GenerateSerializer, Alias("intochat.calculator.view-state")]
internal sealed record CalculatorViewState
{
    [Id(0)] public string Display { get; init; } = "0";
    [Id(1)] public string? Status { get; init; }
    [Id(2)] public CalculationEntry[] Tape { get; init; } = [];
}

[GrainType(ScreenAlias)]
[Screen(ScreenAlias, Title = "Calculator", Icon = "calculate", Category = "Utilities")]
internal sealed class CalculatorScreen(
    [PersistentState("calculator-screen", "brain-state")] IPersistentState<CalculatorViewState> state)
    : Screen<CalculatorViewState>(state)
{
    public const string ScreenAlias = "app.calculator";

    [On]
    public async Task On(EvaluateExpressionCommand signal)
    {
        var calculator = Get<ICalculator>(ICalculator.DefaultKey);
        var entry = await calculator.EvaluateAsync(signal.Expression);
        if (entry.Succeeded)
        {
            var tape = await calculator.GetHistoryAsync();
            await Show(State with
            {
                Display = entry.FormattedResult,
                Status = null,
                Tape = tape,
            });
        }
        else
        {
            await Show(State with
            {
                Status = entry.Error,
            });
        }
    }

    [On]
    public async Task On(ClearCalculatorCommand signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var calculator = Get<ICalculator>(ICalculator.DefaultKey);
        await calculator.ClearHistoryAsync();
        await Show(new CalculatorViewState());
    }

    protected override View Render(CalculatorViewState state)
    {
        var items = new List<Node>
        {
            new Text(state.Display),
        };

        if (!string.IsNullOrWhiteSpace(state.Status))
        {
            items.Add(new Text(state.Status));
        }

        foreach (var entry in state.Tape)
        {
            items.Add(new Text($"{entry.Expression} = {entry.FormattedResult}"));
        }

        return new View("Calculator", new Column([.. items]));
    }
}
