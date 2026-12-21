using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Directory;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Identity.Accounts;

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

internal sealed class NetworkSignInGuard(
    IServiceProvider services,
    IHostApplicationLifetime lifetime,
    ILogger<NetworkSignInGuard> logger,
    OpenPostureLoopback.OpenPostureExit exit) : IHostedLifecycleService
{
    private static readonly IdentityHostOptions DefaultIdentity = new();
    private static readonly IConfiguration NoConfiguration = new ConfigurationBuilder().Build();

    public static bool SignInModulePresent(IServiceProvider services)
        => !Identity(services).BuiltInPasswordEndpoints
            && services.GetService<IServiceProviderIsService>()?.IsService(typeof(IIdentitySessionPort)) == true;

    public static NetworkSignIn.Verdict Configured(IServiceProvider services)
    {
        var configuration = Configuration(services);
        return Decide(services, NetworkSignIn.Exposed(configuration), configuration);
    }

    public Task StartingAsync(CancellationToken cancellationToken)
    {
        if (Configured(services) is { Starts: false, Refusal: var refusal }) { throw new InvalidOperationException(refusal); }
        return Task.CompletedTask;
    }

    public Task StartedAsync(CancellationToken cancellationToken)
    {
        var addresses = Bound();
        if (addresses is null) { return Task.CompletedTask; }
        if (addresses.Length == 0) { lifetime.ApplicationStarted.Register(() => Inspect(Bound() ?? [])); }
        else { Inspect(addresses); }
        return Task.CompletedTask;
    }

    private void Inspect(string[] addresses)
    {
        var configuration = Configuration(services);
        var bound = addresses.Where(address => !OpenPostureLoopback.IsLoopbackUrl(address) && !OpenPostureLoopback.IsDedicatedMtlsMeshUrl(address, configuration)).ToArray();
        if (bound.Length == 0) { return; }
        var verdict = Decide(services, bound, configuration);
        if (!verdict.Starts) { logger.LogError("{Refusal}", verdict.Refusal); }
        else if (Configured(services).OpenRegistration)
        {
            logger.LogError("The built-in registration is open, and a listener bound in code is beyond loopback: {Urls}. Name the listener in configuration (urls or {BindKey}) so registration is closed there, or bind loopback.",
                string.Join(", ", bound), BindPolicy.BindKey);
        }
        else { return; }

        exit.Fail();
        lifetime.StopApplication();
    }

    private string[]? Bound() => services.GetService<IServer>()?.Features.Get<IServerAddressesFeature>()?.Addresses.ToArray();

    private static NetworkSignIn.Verdict Decide(IServiceProvider services, IReadOnlyList<string> exposed, IConfiguration configuration)
        => NetworkSignIn.Decide(exposed, SignInModulePresent(services), Identity(services).BuiltInPasswordEndpoints, configuration);

    private static IdentityHostOptions Identity(IServiceProvider services)
        => services.GetService<IOptions<IdentityHostOptions>>()?.Value ?? DefaultIdentity;

    private static IConfiguration Configuration(IServiceProvider services) => services.GetService<IConfiguration>() ?? NoConfiguration;

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
