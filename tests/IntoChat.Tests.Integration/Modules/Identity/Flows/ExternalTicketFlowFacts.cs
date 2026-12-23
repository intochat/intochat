using IntoChat.Capabilities.Identity;
using IntoChat.Modules.Identity.Accounts;
using IntoChat.Modules.Identity.Directory;
using IntoChat.Rules;
using Microsoft.Extensions.Options;

namespace IntoChat.Authority.Tests.Flows;

public sealed class ExternalTicketFlowFacts
{
    [Fact]
    public async Task AnExternalTicketForAnUnknownIssuerIsRefusedByRule()
    {
        var auth = Options.Create(new AuthOptions
        {
            TrustedIssuers = [new TrustedIssuer { Name = "known-issuer" }],
        });
        IIdentityClient client = new OsIdentityDirectory(new InMemoryIdentityDirectoryStore(), TimeProvider.System, auth: auth);

        var ex = await Assert.ThrowsAsync<RuleViolationException>(() => client.RedeemExternalTicket("unknown-issuer", "alice@example.com", "Alice"));
        Assert.Contains("identity.issuer-known", ex.Rejected.Rules);

        var provisioned = await client.RedeemExternalTicket("known-issuer", "alice@example.com", "Alice");
        Assert.Equal(MemberRole.Owner, provisioned.Member.Role);
    }
}
