using System.Globalization;
using IntoChat.UI.Host.Contracts.WorkspaceApps;
using Orleans;

namespace IntoChat.Apps.WorkspaceApps;

[GrainType("calculator.engine")]
public sealed class CalculatorEngineNeuron : Grain, ICalculatorEngine
{
    private readonly List<CalculatorEntry> _history = [];

    public Task<CalculatorEntry> Evaluate(string expression, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return Task.FromResult(new CalculatorEntry(expression ?? string.Empty, null, string.Empty, "Expression cannot be empty."));
        }

        try
        {
            var parser = new MathParser(expression);
            var value = parser.Parse();
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return Task.FromResult(new CalculatorEntry(expression, null, string.Empty, "Result is not finite."));
            }

            var formatted = value.ToString("G12", CultureInfo.InvariantCulture);
            var entry = new CalculatorEntry(expression.Trim(), value, formatted);
            _history.Add(entry);
            return Task.FromResult(entry);
        }
        catch (FormatException ex)
        {
            return Task.FromResult(new CalculatorEntry(expression.Trim(), null, string.Empty, ex.Message));
        }
    }

    public Task<CalculatorEntry[]> History(CancellationToken ct = default)
        => Task.FromResult<CalculatorEntry[]>([.. _history]);

    public Task ClearHistory(CancellationToken ct = default)
    {
        _history.Clear();
        return Task.CompletedTask;
    }

    private struct MathParser(string input)
    {
        private readonly string _input = input;
        private int _pos;

        public double Parse()
        {
            var result = ParseAdditive();
            SkipWhitespace();
            if (_pos < _input.Length) { throw new FormatException($"Unexpected character '{_input[_pos]}' at position {_pos}."); }
            return result;
        }

        private double ParseAdditive()
        {
            var left = ParseMultiplicative();
            while (true)
            {
                SkipWhitespace();
                if (Match('+')) { left += ParseMultiplicative(); }
                else if (Match('-')) { left -= ParseMultiplicative(); }
                else { return left; }
            }
        }

        private double ParseMultiplicative()
        {
            var left = ParsePower();
            while (true)
            {
                SkipWhitespace();
                if (Match('*')) { left *= ParsePower(); }
                else if (Match('/'))
                {
                    var right = ParsePower();
                    if (right == 0d) { throw new FormatException("Division by zero."); }
                    left /= right;
                }
                else { return left; }
            }
        }

        private double ParsePower()
        {
            var left = ParseUnary();
            SkipWhitespace();
            return Match('^') ? Math.Pow(left, ParsePower()) : left;
        }

        private double ParseUnary()
        {
            SkipWhitespace();
            if (Match('-')) { return -ParseUnary(); }
            if (Match('+')) { return ParseUnary(); }
            return ParsePrimary();
        }

        private double ParsePrimary()
        {
            SkipWhitespace();
            if (Match('('))
            {
                var inner = ParseAdditive();
                SkipWhitespace();
                if (!Match(')')) { throw new FormatException("Missing closing parenthesis."); }
                return inner;
            }

            var start = _pos;
            while (_pos < _input.Length && (char.IsDigit(_input[_pos]) || _input[_pos] == '.')) { _pos++; }
            if (start == _pos || !double.TryParse(_input.AsSpan(start, _pos - start), NumberStyles.Float, CultureInfo.InvariantCulture, out var num))
            {
                throw new FormatException($"Expected number at position {_pos}.");
            }

            return num;
        }

        private void SkipWhitespace()
        {
            while (_pos < _input.Length && char.IsWhiteSpace(_input[_pos])) { _pos++; }
        }

        private bool Match(char expected)
        {
            if (_pos < _input.Length && _input[_pos] == expected)
            {
                _pos++;
                return true;
            }

            return false;
        }
    }
}
