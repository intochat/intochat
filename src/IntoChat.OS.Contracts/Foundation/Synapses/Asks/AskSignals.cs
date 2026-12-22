namespace DigitalBrain.Units;

[Signal("unit.asked")]
internal sealed record Asked(string Unit, string Batch, IReadOnlyList<Ask> Asks) : Signal;
