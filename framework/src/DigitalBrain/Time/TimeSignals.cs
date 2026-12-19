namespace DigitalBrain.Time;

[Signal("time.registered")]
public sealed record Registered(string Owner, string Schedule) : Signal;

[Signal("time.unregistered")]
public sealed record Unregistered(string Owner, string Schedule) : Signal;
