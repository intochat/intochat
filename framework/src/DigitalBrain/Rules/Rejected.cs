using DigitalBrain.Neurons;

namespace DigitalBrain.Rules;

[Signal("rule.rejected")]
public sealed record Rejected(string Operation, string[] Rules, string[] Messages) : Signal;
