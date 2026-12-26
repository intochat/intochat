using IntoChat.Software.Marketplace.Runtime.Shell;
using IntoChat.Software.Marketplace.Runtime.Workspace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Apps;
using IntoChat.Software.Marketplace.Runtime.Workspace.Endpoints;
using IntoChat.Software.Marketplace.Runtime.Workspace.Features;
using IntoChat.Software.Marketplace.Runtime.Workspace.Friends;
using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Sharing;
using IntoChat.Software.Marketplace.Runtime.Workspace.Shell;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Host.Kernel;
using IntoChat.Sdk.Orleans.Runtime;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.AI.Ino;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host;
using IntoChat.Sdk.Sandbox.Wire;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Tools;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Software.Marketplace;

[SoftwarePackage("intochat", "marketplace", "1.0.0")]
public sealed class MarketplacePackage : ISoftware
{
    public static readonly SoftwareId PackageId = new("intochat", "marketplace");

    public static SoftwareDescriptor Descriptor => new(PackageId, "1.0.0")
    {
        SoftwareType = typeof(MarketplacePackage),
        NeuronTypes =
        [
            typeof(MarketplaceCatalog),
            typeof(InstalledAppsNeuron),
            typeof(App),
        ],
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IApp).Assembly,
        Title = "IntoChat Marketplace",
        Description = "Unified catalog for Apps, Knowledge Packs, and Skills governed by IntoChat Cloud distribution.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        Hosting = new SoftwareHosting(
            ResourceName: "marketplace",
            OptionsSection: SoftwareConfiguration.Section(PackageId)),
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        RuntimeProtocol.Register(CatalogContractsJson.Default);
        RuntimeProtocol.Register(MarketplaceContractsJson.Default);
        RuntimeProtocol.Register(BehaviorHostJsonContext.Default);
        RuntimeProtocol.Register(WorkspaceJsonContext.Default);
        RuntimeProtocol.Register(WorkspacePascalJsonContext.Default);

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IIncomingGrainCallFilter, MarketplaceWriteGuard>();
        services.AddSingleton<IIncomingGrainCallFilter, ResourceGrantGrainFilter>();

        services.TryAddSingleton(FeatureCatalog.From);
        services.TryAddSingleton<IHostedAppTypes>(static sp => sp.GetRequiredService<FeatureCatalog>());
        services.TryAddSingleton<FeatureLoader>();
        FeatureCatalog.RegisterScreen(typeof(IntoChat.Software.Marketplace.Runtime.Shell.Marketplace.MarketplaceApp), static () => IntoChat.Software.Marketplace.Runtime.Shell.Marketplace.MarketplaceApp.Bundle);
        IntoChat.Software.Marketplace.Runtime.Shell.Skills.ShippedSkillCatalog.Register(services);
        services.TryAddSingleton<IntoChat.Software.Marketplace.Runtime.Workspace.Scripts.IDefaultBehaviorSeeder, ShippedInoBehaviorSeeder>();
        if (IBehaviorScriptCompiler.TestDefault is { } testCompiler)
        {
            services.TryAddSingleton<IBehaviorScriptCompiler>(testCompiler);
        }

        services.TryAddSingleton<ISandboxRuntimeBridge, NullSandboxRuntimeBridge>();
        services.TryAddSingleton<ISandboxSignalForwarder>(static sp => sp.GetRequiredService<ISandboxRuntimeBridge>());
        services.TryAddSingleton<AppRuntimePorts>();
        services.TryAddSingleton<FriendsRuntimePorts>();
        services.TryAddSingleton<AppInstallerPorts>();
        services.TryAddSingleton<MarketplaceView>();
        services.TryAddSingleton<ICapabilitySatisfaction, ConnectedModuleSatisfaction>();
        services.TryAddSingleton<AppInstaller>();

        services.TryAddSingleton<IBrainOwners, IdentityBrainOwners>();
        services.TryAddSingleton<FriendsFriendCheck>();
        services.TryAddSingleton<IFriendCheck>(static sp => sp.GetRequiredService<FriendsFriendCheck>());
        services.TryAddSingleton<IFriendPeerDirectory>(static sp => sp.GetRequiredService<FriendsFriendCheck>());

        if (SoftwareConfiguration.IsEnabled(configuration, "intochat", "ui"))
        {
            ShellHosting.ConfigureServices(services, configuration);
        }

        services.AddNeuronProxies();
        _ = services.AddModuleEndpoints(endpoints =>
        {
            AppsEndpoints.Map(endpoints);
            if (SoftwareConfiguration.IsEnabled(configuration, "intochat", "ui"))
            {
                ShellHosting.MapEndpoints(endpoints);
            }
        });
    }
}

internal sealed class IdentityBrainOwners(IntoChat.Sdk.Identity.IIdentity identity) : IBrainOwners
{
    public async Task<string?> OwnerAccount(BrainId brain, CancellationToken cancellationToken = default)
        => (await identity.OwnerOfBrain(brain.Value, cancellationToken).ConfigureAwait(true))?.AccountId;
}
