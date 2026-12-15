using DigitalBrain.Capabilities;
using DigitalBrain.Access;
namespace DigitalBrain.Capabilities.Identity;

/// <summary>
/// identity@1, second half: grants and call authorization. Same capability id as <see cref="IIdentity"/>.
/// </summary>
/// <remarks>
/// <c>GrantAsOwner</c>/<c>RevokeAsOwner</c> and <see cref="CallRequest"/> carry no caller (D-15): the implementation reads
/// the runtime-stamped caller.
/// </remarks>
[Capability("identity", 1)]
[Internal]
public interface IGrants
{
    /// <summary>Authorizes <paramref name="request"/> for the runtime caller; null when no decision applies.</summary>
    Task<CallDecision?> Authorize(CallRequest request, CancellationToken cancellationToken = default);

    /// <summary>The active grants recorded in the brain; revoked grants excluded.</summary>
    Task<IReadOnlyList<Grant>> ListGrants(string brainScopeId, CancellationToken cancellationToken = default);

    /// <summary>Records <paramref name="grant"/> as the brain's owner.</summary>
    /// <exception cref="UnauthorizedAccessException">The runtime caller does not own the brain.</exception>
    Task<Grant> GrantAsOwner(Grant grant, CancellationToken cancellationToken = default);

    /// <summary>Revokes the app's grant for the semantic type and mode as the brain's owner.</summary>
    /// <exception cref="UnauthorizedAccessException">The runtime caller does not own the brain.</exception>
    Task RevokeAsOwner(string appId, string semanticTypeId, GrantMode mode, CancellationToken cancellationToken = default);
}
