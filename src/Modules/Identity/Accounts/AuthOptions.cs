using DigitalBrain.Capabilities.Identity;

namespace IntoChat.OS.Modules.Identity.Accounts;

// The host declares its security posture; it is never inferred from what a request carries or
// which keys happen to be configured, and a host that declares nothing refuses to start.
public sealed class AuthOptions
{
    // Bound from AuthKeys.SectionName; each property's key is the AuthKeys constant of the same name (AuthKeysFacts).
    public IdentityPosture? Posture { get; set; }

    // The Open posture's synthetic owner ("owner" signing in as "owner"), a person at the authenticated edge:
    // it owns its own brain before the brain's authority records any membership. Every owner rule asks this.
    public const string OpenOwner = "owner";

    public string? Username { get; set; }
    public string? Password { get; set; }

    // Open posture serves every anonymous caller as the owner; in Aspire run mode it may listen on loopback only
    // (OpenPostureLoopback in ServiceDefaults) unless this explicit opt-in is set. In every topology it is also one of the two
    // ways a kernel without a sign-in module may start beyond loopback; the other is the bootstrap credential (NetworkSignIn).
    public bool AllowOpenOnNetwork { get; set; }

    // External sign-in (GET /identity/external) is mapped only when at least one issuer is listed; the local password
    // posture stays as it is either way. Keys, per entry n:
    //   IntoChatOS:Auth:TrustedIssuers:n:Name      the issuer's name; the ticket's "kid" header and "iss" claim carry it.
    //                                             It also scopes the principals the issuer signs in, so it never changes.
    //   IntoChatOS:Auth:TrustedIssuers:n:PublicKey the issuer's P-256 public key, SubjectPublicKeyInfo DER in base64.
    //   IntoChatOS:Auth:TrustedIssuers:n:Audience  this install's audience as the issuer addresses it (its public origin,
    //                                             for example https://os.example.com); a ticket's "aud" must equal it.
    //   IntoChatOS:Auth:TrustedIssuers:n:Services  true lets the issuer call this install's edge on its own behalf with a signed
    //                                             service assertion (device enrollment for the cloud relay); off by default.
    //   IntoChatOS:Auth:TrustedIssuers:n:Guests    true lets the issuer send visitors to try this install as guests with a
    //                                             guest ticket (GET /identity/external/guest); off by default.
    public TrustedIssuer[] TrustedIssuers { get; set; } = [];

    // Absolute return URLs external sign-in may redirect to (https origins); local paths are always allowed.
    //   IntoChatOS:Auth:ExternalReturnOrigins:n
    public string[] ExternalReturnOrigins { get; set; } = [];

    // When true, unauthenticated visitors arriving at GET / (or /auth/check, /identity/session) are automatically
    // issued an HttpOnly, SameSite=Lax ephemeral session bound to an in-memory Ephemeral brain so they land directly
    // inside the real OS desktop with zero login wall.
    //   IntoChatOS:Auth:Day0EphemeralTry
    public bool Day0EphemeralTry { get; set; }

    // Native ASP.NET Core Google OAuth 2.0 sign-in directly on this OS install (/auth/google/start -> /auth/google/callback).
    //   IntoChatOS:Auth:Google:ClientId
    //   IntoChatOS:Auth:Google:ClientSecret
    public GoogleOAuthOptions? Google { get; set; }

    // Outbound ES256 service-assertion signing for hosted OS -> trusted service (e.g. cloud Circle relay) calls.
    //   IntoChatOS:Auth:ServiceSigner:Issuer     this install's issuer name (kid / iss)
    //   IntoChatOS:Auth:ServiceSigner:Audience   the target service audience (aud)
    //   IntoChatOS:Auth:ServiceSigner:ServiceUrl target service base URL (http(s) origin)
    //   IntoChatOS:Auth:ServiceSigner:PrivateKey P-256 PKCS#8 private key in base64 or PEM
    public ServiceSignerOptions? ServiceSigner { get; set; }
}

public sealed class GoogleOAuthOptions
{
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";

    // When false, only already-registered principals (or AllowedEmails) may sign in via Google OAuth;
    // uninvited new Google accounts redirect to /?auth_error=invite_only instead of auto-provisioning a brain.
    public bool AllowRegistration { get; set; } = true;
    public string[] AllowedEmails { get; set; } = [];

    public bool IsEmailAllowedToRegister(string email)
        => AllowRegistration
            || AllowedEmails.Any(allowed => !string.IsNullOrWhiteSpace(allowed)
                && string.Equals(allowed.Trim(), email.Trim(), StringComparison.OrdinalIgnoreCase));
}

public sealed class ServiceSignerOptions
{
    public string Issuer { get; set; } = "";
    public string Audience { get; set; } = "";
    public string ServiceUrl { get; set; } = "";
    public string PrivateKey { get; set; } = "";
}

public sealed class TrustedIssuer
{
    public string Name { get; set; } = "";
    public string PublicKey { get; set; } = "";
    public string Audience { get; set; } = "";
    public bool Services { get; set; }
    public bool Guests { get; set; }
}
