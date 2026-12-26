using IntoChat.Sdk.Identity.Access;
using IntoChat.Access;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Sdk.Identity;

[Capability("identity", 1)]
[Internal]
public interface IIdentity
{
    Task<Account?> ReadAccount(string accountId, CancellationToken cancellationToken = default);

    Task<Account?> OwnerOfBrain(string brainId, CancellationToken cancellationToken = default);

    Task EnsureAccount(Account account, CancellationToken cancellationToken = default);

    Task<BrainProvision> CreateBrain(string accountId, string principalId, string operationId, string displayName, BrainKind kind, CancellationToken cancellationToken = default);

    Task<BrainProvision> EnsureBrain(Member owner, CancellationToken cancellationToken = default);

    Task<BrainProvision> ProvisionOwner(Member owner, CancellationToken cancellationToken = default);

    Task<bool> IsRegistered(string principalId, CancellationToken cancellationToken = default);

    Task<BrainProvision> RegisterPrincipal(string principalId, string displayName, CancellationToken cancellationToken = default);

    Task<BrainProvision?> CompleteRegistration(string principalId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BrainEntry>> BrainsOf(string principalId, CancellationToken cancellationToken = default);

    Task<BrainKind> KindOf(string brainScopeId, CancellationToken cancellationToken = default);

    Task<bool> BrainExists(string brainScopeId, CancellationToken cancellationToken = default);

    Task<Member?> Membership(string brainScopeId, string principalId, CancellationToken cancellationToken = default);

    Task<Member?> EnsureMember(Member member, CancellationToken cancellationToken = default);

    Task RemoveMember(string brainScopeId, string accountId, CancellationToken cancellationToken = default);

    Task RemovePrincipalMember(string brainScopeId, string principalId, CancellationToken cancellationToken = default);
}
