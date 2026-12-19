namespace DigitalBrain.Units;

[Signal("synapse.stage.changed")]
public sealed record StageChanged(string SourceKey, string Hash, IReadOnlyList<string> Waiting) : Signal;

[Signal("synapse.stage.dropped")]
public sealed record StageDropped(string SourceKey, string Hash, string Reason) : Signal;

[Signal("synapse.build.refused")]
internal sealed record BuildRefused(string SourceKey, string Hash, string Reason) : Signal;

[Signal("synapse.aliases.claimed")]
public sealed record AliasesClaimed(string SourceKey, IReadOnlyList<string> Aliases) : Signal;

[Signal("synapse.aliases.released")]
public sealed record AliasesReleased(string SourceKey, IReadOnlyList<string> Aliases) : Signal;
