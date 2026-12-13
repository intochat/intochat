using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Runtime.Http.Connections.OAuth;
using DigitalBrain.Runtime.Http.Surface;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using IntoChat.OS.Host.Modules;
using IntoChat.OS.Modules.Identity.Connections;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Directory;
using IntoChat.OS.Modules.Identity.Grants;
using IntoChat.OS.Modules.Identity.Integrations;
using IntoChat.OS.Modules.Identity.Secrets;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Grants;

namespace IntoChat.OS.Modules.Identity;

public static class PlatformHosting
{
    public static void AddIntoChatOSPlatform(this ISiloBuilder silo)
    {
        var services = silo.Services;
        if (services.Any(service => service.ServiceType == typeof(PlatformRegistration))) { return; }
        services.AddSingleton<PlatformRegistration>();
        DigitalBrain.Invocation.RuntimeProtocol.Register(IntoChat.OS.Modules.Identity.Codes.CodesJson.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(IntoChat.OS.Modules.Identity.Keys.BrainKeysJson.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(IntoChat.OS.Modules.Identity.IdentityJsonContext.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(IntoChat.OS.Modules.Identity.Connections.ConnectionEndpointsJsonContext.Default);
        services.AddIdentity();
        services.TryAddSingleton<IntoChat.OS.Modules.Identity.Contracts.Codes.ICodeBook, IntoChat.OS.Modules.Identity.Codes.CodeBook>();
        services.TryAddSingleton<DigitalBrain.Invocation.IBrainKeySigner, IntoChat.OS.Modules.Identity.Keys.IdentityBrainKeySigner>();
        services.TryAddSingleton<DeploymentStorageIdentity>();
        silo.AddStartupTask<IdentityStartup>();
        services.AddMasterKeyWrapper();
        // Pricing and the compute ledger are 0.8.0. External calls are not charged.
        services.TryAddSingleton<DigitalBrain.Capabilities.Compute.ModulePriceListRegistry>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddGrantAdmission();
        services.AddSingleton<IConnectionBindings, IntoChat.OS.Modules.Identity.Connections.ConnectionBindings>();
        services.AddOsDirectoryPort();
        services.TryAddSingleton<IBrainOwnerDispatch, IntoChat.OS.Modules.Identity.Accounts.BrainOwnerDispatch>();
        services.TryAddSingleton<AuthorityNeurons>();
        services.TryAddSingleton<BrainBirths>();
        services.TryAddSingleton<IBrainBirths>(provider => provider.GetRequiredService<BrainBirths>());
        services.TryAddSingleton<BrainClaimService>();
        services.TryAddSingleton<PrincipalPasswords>();
        silo.AddStartupTask<IntoChat.OS.Modules.Identity.Accounts.OwnerBootstrap>(ServiceLifecycleStage.Active + 1);
        services.TryAddSingleton<IReadOnlyList<IntegrationSchema>>(provider =>
            IntegrationDiscovery.Collect(provider.GetRequiredService<ModuleInventory>().Modules));
        services.TryAddSingleton<IReadOnlyList<ConnectorDefinition>>(provider =>
            ConnectorDiscovery.Collect(provider.GetRequiredService<ModuleInventory>(), provider.GetRequiredService<IReadOnlyList<IntegrationSchema>>()));
        services.TryAddSingleton(typeof(IModuleIntegrations<>), typeof(ModuleIntegrations<>));
        services.TryAddSingleton<IntoChat.OS.Modules.Identity.Contracts.Entries.IBrainProviderKeys, IntoChat.OS.Modules.Identity.Entries.BrainProviderKeys>();
        services.TryAddSingleton<IntoChat.OS.Modules.Identity.Contracts.Entries.IBrainProviderKeyStatus, IntoChat.OS.Modules.Identity.Entries.BrainProviderKeyStatus>();
        services.TryAddSingleton<ConnectorCatalog>();
        services.TryAddSingleton<IConnectionCommands, ConnectionService>();
        services.TryAddSingleton<IDeploymentCredentials, DeploymentCredentials>();
        services.TryAddSingleton<ICapabilities, Capabilities>();
        silo.AddStartupTask<IntegrationSeeder>();
        services.TryAddSingleton<DigitalBrain.Identity.Local.Directory.IDirectoryChangeObserver>(
            provider => provider.GetRequiredService<IntoChat.OS.Modules.Identity.Authority.AuthorityMirror>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IIncomingGrainCallFilter, SiloAccessCallFilter>());
        silo.AddStartupTask<IntoChat.OS.Modules.Identity.Hosting.AccessPolicyValidation>();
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
        IntoChat.OS.Host.ServiceDefaults.EgressHosting.AddOsEgressHost(services, silo.Configuration);
        services.PostConfigure<OAuthConnectionsOptions>(options =>
        {
            if (options.PublicOrigin is { Host: "localhost" } origin
                && string.Equals(origin.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS"), StringComparison.Ordinal))
            {
                options.PublicOrigin = new Uri("http://localhost:5080");
            }
        });
        services.TryAddSingleton<IntoChat.OS.Modules.Identity.Contracts.Connections.IConnectionSecretBinder,
            IntoChat.OS.Modules.Identity.Connections.ConnectionSecretBinder>();
    }

    public static IEndpointRouteBuilder MapIntoChatOSPlatform(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapSecrets();
        endpoints.MapIntegrations();
        endpoints.MapConnectionNeurons();
        IntoChat.OS.Modules.Identity.Entries.BrainEntriesEndpoints.MapBrainEntries(endpoints);
        endpoints.MapCapabilities();
        IdentityEndpoints.Map(endpoints);
        IntoChat.OS.Modules.Identity.Handles.HandleRoutes.Map(endpoints);
        return endpoints;
    }

    private sealed class PlatformRegistration;
}
