using System.Globalization;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;

namespace DigitalBrain.Examples.Calculator;

[Signal("calculator.open")]
public sealed record CalculatorOpen : Signal;

[Signal("calculator.clear")]
public sealed record CalculatorClear : Signal;

[Signal("calculator.press")]
public sealed record CalculatorPress(string Key = "0") : Signal;

public sealed record CalculatorState(
    string Display,
    double? Accumulator = null,
    string? PendingOperator = null,
    bool ResetNext = false)
{
    public CalculatorState() : this("0")
    {
    }

    public CalculatorState Apply(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return this;
        }

        var token = key.Trim();
        if (token is "C" or "c")
        {
            return new CalculatorState();
        }

        if (token.Length == 1 && char.IsAsciiDigit(token[0]))
        {
            var nextDisplay = ResetNext || Display == "0" ? token : Display + token;
            return this with { Display = nextDisplay, ResetNext = false };
        }

        return token switch
        {
            "+" or "-" or "*" or "/" => ApplyOperator(token),
            "=" => ApplyEquals(),
            _ => this,
        };
    }

    internal (string? Operator, double Divisor) Pending(string? key)
    {
        var token = key?.Trim();
        var evaluates = token is "=" or "+" or "-" or "*" or "/"
            && PendingOperator is not null && Accumulator is not null && (token == "=" || !ResetNext);
        return evaluates && double.TryParse(Display, NumberStyles.Float, CultureInfo.InvariantCulture, out var divisor)
            ? (PendingOperator, divisor)
            : (null, 1d);
    }

    private CalculatorState ApplyOperator(string token)
    {
        var current = ParseDisplay();
        var value = PendingOperator is not null && Accumulator is { } acc && !ResetNext
            ? Evaluate(acc, current, PendingOperator)
            : current;
        return new CalculatorState(Format(value), value, token, ResetNext: true);
    }

    private CalculatorState ApplyEquals()
    {
        if (PendingOperator is not { } op || Accumulator is not { } left)
        {
            return this;
        }

        var right = ParseDisplay();
        return new CalculatorState(Format(Evaluate(left, right, op)));
    }

    private double ParseDisplay()
        => double.TryParse(Display, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0d;

    private static double Evaluate(double left, double right, string op) => op switch
    {
        "+" => left + right,
        "-" => left - right,
        "*" => left * right,
        "/" => left / right,
        _ => right,
    };

    private static string Format(double value) => value.ToString("G15", CultureInfo.InvariantCulture);
}

[Neuron("app.calculator")]
public sealed class CalculatorScreen : Screen<CalculatorState>
{
    protected override View Render(CalculatorState state)
        => new("Calculator", new Column([new Text(state.Display)]));

    [On]
    public Task Open(CalculatorOpen signal) => Show(State);

    [On]
    public Task Clear(CalculatorClear signal) => Show(new CalculatorState());

    [On]
    public async Task Press(CalculatorPress signal)
    {
        var (pending, divisor) = State.Pending(signal.Key);
        await Check(nameof(Press), new DivisorNotZero(pending, divisor)).ConfigureAwait(true);
        await Show(State.Apply(signal.Key)).ConfigureAwait(true);
    }
}
