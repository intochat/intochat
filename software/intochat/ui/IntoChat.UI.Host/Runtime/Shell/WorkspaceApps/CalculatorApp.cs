using IntoChat.UI;
using IntoChat.UI.Host.Contracts.WorkspaceApps;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;
using static IntoChat.UI.Kit;

namespace IntoChat.Apps.WorkspaceApps;

[Signal("calculator.evaluate")]
public sealed partial record CalculatorEvaluateSignal(string Expression) : Signal;

[Signal("calculator.clear")]
public sealed partial record CalculatorClearSignal : Signal;

[GenerateSerializer, Alias("app.calculator.state")]
public sealed partial record CalculatorAppState(
    [property: Id(0)] string Display,
    [property: Id(1)] CalculatorEntry[] Tape,
    [property: Id(2)] string Status)
{
    public CalculatorAppState() : this("0", [], "Ready.") { }
}

[GrainType("app.calculator"), Screen("app.calculator", Title = "Calculator", Icon = "calculator", Category = "Tools")]
public sealed partial class CalculatorApp : WorkbenchScreenBase<CalculatorAppState>
{
    private readonly CalculatorEngineNeuron _localEngine = new();

    [ActivatorUtilitiesConstructor]
    public CalculatorApp([PersistentState("app-calculator", "brain-state")] IPersistentState<CalculatorAppState> state)
        : base(state)
    {
    }

    internal CalculatorApp() : this(new InMemoryPersistentState<CalculatorAppState>()) { }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<CalculatorApp>(
        "calculator",
        "1.0.0",
        description: "Deterministic scientific calculator with expression history tape.",
        operations:
        [
            new("evaluate", "Evaluate a mathematical expression."),
            new("clear", "Clear the calculator history tape."),
        ]);

    public new CalculatorAppState State => base.State;

    public View Render() => PreviewView(State);

    [On]
    public async Task Evaluate(CalculatorEvaluateSignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var engine = (IsAttached ? TryNeuron<ICalculatorEngine>("default") : null) ?? _localEngine;
        var entry = await engine.Evaluate(signal.Expression);
        var tape = await engine.History();
        var display = entry.Error is null ? entry.FormattedResult : State.Display;
        var status = entry.Error ?? $"{entry.Expression} = {entry.FormattedResult}";
        await Show(new CalculatorAppState(display, tape, status));
    }

    [On]
    public async Task Clear(CalculatorClearSignal _)
    {
        var engine = (IsAttached ? TryNeuron<ICalculatorEngine>("default") : null) ?? _localEngine;
        await engine.ClearHistory();
        await Show(new CalculatorAppState("0", [], "History cleared."));
    }

    protected override Node RenderNode(CalculatorAppState state)
    {
        var rows = state.Tape
            .Select(static e => (IReadOnlyList<string>)[e.Expression, e.FormattedResult])
            .ToArray();
        return VStack(
            Space.Md,
            new Heading("Calculator", 2, state.Status),
            new Text(state.Display),
            new DataTable("History Tape", ["Expression", "Result"], rows, From: "Calculator"));
    }
}
