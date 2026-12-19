using DigitalBrain.Rules;
using IntoChat.OS.Modules.Identity.Accounts;

namespace IntoChat.OS.Modules.Identity.Rules;

internal sealed record IssuerIsKnown(string Issuer, IReadOnlyList<TrustedIssuer> TrustedIssuers) : Rule("identity.issuer-known")
{
    public override bool Broken => !TrustedIssuers.Any(item => string.Equals(item.Name, Issuer, StringComparison.Ordinal));
    public override string Message => $"External ticket issuer '{Issuer}' is not trusted.";
}
