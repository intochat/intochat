using DigitalBrain.Access;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Identity.Local.Directory;
using DigitalBrain.Invocation;
using DigitalBrain.Runtime.Http.Connections.OAuth;
using IntoChat.OS.Host.Modules;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Authority;
using IntoChat.OS.Modules.Identity.Codes;
using IntoChat.OS.Modules.Identity.Connections;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Codes;
using IntoChat.OS.Modules.Identity.Contracts.Connections;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using IntoChat.OS.Modules.Identity.Directory;
using IntoChat.OS.Modules.Identity.Entries;
using IntoChat.OS.Modules.Identity.Grants;
using IntoChat.OS.Modules.Identity.Handles;
using IntoChat.OS.Modules.Identity.Hosting;
using IntoChat.OS.Modules.Identity.Integrations;
using IntoChat.OS.Modules.Identity.Keys;
using IntoChat.OS.Modules.Identity.Secrets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Identity;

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
        services.TryAddSingleton<ICapabilities, Capabilities>();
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
            options.ProductName = "IntoChat.OS";
            options.ConfigHint = "IntoChatOS:Connections:PublicOrigin";
            options.HttpClientName = "IntoChat.OS.Connections.OAuth";
            options.MeteredHttpClientName = "IntoChat.OS.Connections.OAuth.Metered";
            options.DeviceHttpClientName = "IntoChat.OS.Connections.OAuthDevice";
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
