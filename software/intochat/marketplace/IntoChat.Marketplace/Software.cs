using IntoChat.Access;
using IntoChat.Host.Http.Surface;
using IntoChat.Host.Kernel;
using IntoChat.Host.Orleans;
using IntoChat.Invocation;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Apps.Scripts;
using IntoChat.Sandbox.Wire;
using IntoChat.Software;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Marketplace;

[SoftwarePackage("intochat", "marketplace", "1.0.0")]
public sealed class MarketplacePackage : ISoftware
{
    public static readonly SoftwareId PackageId = new("intochat", "marketplace");

    public static SoftwareDescriptor Descriptor => new(PackageId, "1.0.0")
    {
        SoftwareType = typeof(MarketplacePackage),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IApp).Assembly,
        Title = "IntoChat Marketplace",
        Description = "Unified catalog for Apps, Knowledge Packs, and Skills governed by IntoChat Cloud distribution.",
        Isolation = SoftwareIsolation.SandboxScript,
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
        FeatureCatalog.RegisterScreen(typeof(IntoChat.Apps.Marketplace.MarketplaceApp), static () => IntoChat.Apps.Marketplace.MarketplaceApp.Bundle);
        IntoChat.Apps.Skills.ShippedSkillCatalog.Register(services);
        services.TryAddSingleton<IntoChat.Modules.Apps.Scripts.IDefaultBehaviorSeeder, ShippedInoBehaviorSeeder>();
        BuiltInSuiteDescriptors.Register(services);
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
        services.TryAddSingleton<ArtCraftStudioDocumentNotifier>();
        services.TryAddSingleton<IStudioDocumentNotifier>(static sp => sp.GetRequiredService<ArtCraftStudioDocumentNotifier>());
        services.TryAddSingleton<ArtCraft.Suite.IStudioWindowBridge, ArtCraftStudioWindowBridge>();

        if (SoftwareConfiguration.IsEnabled(configuration, "intochat", "ui"))
        {
            ShellHosting.ConfigureServices(services, configuration);
        }

        services.AddNeuronProxies();
        _ = services.AddModuleEndpoints(endpoints =>
        {
            AppsEndpoints.Map(endpoints);
            ArtCraftWebEndpoints.Map(endpoints);
            if (SoftwareConfiguration.IsEnabled(configuration, "intochat", "ui"))
            {
                ShellHosting.MapEndpoints(endpoints);
            }
        });
    }
}

internal sealed class IdentityBrainOwners(IntoChat.Capabilities.Identity.IIdentity identity) : IBrainOwners
{
    public async Task<string?> OwnerAccount(BrainId brain, CancellationToken cancellationToken = default)
        => (await identity.OwnerOfBrain(brain.Value, cancellationToken).ConfigureAwait(true))?.AccountId;
}
