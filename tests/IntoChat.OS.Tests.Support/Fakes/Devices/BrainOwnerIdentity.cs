using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;

namespace IntoChat.OS.Tests.Support.Fakes.Devices;

/// <summary>
/// The directory a Paired PC test host reads its brain's owner from: <paramref name="brainId"/> is owned by
/// <paramref name="ownerAccount"/>, whose membership is the owner role, so <see cref="BrainOwners.VerifiedOwnerAsync"/> verifies it.
/// Authorization is left to the host's own grants.
/// </summary>
public sealed class BrainOwnerIdentity(string brainId, string ownerAccount) : IIdentityClient
{
    public Task<Account?> OwnerOfBrain(string brain)
        => Task.FromResult<Account?>(string.Equals(brain, brainId, StringComparison.Ordinal)
            ? new Account { AccountId = ownerAccount, Name = ownerAccount, OwnerPrincipalId = ownerAccount }
            : null);

    public Task<Member?> Membership(string brainScopeId, string principalId)
        => Task.FromResult<Member?>(string.Equals(brainScopeId, brainId, StringComparison.Ordinal) && string.Equals(principalId, ownerAccount, StringComparison.Ordinal)
            ? new Member { PrincipalId = ownerAccount, AccountId = ownerAccount, BrainId = brainId, Role = MemberRole.Owner, DisplayName = ownerAccount }
            : null);

    public Task<CallDecision?> Authorize(Caller? caller, CallRequest request) => Task.FromResult<CallDecision?>(null);

    public Task<Account?> ReadAccount(string accountId) => throw Unsupported();
    public Task EnsureAccount(Account account) => throw Unsupported();
    public Task<BrainProvision> CreateBrain(string accountId, string principalId, string operationId, string displayName, BrainKind kind) => throw Unsupported();
    public Task<BrainProvision> EnsureBrain(Member owner) => throw Unsupported();
    public Task<BrainProvision> ProvisionOwner(Member owner) => throw Unsupported();
    public Task<bool> IsRegistered(string principalId) => throw Unsupported();
    public Task<BrainProvision> RegisterPrincipal(string principalId, string displayName) => throw Unsupported();
    public Task<BrainProvision?> CompleteRegistration(string principalId) => throw Unsupported();
    public Task<BrainEntry[]> BrainsOf(string principalId) => throw Unsupported();
    public Task<BrainKind> KindOf(string brainScopeId) => throw Unsupported();
    public Task<bool> BrainExists(string brainScopeId) => throw Unsupported();
    public Task<Member?> EnsureMember(Member member) => throw Unsupported();
    public Task RemoveMember(string brainScopeId, string accountId) => throw Unsupported();
    public Task RemovePrincipalMember(string brainScopeId, string principalId) => throw Unsupported();
    public Task<Grant[]> ListGrants(string brainScopeId) => throw Unsupported();
    public Task<Grant> GrantAsOwner(string brainId, Grant grant) => throw Unsupported();
    public Task<Grant[]> GrantShipped(string brainScopeId, Grant[] grants) => throw Unsupported();
    public Task RevokeAsOwner(string brainId, string grantId) => throw Unsupported();
    public Task RevokeAsOwner(string brainId, string appId, string semanticTypeId, GrantMode mode) => throw Unsupported();
    public Task<BrainProvision> RedeemExternalTicket(string issuer, string email, string? displayName = null) => throw Unsupported();

    private static NotSupportedException Unsupported() => new("A Paired PC test host reads only its brain's verified owner.");
}
