using System.Diagnostics.CodeAnalysis;
using DigitalBrain.Capabilities;

namespace DigitalBrain.Modules;

[SuppressMessage("Naming", "CA1710:Identifiers should have correct suffix", Justification = "Contract error names.")]
[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "The refusal carries a module, capability and member only.")]
public sealed class PrivilegeDenied(string? moduleId, CapabilityId capability, string member)
    : UnauthorizedAccessException($"{capability}.{member} is privileged; module '{moduleId ?? "(none)"}' has no grant for it in its manifest.")
{
    public string? ModuleId { get; } = moduleId;

    public CapabilityId Capability { get; } = capability;

    public string Member { get; } = member;
}
