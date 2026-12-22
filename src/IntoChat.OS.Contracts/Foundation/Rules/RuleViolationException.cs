namespace DigitalBrain.Rules;

public sealed class RuleViolationException(Rejected rejected) : Exception(string.Join(" ", rejected.Messages))
{
    public Rejected Rejected { get; } = rejected;
}
