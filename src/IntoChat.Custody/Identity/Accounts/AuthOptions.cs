using IntoChat.Brains;
using IntoChat.Capabilities.Identity;
using IntoChat.Modules.Identity.Directory;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Modules.Identity.Accounts;

public sealed class AuthOptions
{
    public const string OpenOwner = "owner";

    public IdentityPosture? Posture { get; set; }
    public string? Username { get; set; }
    public string? Password { get; set; }
    public bool AllowOpenOnNetwork { get; set; }
    public TrustedIssuer[] TrustedIssuers { get; set; } = [];
    public string[] ExternalReturnOrigins { get; set; } = [];
    public bool Day0EphemeralTry { get; set; }
    public GoogleOAuthOptions? Google { get; set; }
    public ServiceSignerOptions? ServiceSigner { get; set; }
}

public sealed class GoogleOAuthOptions
{
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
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

public static class ClaimPromptResult
{
    public const string ClaimEndpoint = "/identity/claim";

    public static IResult FromDecision(CapabilityDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        return Results.Json(
            new ClaimPromptPayload(decision.Code, true, decision.Capability.ToString(), decision.Resource, decision.Message, decision.RemainingTurns, ClaimEndpoint),
            IdentityJsonContext.Default.ClaimPromptPayload,
            statusCode: StatusCodes.Status428PreconditionRequired);
    }
}

public static class LocalClientHosting
{
    public static IServiceCollection AddLocalPlatformClients(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<AuthorityNeurons>();
        services.AddOsDirectoryPort();
        return services;
    }
}