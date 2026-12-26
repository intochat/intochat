using System.Globalization;

namespace IntoChat.Software.Calculator.Internal;

internal static class ExpressionEvaluator
{
    public static bool TryEvaluate(string expression, out double result, out string? error)
    {
        var parser = new Parser(expression);
        if (!parser.TryParseExpression(out result, out error))
        {
            return false;
        }

        parser.SkipWhitespace();
        if (!parser.IsAtEnd)
        {
            result = 0;
            error = $"Unexpected token '{parser.Current}' at position {parser.Position}.";
            return false;
        }

        if (!double.IsFinite(result))
        {
            result = 0;
            error = "Result is not finite.";
            return false;
        }

        return true;
    }

    private ref struct Parser(string text)
    {
        private readonly string _text = text;
        public int Position { get; private set; }
        public readonly bool IsAtEnd => Position >= _text.Length;
        public readonly char Current => _text[Position];

        public void SkipWhitespace()
        {
            while (!IsAtEnd && char.IsWhiteSpace(_text[Position]))
            {
                Position++;
            }
        }

        public bool TryParseExpression(out double value, out string? error)
        {
            if (!TryParseTerm(out value, out error))
            {
                return false;
            }

            while (true)
            {
                SkipWhitespace();
                if (IsAtEnd)
                {
                    break;
                }

                var op = Current;
                if (op is not ('+' or '-'))
                {
                    break;
                }

                Position++;
                if (!TryParseTerm(out var rhs, out error))
                {
                    return false;
                }

                value = op == '+' ? value + rhs : value - rhs;
            }

            return true;
        }

        private bool TryParseTerm(out double value, out string? error)
        {
            if (!TryParseUnary(out value, out error))
            {
                return false;
            }

            while (true)
            {
                SkipWhitespace();
                if (IsAtEnd)
                {
                    break;
                }

                var op = Current;
                if (op is not ('*' or '/'))
                {
                    break;
                }

                Position++;
                if (!TryParseUnary(out var rhs, out error))
                {
                    return false;
                }

                if (op == '/')
                {
                    if (rhs == 0)
                    {
                        value = 0;
                        error = "Division by zero.";
                        return false;
                    }

                    value /= rhs;
                }
                else
                {
                    value *= rhs;
                }
            }

            return true;
        }

        private bool TryParseUnary(out double value, out string? error)
        {
            SkipWhitespace();
            if (!IsAtEnd && Current is '+' or '-')
            {
                var sign = Current == '-' ? -1d : 1d;
                Position++;
                if (!TryParseUnary(out var inner, out error))
                {
                    value = 0;
                    return false;
                }

                value = sign * inner;
                return true;
            }

            return TryParsePower(out value, out error);
        }

        private bool TryParsePower(out double value, out string? error)
        {
            if (!TryParsePrimary(out value, out error))
            {
                return false;
            }

            SkipWhitespace();
            if (!IsAtEnd && Current == '^')
            {
                Position++;
                if (!TryParseUnary(out var exponent, out error))
                {
                    return false;
                }

                value = Math.Pow(value, exponent);
            }

            return true;
        }

        private bool TryParsePrimary(out double value, out string? error)
        {
            SkipWhitespace();
            if (IsAtEnd)
            {
                value = 0;
                error = "Expected number or expression.";
                return false;
            }

            if (Current == '(')
            {
                Position++;
                if (!TryParseExpression(out value, out error))
                {
                    return false;
                }

                SkipWhitespace();
                if (IsAtEnd || Current != ')')
                {
                    value = 0;
                    error = "Missing closing parenthesis.";
                    return false;
                }

                Position++;
                return true;
            }

            var start = Position;
            var hasDot = false;
            while (!IsAtEnd && (char.IsAsciiDigit(Current) || (Current == '.' && !hasDot)))
            {
                if (Current == '.')
                {
                    hasDot = true;
                }

                Position++;
            }

            if (Position == start)
            {
                value = 0;
                error = $"Expected number at position {Position}.";
                return false;
            }

            if (!double.TryParse(_text.AsSpan(start, Position - start), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            {
                error = "Invalid numeric literal.";
                return false;
            }

            error = null;
            return true;
        }
    }
}
