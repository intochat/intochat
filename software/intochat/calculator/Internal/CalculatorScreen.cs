using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Software.Calculator.Contracts;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Calculator.Internal;

[GenerateSerializer, Alias("intochat.calculator.view-state")]
internal sealed record CalculatorViewState
{
    [Id(0)] public string Display { get; init; } = "0";
    [Id(1)] public string? Status { get; init; }
    [Id(2)] public CalculationEntry[] Tape { get; init; } = [];
    [Id(3)] public string ExpressionBuffer { get; init; } = "";
}

[Signal("calculator.open")]
public sealed record CalculatorOpen : Signal;

[Signal("calculator.ui.set-expression")]
public sealed record CalculatorSetExpression(string? Value = null) : Signal;

[Signal("calculator.ui.press-key")]
public sealed record CalculatorPressKey(string Key) : Signal;

[Signal("calculator.ui.evaluate-current")]
public sealed record CalculatorEvaluateCurrent : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(CalculatorViewState))]
[JsonSerializable(typeof(CalculationEntry))]
internal sealed partial class CalculatorScreenJsonContext : JsonSerializerContext;

[GrainType(ScreenAlias)]
[OwnerSurface]
[Screen(ScreenAlias, Title = "Calculator", Icon = "calculator", Category = "Utilities", Dock = 11, Role = WindowRole.Utility, Width = 380, Height = 540, MinWidth = 340, MinHeight = 460, Placement = WindowPlacement.CenterParent)]
internal sealed class CalculatorScreen(
    [PersistentState("calculator-screen-v5", "brain-state")] IPersistentState<CalculatorViewState> state)
    : Screen<CalculatorViewState>(state), ICalculatorScreen
{
    public const string ScreenAlias = "app.calculator";

    private static readonly (string Key, string Label, ButtonVariant Variant)[] KeypadButtons =
    [
        ("C", "C", ButtonVariant.Secondary),
        ("(", "(", ButtonVariant.Secondary),
        (")", ")", ButtonVariant.Secondary),
        ("/", "÷", ButtonVariant.Secondary),
        ("7", "7", ButtonVariant.Ghost),
        ("8", "8", ButtonVariant.Ghost),
        ("9", "9", ButtonVariant.Ghost),
        ("*", "×", ButtonVariant.Secondary),
        ("4", "4", ButtonVariant.Ghost),
        ("5", "5", ButtonVariant.Ghost),
        ("6", "6", ButtonVariant.Ghost),
        ("-", "-", ButtonVariant.Secondary),
        ("1", "1", ButtonVariant.Ghost),
        ("2", "2", ButtonVariant.Ghost),
        ("3", "3", ButtonVariant.Ghost),
        ("+", "+", ButtonVariant.Secondary),
        ("^", "^", ButtonVariant.Secondary),
        ("0", "0", ButtonVariant.Ghost),
        (".", ".", ButtonVariant.Ghost),
        ("=", "=", ButtonVariant.Primary),
    ];

    static CalculatorScreen()
    {
        RuntimeProtocol.Register(CalculatorScreenJsonContext.Default);
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<CalculatorScreen>(
        "calculator",
        "1.6.0",
        description: "UI v5 deterministic scientific calculator with 4x5 keypad and persistent tabular-numeral tape.",
        operations:
        [
            new("open", "Open Calculator with 4x5 keypad and persistent tape."),
        ]);

    public View Render() => Preview(State);

    [On]
    public Task On(CalculatorOpen _)
        => Show(State);

    [On]
    public Task On(CalculatorSetExpression msg)
        => Show(State with { ExpressionBuffer = msg.Value ?? string.Empty });

    [On]
    public async Task On(CalculatorPressKey msg)
    {
        var key = (msg.Key ?? string.Empty).Trim();
        if (string.Equals(key, "C", StringComparison.OrdinalIgnoreCase))
        {
            await Show(State with { Display = "0", ExpressionBuffer = string.Empty, Status = null });
            return;
        }

        if (string.Equals(key, "=", StringComparison.Ordinal))
        {
            var expr = string.IsNullOrWhiteSpace(State.ExpressionBuffer) ? State.Display : State.ExpressionBuffer;
            await On(new EvaluateExpressionCommand(expr));
            return;
        }

        var nextBuffer = State.ExpressionBuffer + key;
        await Show(State with { ExpressionBuffer = nextBuffer, Display = nextBuffer, Status = null });
    }

    [On]
    public Task On(CalculatorEvaluateCurrent _)
    {
        var expr = string.IsNullOrWhiteSpace(State.ExpressionBuffer) ? State.Display : State.ExpressionBuffer;
        return On(new EvaluateExpressionCommand(expr));
    }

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
                ExpressionBuffer = entry.FormattedResult,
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
        var displayNodes = new List<Node>
        {
            new Panel(
                "panel:calc-display",
                [
                    Layout.VStack(
                        Space.Xs,
                        new Heading(state.Display, Level: 1, Subtitle: string.IsNullOrWhiteSpace(state.ExpressionBuffer) ? "Deterministic Scientific Engine" : state.ExpressionBuffer)),
                ],
                Title: "Display"),
            Layout.HStack(
                Space.Sm,
                new TextBox(
                    "textbox:calc-expression",
                    "Expression",
                    Value: state.ExpressionBuffer,
                    Placeholder: "Type expression, e.g. (128 * 4) + 32",
                    LiveChange: true).Sends(new CalculatorSetExpression()),
                new Button("btn:calc-eval", "Evaluate", Command: Sends(new CalculatorEvaluateCurrent()), Icon: "equal", Variant: ButtonVariant.Primary)),
        };

        if (!string.IsNullOrWhiteSpace(state.Status))
        {
            displayNodes.Add(new Banner("banner:calc-error", state.Status, Tone: "warning"));
        }

        displayNodes.Add(new Grid(
            4,
            [
                .. KeypadButtons.Select(b => new Button(
                    $"btn:key:{b.Key}",
                    b.Label,
                    Command: Sends(new CalculatorPressKey(b.Key)),
                    Variant: b.Variant)),
            ],
            Gap: 8));

        var tapeRows = state.Tape.Length > 0
            ? state.Tape.Reverse().Select(static e => new PropertyGridRow(e.Expression, e.FormattedResult, Copyable: true)).ToArray()
            : [new PropertyGridRow("Ready", "Enter an expression or tap the 4x5 keypad")];

        var tapePanel = new Panel(
            "panel:calc-tape",
            [
                Layout.VStack(
                    Space.Sm,
                    new PropertyGrid("grid:calc-tape", tapeRows),
                    new Button("btn:calc-clear", "Clear Tape", Command: Sends(new ClearCalculatorCommand()), Icon: "trash-2", Variant: ButtonVariant.Secondary)),
            ],
            Title: "HISTORY TAPE");

        return new View(
            "Calculator",
            new SplitPane(
                Leading: Layout.VStack(Space.Sm, [.. displayNodes]),
                Trailing: tapePanel,
                Ratio: 0.58, ShellFrame: true));
    }
}
