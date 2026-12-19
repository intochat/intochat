namespace DigitalBrain.Units;

[Signal("synapse.deployed")]
public sealed record Deployed(string SourceKey, string Hash, IReadOnlyList<string> Aliases) : Signal;

[Signal("synapse.staged")]
public sealed record Staged(string SourceKey, string Hash) : Signal;

[Signal("synapse.undeployed")]
public sealed record Undeployed(string SourceKey) : Signal;
