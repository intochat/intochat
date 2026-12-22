using IntoChat.Modules.Identity.Accounts;
using IntoChat.Rules;

namespace IntoChat.Modules.Identity.Rules;

internal sealed record IssuerIsKnown(string Issuer, IReadOnlyList<TrustedIssuer> TrustedIssuers) : Rule("identity.issuer-known")
{
    public override bool Broken => !TrustedIssuers.Any(item => string.Equals(item.Name, Issuer, StringComparison.Ordinal));
    public override string Message => $"External ticket issuer '{Issuer}' is not trusted.";
}
