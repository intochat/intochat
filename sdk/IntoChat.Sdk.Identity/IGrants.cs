using IntoChat.Sdk.Identity.Access;
using IntoChat.Access;
using IntoChat.Sdk.Identity.Friends;
namespace IntoChat.Sdk.Identity;

[Capability("identity", 1)]
[Internal]
public interface IGrants
{
    Task<CallDecision?> Authorize(CallRequest request, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Grant>> ListGrants(string brainScopeId, CancellationToken cancellationToken = default);

    Task<Grant> GrantAsOwner(Grant grant, CancellationToken cancellationToken = default);

    Task RevokeAsOwner(string appId, string semanticTypeId, GrantMode mode, CancellationToken cancellationToken = default);
}
