using IntoChat.Capabilities.Identity;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Host.Http.Surface;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Identity.Accounts;

namespace IntoChat.Identity.Directory;

internal sealed class DirectoryBrainAccess(IIdentityClient identity) : IBrainAccess
{
    public ValueTask<Member?> MemberAsync(string principalId, string accountId, string brainId, CancellationToken cancellationToken = default)
        => new(MembershipOf(principalId, accountId, brainId, cancellationToken));

    private async Task<Member?> MembershipOf(string principalId, string accountId, string brainId, CancellationToken ct)
        => await identity.Membership(new BrainId(brainId).Value, principalId).WaitAsync(ct) is { } member
            && member.AccountId == accountId
                ? member
                : null;
}

internal sealed class OpenOwnerBrainAccess(DirectoryBrainAccess directory) : IBrainAccess
{
    public ValueTask<Member?> MemberAsync(string principalId, string accountId, string brainId, CancellationToken cancellationToken = default)
        => accountId == AccountSession.DefaultLogin && string.Equals(principalId, AccountSession.DefaultLogin, StringComparison.Ordinal)
            ? new(SyntheticOwner(brainId))
            : directory.MemberAsync(principalId, accountId, brainId, cancellationToken);

    private static Member SyntheticOwner(string brainId) => new()
    {
        PrincipalId = AccountSession.DefaultLogin,
        AccountId = AccountSession.DefaultLogin,
        BrainId = brainId,
        Role = MemberRole.Owner,
        DisplayName = AccountSession.DefaultLogin,
    };
}
