using DigitalBrain.Capabilities;

namespace DigitalBrain.Modules;

public sealed record PrivilegedGrant(CapabilityId Capability, string Member);
