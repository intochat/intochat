using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Http.Webhooks;

namespace DigitalBrain.Runtime.Http.Tests.Unit;

public sealed class WebhookGateFacts
{
    private static readonly WebhookGoldenVectors Vectors = WebhookGoldenVectors.Load();

    [Fact]
    public void WebhookSignaturesForwardedAssertionsAndRouteInvariants()
    {
        EachSchemeVerifiesItsGoldenSignatureAndNothingElse("github");
        EachSchemeVerifiesItsGoldenSignatureAndNothingElse("linear");
        GitHubSignaturesCarryTheirPrefixAndLinearSignaturesAreBareHex();
        ASignedDeliveryIsAdmittedOnlyWithTheConnectionsSecret();
        TheGoldenForwardedDeliveryIsAdmittedWithItsAssertionId();
        TheGoldenForwardedAssertionCarriesExactlyTheAgreedClaims();
        AForwardedDeliveryIsRefusedForAnotherBrainPathBodyAudienceOrAfterItExpires();
        AnAssertionForAnotherOperationIsRefused();
        ARepeatedAuthorizationOrSignatureHeaderIsRefused();
        TheServiceSchemeIsMatchedWithoutRegardToCase();
        AServiceAuthorizationNeverFallsBackToTheSignatureHeader();
        HookRoutesAndUrlsKeepToOneShapeAndTheirAudienceIsTheOrigin();
        TheVectorsJsonUsesCamelCaseNames();
    }

    private static void EachSchemeVerifiesItsGoldenSignatureAndNothingElse(string connector)
    {
        var vector = Vectors.Schemes.Single(v => v.Connector == connector);
        var scheme = SchemeOf(connector);
        var body = Encoding.UTF8.GetBytes(vector.Body);
        var secret = WebhookSignature.SecretBytes(vector.Secret);

        Assert.Equal(vector.Header, WebhookSignature.Sign(scheme, body, secret));
        Assert.True(WebhookSignature.Holds(scheme, vector.Header, body, secret));
        Assert.False(WebhookSignature.Holds(scheme, vector.Header, Encoding.UTF8.GetBytes(vector.Body + " "), secret));
        Assert.False(WebhookSignature.Holds(scheme, vector.Header, body, WebhookSignature.SecretBytes(vector.Secret + "x")));
        Assert.False(WebhookSignature.Holds(scheme, vector.Header.ToUpperInvariant() + "0", body, secret));
        Assert.False(WebhookSignature.Holds(scheme, null, body, secret));
        Assert.False(WebhookSignature.Holds(scheme, vector.Header, body, []));
    }

    private static void GitHubSignaturesCarryTheirPrefixAndLinearSignaturesAreBareHex()
    {
        var github = Vectors.Schemes.Single(v => v.Connector == "github");
        var linear = Vectors.Schemes.Single(v => v.Connector == "linear");

        Assert.StartsWith("sha256=", github.Header, StringComparison.Ordinal);
        Assert.False(WebhookSignature.Holds(WebhookScheme.GitHub, github.Header["sha256=".Length..],
            Encoding.UTF8.GetBytes(github.Body), WebhookSignature.SecretBytes(github.Secret)));
        Assert.Equal(64, linear.Header.Length);
        Assert.False(WebhookSignature.Holds(WebhookScheme.Linear, "sha256=" + linear.Header,
            Encoding.UTF8.GetBytes(linear.Body), WebhookSignature.SecretBytes(linear.Secret)));
    }

    private static void ASignedDeliveryIsAdmittedOnlyWithTheConnectionsSecret()
    {
        var vector = Vectors.Schemes.Single(v => v.Connector == "github");
        var body = Encoding.UTF8.GetBytes(vector.Body);
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["X-Hub-Signature-256"] = vector.Header };

        var admitted = Admit(WebhookScheme.GitHub, headers, body, "/hooks/github/abc", WebhookSignature.SecretBytes(vector.Secret));
        var refused = Admit(WebhookScheme.GitHub, headers, body, "/hooks/github/abc", WebhookSignature.SecretBytes("another"));

        Assert.Equal(new WebhookDecision(WebhookAdmission.ServiceSigned), admitted);
        Assert.Equal(WebhookAdmission.Refused, refused.Admission);
        Assert.False(refused.Admitted);
    }

    private static void TheGoldenForwardedDeliveryIsAdmittedWithItsAssertionId()
    {
        var forwarded = Vectors.Forwarded;
        var url = new Uri(forwarded.HookUrl);

        var decision = AdmitForwarded(forwarded.Headers, Encoding.UTF8.GetBytes(forwarded.Body), url.PathAndQuery, forwarded.Brain, forwarded.Clock);

        Assert.Equal(new WebhookDecision(WebhookAdmission.Forwarded, forwarded.AssertionId, forwarded.Issuer, forwarded.Clock.AddSeconds(30)), decision);
        Assert.Equal(forwarded.Audience, WebhookRoutes.AudienceOf(url));
        Assert.False(forwarded.Headers.ContainsKey("X-Hub-Signature-256"));
    }

    private static void TheGoldenForwardedAssertionCarriesExactlyTheAgreedClaims()
    {
        var forwarded = Vectors.Forwarded;
        var url = new Uri(forwarded.HookUrl);
        using var key = forwarded.IssuerKey.ToECDsa();
        var token = forwarded.Headers["Authorization"]["Service ".Length..];

        var claims = ServiceAssertion.Verify(token, issuer => issuer == forwarded.Issuer ? (key, forwarded.Audience) : null, new FixedClock(forwarded.Clock));

        Assert.NotNull(claims);
        Assert.Equal(("intochat-cloud", "https://hooks.example.test", WebhookRoutes.ForwardOperation, forwarded.Brain, forwarded.AssertionId),
            (claims.Issuer, claims.Audience, claims.Operation, claims.Subject, claims.Jti));
        Assert.Equal(ServiceAssertion.Request("POST", url.PathAndQuery, Encoding.UTF8.GetBytes(forwarded.Body)), claims.Request);
        Assert.Equal(forwarded.Clock.AddSeconds(30), claims.ExpiresAt);
        Assert.Equal("application/json", forwarded.Headers["Content-Type"]);
        Assert.All(["X-GitHub-Event", "X-GitHub-Delivery", "X-GitHub-Hook-Installation-Target-ID", "X-GitHub-Hook-Installation-Target-Type"],
            name => Assert.False(string.IsNullOrEmpty(forwarded.Headers[name])));
    }

    private static void AForwardedDeliveryIsRefusedForAnotherBrainPathBodyAudienceOrAfterItExpires()
    {
        var forwarded = Vectors.Forwarded;
        var path = new Uri(forwarded.HookUrl).PathAndQuery;
        var body = Encoding.UTF8.GetBytes(forwarded.Body);

        Assert.Equal(WebhookAdmission.Refused, AdmitForwarded(forwarded.Headers, body, path, "another-brain", forwarded.Clock).Admission);
        Assert.Equal(WebhookAdmission.Refused, AdmitForwarded(forwarded.Headers, body, path + "x", forwarded.Brain, forwarded.Clock).Admission);
        Assert.Equal(WebhookAdmission.Refused, AdmitForwarded(forwarded.Headers, [.. body, (byte)' '], path, forwarded.Brain, forwarded.Clock).Admission);
        Assert.Equal(WebhookAdmission.Refused, AdmitForwarded(forwarded.Headers, body, path, forwarded.Brain, forwarded.Clock, "https://other.example.test").Admission);
        Assert.Equal(WebhookAdmission.Refused, AdmitForwarded(forwarded.Headers, body, path, forwarded.Brain, forwarded.Clock.AddSeconds(31)).Admission);
    }

    private static void AnAssertionForAnotherOperationIsRefused()
    {
        var clock = new FixedClock(DateTimeOffset.Parse("2026-12-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var body = Encoding.UTF8.GetBytes("{}");
        const string path = "/hooks/github/abc";
        var token = ServiceAssertion.Sign(new ServiceAssertionClaims("issuer", "https://hooks.example.test", "devices.enrollment.redeem",
            ServiceAssertion.Request("POST", path, body), "jti-1", clock.GetUtcNow().AddSeconds(30), "brain"), key, clock);
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Authorization"] = "Service " + token };

        var decision = WebhookGate.Admit(WebhookScheme.GitHub, Lookup(headers), body, path, [], "brain",
            issuer => issuer == "issuer" ? (key, "https://hooks.example.test") : null, clock);

        Assert.Equal(WebhookAdmission.Refused, decision.Admission);
    }

    private static void ARepeatedAuthorizationOrSignatureHeaderIsRefused()
    {
        var vector = Vectors.Schemes.Single(v => v.Connector == "github");
        var body = Encoding.UTF8.GetBytes(vector.Body);
        var secret = WebhookSignature.SecretBytes(vector.Secret);
        var twoAuthorizations = new Microsoft.AspNetCore.Http.HeaderDictionary
        {
            ["X-Hub-Signature-256"] = vector.Header,
            ["Authorization"] = new Microsoft.Extensions.Primitives.StringValues(["Service a", "Service b"]),
        };
        var twoSignatures = new Microsoft.AspNetCore.Http.HeaderDictionary
        {
            ["X-Hub-Signature-256"] = new Microsoft.Extensions.Primitives.StringValues([vector.Header, vector.Header]),
        };
        var one = new Microsoft.AspNetCore.Http.HeaderDictionary { ["X-Hub-Signature-256"] = vector.Header };

        Assert.Equal(WebhookAdmission.Refused, WebhookGate.Admit(WebhookScheme.GitHub, twoAuthorizations, body, "/hooks/github/abc", secret, "brain", _ => null, TimeProvider.System).Admission);
        Assert.Equal(WebhookAdmission.Refused, WebhookGate.Admit(WebhookScheme.GitHub, twoSignatures, body, "/hooks/github/abc", secret, "brain", _ => null, TimeProvider.System).Admission);
        Assert.Equal(WebhookAdmission.ServiceSigned, WebhookGate.Admit(WebhookScheme.GitHub, one, body, "/hooks/github/abc", secret, "brain", _ => null, TimeProvider.System).Admission);
    }

    private static void TheServiceSchemeIsMatchedWithoutRegardToCase()
    {
        var forwarded = Vectors.Forwarded;
        var headers = new Dictionary<string, string>(forwarded.Headers, StringComparer.OrdinalIgnoreCase)
        {
            ["Authorization"] = "service " + forwarded.Headers["Authorization"]["Service ".Length..],
        };

        var decision = AdmitForwarded(headers, Encoding.UTF8.GetBytes(forwarded.Body), new Uri(forwarded.HookUrl).PathAndQuery, forwarded.Brain, forwarded.Clock);

        Assert.Equal(WebhookAdmission.Forwarded, decision.Admission);
    }

    private static void AServiceAuthorizationNeverFallsBackToTheSignatureHeader()
    {
        var vector = Vectors.Schemes.Single(v => v.Connector == "github");
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["X-Hub-Signature-256"] = vector.Header,
            ["Authorization"] = "Service not-a-token",
        };

        var decision = Admit(WebhookScheme.GitHub, headers, Encoding.UTF8.GetBytes(vector.Body), "/hooks/github/abc", WebhookSignature.SecretBytes(vector.Secret));

        Assert.Equal(WebhookAdmission.Refused, decision.Admission);
    }

    private static void HookRoutesAndUrlsKeepToOneShapeAndTheirAudienceIsTheOrigin()
    {
        var hook = WebhookRoutes.NewHook();

        Assert.Matches("^[0-9a-f]{32}$", hook);
        Assert.Matches("^[0-9a-f]{64}$", WebhookRoutes.NewSecret());
        Assert.Equal($"/hooks/github/{hook}", WebhookRoutes.For("github", hook));
        Assert.Equal(new Uri($"https://abc.example.test/hooks/linear/{hook}"), WebhookRoutes.UrlFor(new Uri("https://abc.example.test/"), "linear", hook));
        Assert.Equal(new Uri($"https://abc.example.test:8443/hooks/github/{hook}"),
            WebhookRoutes.UrlFor(new Uri("https://abc.example.test:8443"), "github", hook));
        Assert.Throws<ArgumentException>(() => WebhookRoutes.UrlFor(new Uri("https://abc.example.test/base/"), "github", hook));
        Assert.Equal("https://abc.example.test:8443", WebhookRoutes.AudienceOf(new Uri("https://abc.example.test:8443/hooks/github/x?y=1")));
        Assert.Equal("https://abc.example.test", WebhookRoutes.AudienceOf(new Uri("https://abc.example.test:443/hooks/github/x")));
        Assert.False(WebhookRoutes.IsSegment("../etc"));
        Assert.False(WebhookRoutes.IsSegment(new string('a', 129)));
        Assert.Throws<ArgumentException>(() => WebhookRoutes.For("github", "a/b"));
    }

    private static void TheVectorsJsonUsesCamelCaseNames()
    {
        using var document = JsonDocument.Parse(WebhookGoldenVectors.Json());

        Assert.True(document.RootElement.TryGetProperty("forwarded", out var forwarded));
        Assert.True(forwarded.TryGetProperty("assertionId", out _));
    }

    private static WebhookDecision Admit(WebhookScheme scheme, Dictionary<string, string> headers, byte[] body, string path, byte[] secret)
        => WebhookGate.Admit(scheme, Lookup(headers), body, path, secret, "brain", _ => null, TimeProvider.System);

    private static WebhookDecision AdmitForwarded(IReadOnlyDictionary<string, string> headers, byte[] body, string path, string brain, DateTimeOffset now, string? audience = null)
    {
        var forwarded = Vectors.Forwarded;
        using var key = forwarded.IssuerKey.ToECDsa();
        return WebhookGate.Admit(WebhookScheme.GitHub, Lookup(headers), body, path, [], brain,
            issuer => issuer == forwarded.Issuer ? (key, audience ?? forwarded.Audience) : null, new FixedClock(now));
    }

    private static Func<string, string?> Lookup(IReadOnlyDictionary<string, string> headers)
    {
        var insensitive = new Dictionary<string, string>(headers, StringComparer.OrdinalIgnoreCase);
        return name => insensitive.TryGetValue(name, out var value) ? value : null;
    }

    private static WebhookScheme SchemeOf(string connector) => connector switch
    {
        "github" => WebhookScheme.GitHub,
        "linear" => WebhookScheme.Linear,
        _ => throw new ArgumentOutOfRangeException(nameof(connector)),
    };

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
