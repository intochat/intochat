global using DigitalBrain.Brains;
global using DigitalBrain.Neurons;
global using DigitalBrain.Signals;
using System.Reflection;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Modules;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Modules.Options;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Routing;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Orleans.Hosting;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Host.Modules;

namespace IntoChat.OS.Modules.Apps;

[DigitalBrain.Modules.Module("apps")]
public sealed class AppsModule : DigitalBrain.Modules.Module, IHttpModule
{
    // R4-04: what the module needs from its host: its options section.
    public static DigitalBrain.Modules.ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [DigitalBrain.Modules.Setting.Of<AppsOptions>(ModuleConfiguration.ModuleOptionsSection(new ModuleId("apps")))],
        Secrets: []);

    public static System.Reflection.Assembly? Contracts { get; } = typeof(IntoChat.OS.Modules.Apps.IApp).Assembly;

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        DigitalBrain.Invocation.RuntimeProtocol.Register(CatalogContractsJson.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(IntoChat.OS.Modules.Apps.Session.CodebaseSessionJsonContext.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(IntoChat.OS.Apps.Codebase.CodebaseScreenJsonContext.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(FilesBrowserJsonContext.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(ChatWorkspaceJsonContext.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(MarketplaceContractsJson.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(IntoChat.OS.Modules.Apps.Packages.PackageJsonContext.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(FriendsJson.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(Scripts.BehaviorHostJsonContext.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(WorkspaceAppsJsonContext.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(IntoChat.OS.Modules.Flutter.ShellUiJsonContext.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(HandleLandingJsonContext.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(Spaces.SpaceHttpJsonContext.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(Spaces.SpaceSkillBundleJsonContext.Default);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IIncomingGrainCallFilter, MarketplaceWriteGuard>();
        if (!services.Any(static d => d.ServiceType == typeof(CompiledAppsRegistration) && d.ImplementationInstance is CompiledAppsRegistration reg && reg.Assembly == typeof(AppsModule).Assembly))
        {
            services.AddSingleton(new CompiledAppsRegistration(typeof(AppsModule).Assembly));
        }
        services.TryAddSingleton(FeatureCatalog.From);
        services.TryAddSingleton<ICompiledApps, CompiledAppsList>();
        services.TryAddSingleton<IHostedAppTypes, CatalogHostedAppTypes>();
        services.TryAddSingleton<FeatureLoader>();
        services.TryAddSingleton<IBehaviorScriptCompiler>(static sp =>
            sp.GetService<IntoChat.OS.Sandbox.Wire.IRoslynSandboxBridge>() is { } bridge
                ? new SandboxBridgeBehaviorScriptCompiler(bridge)
                : IBehaviorScriptCompiler.TestDefault
                    ?? new SandboxBridgeBehaviorScriptCompiler(
                        sp.GetRequiredService<IntoChat.OS.Sandbox.Wire.IRoslynSandboxBridge>()));
        services.TryAddSingleton<ISandboxRuntimeBridge, NullSandboxRuntimeBridge>();
        services.AddBuiltIn<IWorkspaceSandbox, ISandboxRuntimeBridge>(static sp => sp.GetRequiredService<ISandboxRuntimeBridge>());
        services.TryAddSingleton<WorkspaceSandboxRouter>();
        services.TryAddSingleton<MarketplaceView>();
        services.TryAddSingleton<IntoChat.OS.Modules.Identity.Contracts.Handles.IHandleLandingRenderer, MarketplaceHandleLandingRenderer>();
        services.TryAddSingleton<ICapabilitySatisfaction, ConnectedModuleSatisfaction>();
        services.TryAddSingleton<AppInstaller>();
        services.TryAddSingleton<ICapabilityCas>(sp => new BrainCasStoreAdapter(sp.GetService<DigitalBrain.State.IBrainCasStore>()));
        services.TryAddSingleton<ICapabilityCatalog>(sp => new MarketplaceCatalog(sp.GetRequiredService<MarketplaceView>(), sp.GetRequiredService<FeatureCatalog>()));
        services.TryAddSingleton<ICapabilityConsentPolicy>(_ => DigestConsentPolicy.Instance);
        services.TryAddSingleton<ICapabilityCompiler, NoOpCapabilityCompiler>();
        services.TryAddSingleton<ICapabilityCheck, NoCapabilityCheck>();
        services.TryAddSingleton<InstallationService>(sp => new InstallationService(
            sp.GetRequiredService<IInstallationStore>(),
            sp.GetRequiredService<ICapabilityCatalog>(),
            sp.GetRequiredService<ICapabilityCas>(),
            sp.GetRequiredService<ICapabilityConsentPolicy>(),
            sp.GetRequiredService<ICapabilityCompiler>(),
            sp.GetRequiredService<ICapabilityCheck>(),
            sp.GetService<TimeProvider>()));
        services.TryAddSingleton<IInstallationStore, InstallationStoreProvider>();
        services.TryAddSingleton<IBrainOwners, IdentityBrainOwners>();
        services.TryAddSingleton<FriendsFriendCheck>();
        services.TryAddSingleton<IFriendCheck>(static sp => sp.GetRequiredService<FriendsFriendCheck>());
        services.TryAddSingleton<IFriendPeerDirectory>(static sp => sp.GetRequiredService<FriendsFriendCheck>());

        services.AddHostedService<AppMenuHost>();
        services.AddNeuronProxies();
        StorageContentHosting.AddServices(services);
        services.TryAddSingleton<ArtCraftStudioDocumentNotifier>();
        services.TryAddSingleton<IStudioDocumentNotifier>(static sp => sp.GetRequiredService<ArtCraftStudioDocumentNotifier>());
        services.TryAddSingleton<IntoChat.OS.Modules.ArtCraft.Backends.IStudio3dDocumentSink>(static sp => sp.GetRequiredService<ArtCraftStudioDocumentNotifier>());
        services.TryAddSingleton(new IntoChat.OS.Host.Conversations.ConversationDefaults(
            DefaultAgentId: "ino",
            LegacyAgentKeyPrefix: "ino/conversations/",
            AllowedInviteSurfaces: ["chat.workspace", "friends.links", "app.settings"]));
        // FeatureBoot runs once the silo is active, as an Orleans startup task did.
        services.AddSingleton<ILifecycleParticipant<ISiloLifecycle>, FeatureBootLifecycle>();
        services.AddSingleton<ILifecycleParticipant<ISiloLifecycle>, FilesLifecycle>();
    }

    public void Configure(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        AppsEndpoints.Map(endpoints);
        ArtCraftWebEndpoints.Map(endpoints);
        Spaces.SpaceEndpoints.Map(endpoints);
    }
}
