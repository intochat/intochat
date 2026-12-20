using System.Text.Json;

namespace DigitalBrain.Testing.Synapses;

public abstract record ScenarioStep;

public sealed record Publish(string SignalAlias, JsonElement Payload) : ScenarioStep;

public sealed record Tick(DateTimeOffset At) : ScenarioStep;

public sealed record ExpectState(string Alias, string JsonPath, JsonElement Expected) : ScenarioStep;

public sealed record ExpectSignal(string Alias) : ScenarioStep;

public sealed record ExpectView(string Alias, string Contains) : ScenarioStep;

public sealed record ExpectNoSignal(string Alias) : ScenarioStep;

public sealed record ExpectFailure(string? Function = null) : ScenarioStep;
