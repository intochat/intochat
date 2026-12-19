using DigitalBrain.Capabilities.Identity;

namespace DigitalBrain.Identity.Local.Directory;

public static class LocalOwner
{
    public const string AccountId = "local";
    public const string PrincipalId = "owner";

    public static async Task<Member> Ensure(IIdentity identity, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(identity);
        var provision = await identity.ProvisionOwner(
            new Member { PrincipalId = PrincipalId, AccountId = AccountId, BrainId = AccountId, Role = MemberRole.Owner, DisplayName = "Owner" },
            ct).ConfigureAwait(false);
        return provision.Member;
    }
}
