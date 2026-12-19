using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Identity.Model;
using DigitalBrain.Contracts;

namespace DigitalBrain.Identity.Local.Directory;

[NeuronAlias(IDirectory.Type), DefaultNeuronType(IDirectory.Type), Shareable]
[DigitalBrain.Brains.GuestDenied]
public interface IDirectory
{
    public const string Type = "identity.directory";
    public const string Key = "system/main";

    Task<Account?> ReadAccount(string accountId);
    Task<Account?> OwnerOfBrain(string brainId);
    Task EnsureAccount(Account account);
    Task<BrainProvision> CreateBrain(string accountId, string principalId, string operationId, string displayName, BrainKind kind);
    Task<BrainProvision> EnsureBrain(Member owner);
    Task<BrainProvision> ProvisionOwner(Member owner);
    Task<bool> IsRegistered(string principalId);
    Task<BrainProvision> RegisterPrincipal(string principalId, string displayName);
    Task<BrainProvision?> CompleteRegistration(string principalId);
    Task<BrainEntry[]> BrainsOf(string principalId);
    Task<BrainKind> KindOf(string brainScopeId);
    Task<bool> BrainExists(string brainScopeId);
    Task<Member?> Membership(string brainScopeId, string principalId);

    [DigitalBrain.Access.Shared]
    Task<Member?> EnsureMember(Member member);

    [DigitalBrain.Access.Shared]
    Task RemoveMember(string brainScopeId, string accountId);

    [DigitalBrain.Access.Shared]
    Task RemovePrincipalMember(string brainScopeId, string principalId);

    [DigitalBrain.Access.Shared]
    Task<CallDecision?> Authorize(CallRequest request);

    Task<Grant[]> ListGrants(string brainScopeId);

    [DigitalBrain.Access.Shared]
    Task<Grant?> GrantAsOwner(string brainId, Grant grant);

    [DigitalBrain.Access.Shared]
    Task<bool> RevokeAsOwner(string brainId, string appId, string semanticTypeId, GrantMode mode);

    [DigitalBrain.Access.Shared]
    Task<bool> RevokeGrantAsOwner(string brainId, string grantId);

    Task<DirectoryBrainSnapshot> SnapshotOf(string brainId);
    Task<BrainProvision> ClaimBrain(string brainScopeId, string principalId, string displayName, Grant[]? carriedGrants = null);
}

[Signal("identity.directory-changed")]
public sealed record DirectoryChanged(string Scope) : Signal;
