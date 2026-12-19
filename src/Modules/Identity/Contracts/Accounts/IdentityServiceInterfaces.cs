using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;

namespace IntoChat.OS.Modules.Identity.Contracts.Accounts;

[Internal]
public interface IBrainBirths
{
    Task<Member> Born(BrainProvision provision);

    Task<Member> BornEphemeral(Member owner, BrainResidency.Ephemeral residency)
        => throw new NotSupportedException("Implementations must explicitly provide BornEphemeral.");
}

[Internal]
public interface IIdentityClient
{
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

    Task<Member?> EnsureMember(Member member);

    Task RemoveMember(string brainScopeId, string accountId);

    Task RemovePrincipalMember(string brainScopeId, string principalId);

    Task<CallDecision?> Authorize(Caller? caller, CallRequest request);

    Task<Grant[]> ListGrants(string brainScopeId);

    Task<Grant> GrantAsOwner(string brainId, Grant grant);

    Task RevokeAsOwner(string brainId, string grantId);

    Task<BrainProvision> RedeemExternalTicket(string issuer, string email, string? displayName = null)
        => throw new NotSupportedException();

    Task<BrainProvision> ClaimEphemeralBrain(string brainScopeId, string principalId, string displayName, Grant[]? carriedGrants = null)
        => throw new NotSupportedException();
}

[Internal]
public interface IServiceAssertions
{
    Task<string?> Verify(string? authorization, string operation, string method, string pathAndQuery, ReadOnlyMemory<byte> body, CancellationToken cancellationToken);

    Task<string?> VerifyForwardedWebhook(string? authorization, string audience, string brain, string pathAndQuery, ReadOnlyMemory<byte> body, CancellationToken cancellationToken);
}

[Internal]
public interface IServiceAssertionSigner
{
    bool IsConfigured { get; }

    Uri? ServiceUri { get; }

    string Sign(string brainId, string purpose, string method, string pathAndQuery, ReadOnlySpan<byte> body);
}
