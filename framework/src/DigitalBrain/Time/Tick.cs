namespace DigitalBrain.Time;

[Signal("time.tick")]
public sealed record Tick(string Schedule, DateTimeOffset At) : Signal;
