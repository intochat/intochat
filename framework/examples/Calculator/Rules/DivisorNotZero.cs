using DigitalBrain.Rules;

namespace DigitalBrain.Examples.Calculator;

internal sealed record DivisorNotZero(string? PendingOperator, double Divisor) : Rule("divisor.not-zero")
{
    public override bool Broken => PendingOperator == "/" && Divisor == 0d;

    public override string Message => "Cannot divide by zero.";
}
