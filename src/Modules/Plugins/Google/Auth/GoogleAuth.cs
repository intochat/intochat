using DigitalBrain.Capabilities.Connections.Connectors;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Google.Auth;

internal static class GoogleAuth
{
    public const string Integration = "google-oauth";

    public static OAuthMethod OAuth(string id, string[] scopes) => new(id,
        "https://accounts.google.com/o/oauth2/v2/auth", "https://oauth2.googleapis.com/token", scopes, Integration)
    {
        AuthorizationParameters = { ["access_type"] = "offline", ["prompt"] = "consent" },
        ExternalOperations = new(GoogleAuthOperations.CodeExchange, GoogleAuthOperations.Refresh),
    };

    public static void Require(IServiceCollection services, string moduleId)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        services.AddOptions<GoogleAuthRequirement>(moduleId)
            .Validate<IServiceProvider>((_, provider) => provider.GetService<GoogleAuthRegistration>() is not null,
                $"{moduleId} requires the {GoogleAuthModule.ModuleName} module")
            .ValidateOnStart();
    }
}

internal static class GoogleAuthOperations
{
    public const string CodeExchange = "google.oauth.code.exchange";
    public const string Refresh = "google.oauth.token.refresh";
}

internal static class GoogleHttp
{
    public const string ClientName = "IntoChat.OS.Google";
}

internal sealed class GoogleAuthRegistration;

internal sealed class GoogleAuthRequirement;
