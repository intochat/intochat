using IntoChat.OS.Capabilities;

namespace IntoChat.OS.Modules;

public sealed record PrivilegedGrant(CapabilityId Capability, string Member);
