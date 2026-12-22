using IntoChat.OS.Access;
namespace IntoChat.OS.Capabilities.Identity;

[Capability("identity", 1)]
[Internal]
public interface IGrants
{
    Task<CallDecision?> Authorize(CallRequest request, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Grant>> ListGrants(string brainScopeId, CancellationToken cancellationToken = default);

    Task<Grant> GrantAsOwner(Grant grant, CancellationToken cancellationToken = default);

    Task RevokeAsOwner(string appId, string semanticTypeId, GrantMode mode, CancellationToken cancellationToken = default);
}
