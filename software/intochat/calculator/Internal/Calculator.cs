using System.Globalization;
using Microsoft.Extensions.Options;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Calculator.Internal;

[GenerateSerializer, Alias("intochat.calculator.state")]
internal sealed record CalculatorState
{
    [Id(0)] public CalculationEntry[] Tape { get; init; } = [];
}

[GrainType(ICalculator.TypeName)]
internal sealed class Calculator(
    [PersistentState("calculator", "brain-state")] IPersistentState<CalculatorState> state,
    IOptions<CalculatorOptions> options,
    TimeProvider clock) : Entity<CalculatorState>(state), ICalculator
{
    public async Task<CalculationEntry> EvaluateAsync(string expression, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var now = clock.GetUtcNow();
        if (string.IsNullOrWhiteSpace(expression))
        {
            return new CalculationEntry(string.Empty, null, string.Empty, now, "Expression cannot be empty.");
        }

        var trimmed = expression.Trim();
        if (!ExpressionEvaluator.TryEvaluate(trimmed, out var value, out var error))
        {
            return new CalculationEntry(trimmed, null, string.Empty, now, error);
        }

        var cfg = options.Value;
        var formatted = value.ToString($"G{cfg.SignificantDigits}", CultureInfo.InvariantCulture);
        var entry = new CalculationEntry(trimmed, value, formatted, now);

        var nextTape = State.Tape.Length >= cfg.MaxTapeEntries
            ? [.. State.Tape.AsSpan(State.Tape.Length - cfg.MaxTapeEntries + 1), entry]
            : (CalculationEntry[])[.. State.Tape, entry];

        await Save(State with { Tape = nextTape }, new CalculationEvaluated(entry, nextTape.Length));
        return entry;
    }

    public Task<CalculationEntry[]> GetHistoryAsync(CancellationToken ct = default)
        => Task.FromResult(State.Tape);

    public async Task ClearHistoryAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await Save(new CalculatorState(), new CalculationHistoryCleared());
    }
}
