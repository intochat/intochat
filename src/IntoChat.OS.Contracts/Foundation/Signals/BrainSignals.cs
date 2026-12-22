using DigitalBrain.Brains;
using DigitalBrain.Kernel;

namespace DigitalBrain.Signals;

[Signal("brain.created")]
public sealed record Created(Owner Owner) : Signal;

[Signal("brain.activated")]
public sealed record Activated(Owner Owner) : Signal;

[Signal("brain.claimed")]
public sealed record Claimed(Owner Owner, string OwnerPrincipalId) : Signal;

[Signal("kernel.instance-created")]
public sealed record InstanceCreated(string Type, string Key) : Signal;

[Signal("kernel.instance-retired")]
public sealed record InstanceRetired(string Type, string Key) : Signal;

[Signal("kernel.type-added")]
public sealed record TypeAdded(string Name) : Signal;
