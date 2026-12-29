using IntoChat.Capabilities.Connections;
using IntoChat.Capabilities.Identity;
using IntoChat.Host.Custody;
using IntoChat.Host.Directory;
using IntoChat.Host.Http;
using IntoChat.Host.Http.OAuth;
using IntoChat.Host.Modules;
using IntoChat.Host.Vault;
using IntoChat.Identity.Accounts;
using IntoChat.Identity.Authority;
using IntoChat.Identity.Codes;
using IntoChat.Identity.Connections;
using IntoChat.Identity.Directory;
using IntoChat.Identity.Hosting;
using IntoChat.Identity.Keys;
using IntoChat.Invocation;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Secrets;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Identity;

public static class PlatformHosting
{
    private sealed class PlatformRegistration;

    public static void AddIntoChatOSPlatformServices(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (services.Any(service => service.ServiceType == typeof(PlatformRegistration))) { return; }
        services.AddSingleton<PlatformRegistration>();

        RegisterRuntimeProtocols();
        RegisterIdentityAndStorage(services);
        RegisterIntegrationsAndConnections(services, configuration);
    }

    private static void RegisterRuntimeProtocols()
    {
        RuntimeProtocol.Register(CodesJson.Default);
        RuntimeProtocol.Register(IdentityJsonContext.Default);
    }

    private static void RegisterIdentityAndStorage(IServiceCollection services)
    {
        services.AddIdentity();
        services.TryAddSingleton<ICodeBook, CodeBook>();
        services.TryAddSingleton<IBrainKeySigner, BrainKeySigner>();
        services.AddMasterKeyCustody().AddSecretVault();
        services.TryAddSingleton(TimeProvider.System);
        services.AddAppGrantStore();
        services.AddSingleton<IConnectionBindings, ConnectionBindings>();
        services.AddOsDirectoryPort();
        services.TryAddSingleton<IBrainOwnerDispatch, BrainOwnerDispatch>();
        services.TryAddSingleton<StateStorePrincipalCredentialStore>();
        services.TryAddSingleton<AuthorityNeurons>();
        services.TryAddSingleton<BrainBirths>();
        services.TryAddSingleton<IBrainBirths>(provider => provider.GetRequiredService<BrainBirths>());
        services.TryAddSingleton<PrincipalPasswords>();
        services.AddHostedService<OwnerBootstrap>();
        services.TryAddSingleton<IDirectoryChangeObserver>(provider => provider.GetRequiredService<AuthorityMirror>());
    }

    private static void RegisterIntegrationsAndConnections(IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton<IReadOnlyList<ConnectorDefinition>>(provider =>
            provider.GetRequiredService<ModuleInventory>().DeclaredConnectors());
        services.TryAddSingleton<IConnectionCommands, ConnectionService>();
        RegisterOAuthAndEgress(services, configuration);
        services.TryAddSingleton<IConnectionSecretBinder, ConnectionSecretBinder>();
    }

    private static void RegisterOAuthAndEgress(IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton<IOAuthDeviceGrantAcceptor, OsOAuthDeviceGrantAcceptor>();
        services.TryAddSingleton<IOAuthDeviceAuthorizationGate, OsOAuthDeviceAuthorizationGate>();
        services.AddDigitalBrainOAuthConnections(options =>
        {
            options.ProductName = "IntoChat";
            options.ConfigHint = "IntoChatOS:Connections:PublicOrigin";
            options.HttpClientName = "IntoChat.Connections.OAuth";
            options.MeteredHttpClientName = "IntoChat.Connections.OAuth.Metered";
            options.DeviceHttpClientName = "IntoChat.Connections.OAuthDevice";
        });
        EgressHosting.AddOsEgressHost(services, configuration);
        services.PostConfigure<OAuthConnectionsOptions>(options =>
        {
            if (options.PublicOrigin is { Host: "localhost" } origin
                && string.Equals(origin.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS"), StringComparison.Ordinal))
            {
                options.PublicOrigin = new Uri("http://localhost:5080");
            }
        });
    }

    public static IEndpointRouteBuilder MapIntoChatOSPlatform(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapVault();
        endpoints.MapConnectionNeurons();
        IdentityEndpoints.Map(endpoints);
        return endpoints;
    }
}
