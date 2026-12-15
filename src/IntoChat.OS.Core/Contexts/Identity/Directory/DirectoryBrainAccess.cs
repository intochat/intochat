using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Accounts;

namespace IntoChat.OS.Modules.Identity.Directory;

// The directory-backed answer to the brain membership question asked by HTTP route filters and the gRPC channel: the member
// record, whose role the edge turns into the caller's standing.
internal sealed class DirectoryBrainAccess(IIdentityClient identity) : IBrainAccess
{
    public ValueTask<Member?> MemberAsync(string principalId, string accountId, string brainId, CancellationToken cancellationToken = default)
        => new(MembershipOf(principalId, accountId, brainId, cancellationToken));

    // A brain id is global and belongs to one account; asking under any other account is a miss.
    private async Task<Member?> MembershipOf(string principalId, string accountId, string brainId, CancellationToken ct)
        => await identity.Membership(BrainScope.Create(accountId, brainId).Id, principalId).WaitAsync(ct) is { } member
            && member.AccountId == accountId
                ? member
                : null;
}

// Composed only in the Open posture: the synthetic owner IS the single tenant, while a real
// principal (a cookie session in development) still answers to the directory.
internal sealed class OpenOwnerBrainAccess(DirectoryBrainAccess directory) : IBrainAccess
{
    public ValueTask<Member?> MemberAsync(string principalId, string accountId, string brainId, CancellationToken cancellationToken = default)
        => accountId == AccountSession.DefaultLogin && string.Equals(principalId, AccountSession.DefaultLogin, StringComparison.Ordinal)
            ? new(SyntheticOwner(brainId))
            : directory.MemberAsync(principalId, accountId, brainId, cancellationToken);

    // The Open posture's single tenant owns every brain it reaches: the presence proof is owner authority (#662, #834).
    private static Member SyntheticOwner(string brainId) => new()
    {
        PrincipalId = AccountSession.DefaultLogin,
        AccountId = AccountSession.DefaultLogin,
        BrainId = brainId,
        Role = MemberRole.Owner,
        DisplayName = AccountSession.DefaultLogin,
    };
}
