using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Capabilities.Identity;

namespace DigitalBrain.Capabilities.Identity.Tests.Unit;

public sealed class AuthAdditionsFacts
{
    private const string Audience = "https://test.intochat.io";
    private static readonly DateTimeOffset Now = new(2026, 10, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void IdentityV1ContractsAndSessionClaims_EnforceShapeAndOwnership()
    {
        Assert.Equal(Capability.Identity.V1, typeof(ISessions).GetCustomAttribute<CapabilityAttribute>()?.Id);
        Assert.Equal(Capability.Identity.V1, typeof(IIdentityProvider).GetCustomAttribute<CapabilityAttribute>()?.Id);
        Assert.Equal(["End", "Issue", "Validate"], typeof(ISessions).GetMethods().Select(m => m.Name).Order(StringComparer.Ordinal));
        Assert.Equal(typeof(NeuronId?), typeof(IdentityProviderDescriptor).GetProperty(nameof(IdentityProviderDescriptor.AccountSurface))!.PropertyType);
        Assert.Equal([0, 1], Enum.GetValues<IdentityPosture>().Select(v => (int)v));

        var member = new Member { PrincipalId = "p", AccountId = "a", BrainId = "b", Role = MemberRole.Owner, DisplayName = "P" };
        foreach (var claim in new[] { "principal", "account", "brain", "role", "ROLE" })
        {
            Assert.Throws<ArgumentException>(() => SessionClaims.Validate(new SessionRequest { Member = member, Claims = new Dictionary<string, string> { [claim] = "x" } }));
        }

        SessionClaims.Validate(new SessionRequest { Member = member, Claims = new Dictionary<string, string> { ["sid"] = "s", ["auth_time"] = "1", ["amr"] = "pwd" }, Lifetime = TimeSpan.FromMinutes(1) });
        Assert.Throws<ArgumentOutOfRangeException>(() => SessionClaims.Validate(new SessionRequest { Member = member, Lifetime = TimeSpan.FromSeconds(-1) }));
        var owned = SessionClaims.Of(member);
        Assert.Equal(("p", "a", "b", "Owner"), (owned[SessionClaims.Principal], owned[SessionClaims.Account], owned[SessionClaims.Brain], owned[SessionClaims.Role]));
    }

    [Fact]
    public void ExternalSignInTicket_SignsVerifiesAndMatchesWireFormat()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var claims = new ExternalSignInClaims("cloud", Audience, "Ada@Example.com", "Ada", true, "google", "jti-1", Now.AddSeconds(30));
        var clock = new FixedTime(Now);
        var ticket = ExternalSignInTicket.Sign(claims, key, clock);

        var verified = ExternalSignInTicket.Verify(ticket, issuer => issuer == "cloud" ? (key, Audience) : null, clock);
        Assert.NotNull(verified);
        Assert.Equal(("Ada@Example.com", "google", Now.AddSeconds(30)), (verified.Email, verified.Amr, verified.ExpiresAt));

        Assert.Null(ExternalSignInTicket.Verify(ticket, _ => (key, "https://os.intochat.io"), clock));
        Assert.Null(ExternalSignInTicket.Verify(ticket, _ => (key, Audience), new FixedTime(Now.AddSeconds(31))));
        Assert.Null(ExternalSignInTicket.Verify(ticket, _ => null, clock));
        Assert.Null(ExternalSignInTicket.Verify(new string('a', ExternalSignInTicket.MaxTokenLength + 1), _ => (key, Audience), clock));
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.Null(ExternalSignInTicket.Verify(ticket, _ => (other, Audience), clock));
        Assert.Throws<ArgumentException>(() => ExternalSignInTicket.Sign(claims with { ExpiresAt = Now.AddSeconds(61) }, key, clock));

        var parts = ticket.Split('.');
        Assert.Equal(3, parts.Length);
        Assert.Equal("""{"alg":"ES256","typ":"JWT","kid":"cloud"}""", Encoding.UTF8.GetString(Decode(parts[0])));
        var signature = Decode(parts[2]);
        Assert.Equal(64, signature.Length);
        Assert.True(key.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));

        using var imported = ExternalSignInTicket.ImportPublicKey(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
        Assert.NotNull(ExternalSignInTicket.Verify(ticket, _ => (imported, Audience), clock));
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        Assert.ThrowsAny<CryptographicException>(() => ExternalSignInTicket.ImportPublicKey(Convert.ToBase64String(p384.ExportSubjectPublicKeyInfo())));

        foreach (var (email, expected) in new (string, string?)[]
        {
            (" Ada@Example.COM ", "ada@example.com"),
            ("no-at", null),
            ("a@b@c", null),
            ("@b", null),
            ("", null),
        })
        {
            Assert.Equal(expected, ExternalSignInTicket.NormalizeEmail(email));
        }
    }

    private static byte[] Decode(string value) =>
        Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/') + new string('=', (4 - (value.Length % 4)) % 4));

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
