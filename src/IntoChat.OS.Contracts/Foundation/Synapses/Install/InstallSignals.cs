using DigitalBrain.Components;

namespace DigitalBrain.Units;

[Signal("synapse.installed")]
public sealed record Installed(string Alias, string NeedsHash) : Signal;

[Signal("synapse.install-requested")]
public sealed record InstallRequested(string Alias, string PlanId) : Signal;

[Signal("synapse.install-denied")]
public sealed record InstallDenied(string Alias, string PlanId, string Reason) : Signal;

[Signal("synapse.retired")]
public sealed record Retired(string Alias) : Signal;

[Signal("component.bound")]
public sealed record ComponentBound(ComponentId Component) : Signal;
