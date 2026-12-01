using DigitalBrain.Capabilities.Identity;

namespace DigitalBrain.Runtime.Http.Surface;

// Modules that own brain-scoped HTTP routes ask this seam for the stamped principal's membership of a brain: null when the
// principal may not reach it. The edge turns the membership into the caller's standing (EdgeAuthority.Stand). Identity registers
// the directory-backed implementation.
public interface IBrainAccess
{
    ValueTask<Member?> MemberAsync(string principalId, string accountId, string brainId, CancellationToken cancellationToken = default);
}
