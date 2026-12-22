using IntoChat.Capabilities.Compute;
using IntoChat.Capabilities.Connections;
using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Capabilities.Connections.Integrations;
using IntoChat.Capabilities.Connections.Requests;
using IntoChat.Host.Directory;
using IntoChat.Host.Http.OAuth;
using IntoChat.Host.Modules;
using IntoChat.Host.ServiceDefaults;
using IntoChat.Invocation;
using IntoChat.Modules.Identity.Accounts;
using IntoChat.Modules.Identity.Authority;
using IntoChat.Modules.Identity.Codes;
using IntoChat.Modules.Identity.Connections;
using IntoChat.Modules.Identity.Contracts.Accounts;
using IntoChat.Modules.Identity.Contracts.Codes;
using IntoChat.Modules.Identity.Contracts.Connections;
using IntoChat.Modules.Identity.Contracts.Entries;
using IntoChat.Modules.Identity.Directory;
using IntoChat.Modules.Identity.Entries;
using IntoChat.Modules.Identity.Grants;
using IntoChat.Modules.Identity.Handles;
using IntoChat.Modules.Identity.Hosting;
using IntoChat.Modules.Identity.Integrations;
using IntoChat.Modules.Identity.Keys;
using IntoChat.Modules.Identity.Secrets;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Modules.Identity;

public static class PlatformHosting
{
    private sealed class PlatformRegistration;

    public static void AddIntoChatOSPlatform(this ISiloBuilder silo)
    {
        var services = silo.Services;
        if (services.Any(service => service.ServiceType == typeof(PlatformRegistration))) { return; }
        services.AddSingleton<PlatformRegistration>();

        RegisterRuntimeProtocols();
        RegisterIdentityAndStorage(silo, services);
        RegisterIntegrationsAndConnections(silo, services);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IIncomingGrainCallFilter, SiloAccessCallFilter>());
        silo.AddStartupTask<AccessPolicyValidation>();
    }

    private static void RegisterRuntimeProtocols()
    {
        RuntimeProtocol.Register(CodesJson.Default);
        RuntimeProtocol.Register(BrainKeysJson.Default);
        RuntimeProtocol.Register(IdentityJsonContext.Default);
    }

    private static void RegisterIdentityAndStorage(ISiloBuilder silo, IServiceCollection services)
    {
        services.AddIdentity();
        services.TryAddSingleton<ICodeBook, CodeBook>();
        services.TryAddSingleton<IBrainKeySigner, IdentityBrainKeySigner>();
        services.TryAddSingleton<DeploymentStorageIdentity>();
        silo.AddStartupTask<IdentityStartup>();
        services.AddMasterKeyWrapper();
        services.TryAddSingleton<ModulePriceListRegistry>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddGrantAdmission();
        services.AddSingleton<IConnectionBindings, ConnectionBindings>();
        services.AddOsDirectoryPort();
        services.TryAddSingleton<IBrainOwnerDispatch, BrainOwnerDispatch>();
        services.TryAddSingleton<AuthorityNeurons>();
        services.TryAddSingleton<BrainBirths>();
        services.TryAddSingleton<IBrainBirths>(provider => provider.GetRequiredService<BrainBirths>());
        services.TryAddSingleton<BrainClaimService>();
        services.TryAddSingleton<PrincipalPasswords>();
        silo.AddStartupTask<OwnerBootstrap>(ServiceLifecycleStage.Active + 1);
        services.TryAddSingleton<IDirectoryChangeObserver>(provider => provider.GetRequiredService<AuthorityMirror>());
    }

    private static void RegisterIntegrationsAndConnections(ISiloBuilder silo, IServiceCollection services)
    {
        services.TryAddSingleton<IReadOnlyList<IntegrationSchema>>(provider =>
            IntegrationDiscovery.Collect(provider.GetRequiredService<ModuleInventory>().Modules));
        services.TryAddSingleton<IReadOnlyList<ConnectorDefinition>>(provider =>
            ConnectorDiscovery.Collect(provider.GetRequiredService<ModuleInventory>(), provider.GetRequiredService<IReadOnlyList<IntegrationSchema>>()));
        services.TryAddSingleton(typeof(IModuleIntegrations<>), typeof(ModuleIntegrations<>));
        services.TryAddSingleton<IBrainProviderKeys, BrainProviderKeys>();
        services.TryAddSingleton<IBrainProviderKeyStatus, BrainProviderKeyStatus>();
        services.TryAddSingleton<ConnectorCatalog>();
        services.TryAddSingleton<IConnectionCommands, ConnectionService>();
        services.TryAddSingleton<IDeploymentCredentials, DeploymentCredentials>();
        services.TryAddSingleton<ICapabilities, Integrations.Capabilities>();
        silo.AddStartupTask<IntegrationSeeder>();
        RegisterOAuthAndEgress(silo, services);
        services.TryAddSingleton<IConnectionSecretBinder, ConnectionSecretBinder>();
    }

    private static void RegisterOAuthAndEgress(ISiloBuilder silo, IServiceCollection services)
    {
        services.TryAddSingleton<IOAuthIntegrationResolver, OsOAuthIntegrationResolver>();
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
        EgressHosting.AddOsEgressHost(services, silo.Configuration);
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
        endpoints.MapSecrets();
        endpoints.MapIntegrations();
        endpoints.MapConnectionNeurons();
        BrainEntriesEndpoints.MapBrainEntries(endpoints);
        endpoints.MapCapabilities();
        IdentityEndpoints.Map(endpoints);
        HandleRoutes.Map(endpoints);
        return endpoints;
    }
}
