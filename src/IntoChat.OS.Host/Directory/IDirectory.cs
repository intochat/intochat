using IntoChat.OS.Access;
using IntoChat.OS.Capabilities.Identity;
using IntoChat.OS.Contracts;

namespace IntoChat.OS.Host.Directory;

[NeuronAlias(IDirectory.Type), DefaultNeuronType(IDirectory.Type), Shareable]
[IntoChat.OS.Brains.GuestDenied]
public interface IDirectory
{
    const string Type = "identity.directory";
    const string Key = "system/main";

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

    [IntoChat.OS.Access.Shared]
    Task<Member?> EnsureMember(Member member);

    [IntoChat.OS.Access.Shared]
    Task RemoveMember(string brainScopeId, string accountId);

    [IntoChat.OS.Access.Shared]
    Task RemovePrincipalMember(string brainScopeId, string principalId);

    [IntoChat.OS.Access.Shared]
    Task<CallDecision?> Authorize(CallRequest request);

    Task<Grant[]> ListGrants(string brainScopeId);

    [IntoChat.OS.Access.Shared]
    Task<Grant?> GrantAsOwner(string brainId, Grant grant);

    [IntoChat.OS.Access.Shared]
    Task<bool> RevokeAsOwner(string brainId, string appId, string semanticTypeId, GrantMode mode);

    [IntoChat.OS.Access.Shared]
    Task<bool> RevokeGrantAsOwner(string brainId, string grantId);

    Task<DirectoryBrainSnapshot> SnapshotOf(string brainId);
    Task<BrainProvision> ClaimBrain(string brainScopeId, string principalId, string displayName, Grant[]? carriedGrants = null);
}

[Signal("identity.directory-changed")]
public sealed record DirectoryChanged(string Scope) : Signal;

public sealed record DirectoryBrainSnapshot
{
    public string BrainId { get; init; } = "";
    public string? AccountId { get; init; }
    public Member[] Members { get; init; } = [];
    public Grant[] Grants { get; init; } = [];
    public bool OwnerProvisioned { get; init; }
    public BrainKind Kind { get; init; }
}
