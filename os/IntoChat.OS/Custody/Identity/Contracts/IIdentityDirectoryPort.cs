using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Capabilities.Identity;

[Internal]
public interface IIdentityDirectoryPort
{
    Task<Account?> ReadAccount(string accountId, CancellationToken cancellationToken);

    Task<Account?> OwnerOfBrain(string brainId, CancellationToken cancellationToken);

    Task EnsureAccount(Account account, CancellationToken cancellationToken);

    Task<BrainProvision> CreateBrain(string accountId, string principalId, string operationId, string displayName, BrainKind kind, CancellationToken cancellationToken);

    Task<BrainProvision> EnsureBrain(Member owner, CancellationToken cancellationToken);

    Task<BrainProvision> ProvisionOwner(Member owner, CancellationToken cancellationToken);

    Task<bool> IsRegistered(string principalId, CancellationToken cancellationToken);

    Task<BrainProvision> RegisterPrincipal(string principalId, string displayName, CancellationToken cancellationToken);

    Task<BrainProvision?> CompleteRegistration(string principalId, CancellationToken cancellationToken);

    Task<IReadOnlyList<BrainEntry>> BrainsOf(string principalId, CancellationToken cancellationToken);

    Task<BrainKind> KindOf(string brainScopeId, CancellationToken cancellationToken);

    Task<bool> BrainExists(string brainScopeId, CancellationToken cancellationToken);

    Task<Member?> Membership(string brainScopeId, string principalId, CancellationToken cancellationToken);

    Task<Member?> EnsureMember(Member member, CancellationToken cancellationToken);

    Task RemoveMember(string brainScopeId, string accountId, CancellationToken cancellationToken);

    Task RemovePrincipalMember(string brainScopeId, string principalId, CancellationToken cancellationToken);

    Task<CallDecision?> Authorize(CallRequest request, CancellationToken cancellationToken);

    Task<IReadOnlyList<Grant>> ListGrants(string brainScopeId, CancellationToken cancellationToken);

    Task<Grant?> GrantAsOwner(Grant grant, CancellationToken cancellationToken);

    Task<bool> RevokeAsOwner(string appId, string semanticTypeId, GrantMode mode, CancellationToken cancellationToken);
}
