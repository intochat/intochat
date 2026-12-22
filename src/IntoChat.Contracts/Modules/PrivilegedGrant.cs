using IntoChat.Capabilities;

namespace IntoChat.Modules;

public sealed record PrivilegedGrant(CapabilityId Capability, string Member);
