using System.IO.Compression;
using DigitalBrain;
using IntoChat.Capabilities.Connections;
using IntoChat.Capabilities.Connections.Requests;
using IntoChat.Host.Directory;
using IntoChat.Host.Vault;
using IntoChat.Invocation;
using IntoChat.ComputeFabric.Domain;
using IntoChat.ComputeFabric.Domain.Backends;
using IntoChat.Host.Client;
using IntoChat.Host.Configuration;
using IntoChat.Host.Custody;
using IntoChat.Host.Custody.PinVault;
using IntoChat.Host.Execution;
using IntoChat.Host.Modules;
using IntoChat.Host.ServiceDefaults;
using IntoChat.Kernel.Auth;
using IntoChat.Kernel.Composition.Capabilities;
using IntoChat.Kernel.Composition.Kernel;
using IntoChat.Kernel.Mcp;
using IntoChat.Kernel.Platform;
using IntoChat.Kernel.Sandbox;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Apps.Scripts;
using IntoChat.Modules.Devices;
using IntoChat.Modules.Devices.Link;
using IntoChat.Modules.Identity;
using IntoChat.Modules.Identity.Hosting;
using IntoChat.Modules.Infrastructure.Secrets;
using IntoChat.OrleansHost;
using IntoChat.Sandbox.Wire;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Orleans.Configuration;
using Orleans.Serialization;
using Orleans.Storage;

namespace IntoChat.Kernel.AspireServer;

public static partial class ServerHostingExtensions
{
    private static void ConfigureJsonSerialization(IHostApplicationBuilder builder)
    {
        RuntimeProtocol.Register(KernelMcpJsonContext.Default);
        RuntimeProtocol.Register(BrainRelayJsonContext.Default);
        RuntimeProtocol.Register(IntoChat.Capabilities.Mesh.MeshJsonContext.Default);
        _ = builder.Services.ConfigureHttpJsonOptions(static options =>
        {
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, KernelMcpJsonContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Insert(1, SandboxWireJsonContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Insert(2, SandboxEdgeJsonContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Insert(3, IntoChat.Capabilities.Mesh.MeshJsonContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Add(RuntimeProtocol.Json.TypeInfoResolver!);
        });
    }

    private static void ConfigureShutdownTimeout(IHostApplicationBuilder builder)
        => _ = builder.Services.AddOptions<HostOptions>().Configure<IOptions<GrainCollectionOptions>, IConfiguration>(
            static (options, grains, configuration) =>
                options.ShutdownTimeout = ShutdownTimeout(configuration.GetValue<TimeSpan?>(HealthProbes.DrainDelayKey), grains.Value.DeactivationTimeout));

    private static void LoadOptionalConfigurationFile(IConfigurationBuilder configuration)
    {
        if (configuration is IConfiguration config && config[ConfigurationFileKey] is { Length: > 0 } configurationFile)
        {
            _ = configuration.AddJsonFile(configurationFile, optional: false, reloadOnChange: false);
        }
    }

    private static (IntoChatOSServerBuilder Definition, IntoChat.Modules.ModuleDescriptor[] Modules) ApplyServerBuilder(
        IHostApplicationBuilder builder,
        Action<IntoChatOSServerBuilder> configure)
    {
        var definition = new IntoChatOSServerBuilder();
        configure(definition);
        definition.ApplyServiceActions(builder.Services);
        _ = builder.Services.AddSingleton(definition);
        var (modules, statuses) = definition.SelectModules(builder.Configuration);
        _ = builder.Services.AddSingleton<IReadOnlyList<ModuleStatus>>(statuses);
        foreach (var status in statuses.Where(static s => s.State == ModuleState.Unlicensed))
        {
            _ = builder.Services.AddHealthChecks().AddCheck("module-" + status.Module, () => HealthCheckResult.Degraded(status.Reason));
        }

        _ = builder.Services.AddHostedService<ModuleStatusLogger>();
        return (definition, modules);
    }

    private static void ConfigureClusterAndCapabilities(
        IHostApplicationBuilder builder,
        IntoChat.Modules.ModuleDescriptor[] modules)
    {
        _ = builder.Services.AddSingleton(new ConnectionNeuronTypes(modules));
        IntoChat.Capabilities.Http.Egress.AddEgressClient(builder.Services, ArtCraftWasmBundleManager.EgressClientName, IntoChat.Capabilities.Http.EgressPolicy.Public);
        builder.Services.TryAddSingleton<IArtCraftWebBundleStore, RemoteArtCraftWebBundleStore>();
        _ = builder.AddKernelCapabilities();
    }

    private static void ConfigureOrleansSilo(
        IHostApplicationBuilder builder, IntoChatOSServerBuilder definition, IntoChat.Modules.ModuleDescriptor[] modules)
        => _ = builder.UseOrleans(silo => ConfigureSiloServices(silo, builder, definition, modules));

    private static void ConfigureSiloServices(
        ISiloBuilder silo, IHostApplicationBuilder builder, IntoChatOSServerBuilder definition,
        IntoChat.Modules.ModuleDescriptor[] modules)
    {
        HostCustodyHosting.AddHostMasterKeyCustody(silo.Services, silo.Configuration);
        SovereignStorageHosting.PreConfigureSiloJournaling(silo);
        _ = silo.AddIntoChatOrleansHost();
        RegisterSiloCustodyAndSerialization(silo);
        ConfigureSiloMembershipAndTimeouts(silo, builder);
        _ = silo.Services.AddIntoChatOSClient();
#if !INTOCHAT_OS_AOT
        if (definition.Dashboard)
        {
            _ = Orleans.Dashboard.ServiceCollectionExtensions.AddDashboard(silo);
        }
#endif
        _ = silo.AddIntoChatOS(modules);
        SecretsBackendHosting.RegisterPinVaultProvider(PinVaultHostingRegistration.RegisterServices);
        SecretsBackendHosting.AddSecretsBackend(silo.Services, silo.Configuration);
        SecretsBackendHosting.AddOnePasswordCredentialVault(silo.Services, silo.Configuration);
        SecretsBackendHosting.AddVaultwardenCredentialVault(silo.Services, silo.Configuration);
        silo.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IAppStorageHook, IntoChat.Modules.Postgres.Tables.TableStorageHook>());
        silo.Services.TryAddSingleton<IConsentedFolderRootProvider, IntoChat.Modules.Infrastructure.HostEdge.HostAccessRootProvider>();
        _ = silo.AddIntoChatOSConnections();
        foreach (var module in modules)
        {
            module.ConfigureServices(silo.Services, silo.Configuration);
        }

        OrleansAotResponses.Register(silo.Services);
    }

    private static void RegisterSiloCustodyAndSerialization(ISiloBuilder silo)
    {
        _ = silo.Services.AddSerializer(static serializer => _ = serializer.AddAssembly(typeof(ServerHostingExtensions).Assembly));
        _ = silo.AddStartupTask((provider, cancellationToken) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            BrainStoreCustody.Validate(provider);
            return Task.CompletedTask;
        });
        _ = silo.Services.AddSingleton<IGrainStorageSerializer>(static sp =>
            new OrleansGrainStorageSerializer(sp.GetRequiredService<Serializer>()));
    }

    private static void ConfigureSiloMembershipAndTimeouts(ISiloBuilder silo, IHostApplicationBuilder builder)
    {
        var isDevelopment = builder.Environment.IsDevelopment();
        var replicaCount = ResolveConfiguredReplicaCount(builder.Configuration);
        var topology = builder.Configuration[IntoChatOSNames.TopologyKey];
        var isLocalhostSingleSilo = replicaCount == 1 && (IntoChatOSNames.IsSovereignTopology(topology) || string.Equals(topology, IntoChatOSNames.TopologyLocal, StringComparison.OrdinalIgnoreCase));
        _ = silo.Configure<ClusterMembershipOptions>(membership => ConfigureSingleSiloMembership(membership, isDevelopment, isLocalhostSingleSilo));
        if (!isLocalhostSingleSilo) { return; }
        _ = silo.Configure<SiloMessagingOptions>(static msg => msg.ResponseTimeout = msg.ResponseTimeout < TimeSpan.FromMinutes(15) ? TimeSpan.FromMinutes(15) : msg.ResponseTimeout);
        _ = silo.Configure<ClientMessagingOptions>(static msg => msg.ResponseTimeout = msg.ResponseTimeout < TimeSpan.FromMinutes(15) ? TimeSpan.FromMinutes(15) : msg.ResponseTimeout);
    }

    private static void ConfigureSandboxAndComputeServices(IHostApplicationBuilder builder)
    {
        _ = builder.Services.Configure<SandboxOptions>(
            builder.Configuration.GetSection(IntoChat.Modules.Configuration.ModuleConfiguration.ModuleOptionsSection(SandboxOptions.SectionName)));
        _ = builder.Services.AddHttpClient("SandboxWorker");
        EgressHosting.AddOsEgressHost(builder.Services, builder.Configuration);
        builder.Services.TryAddSingleton(TimeProvider.System);
        _ = builder.Services.AddSingleton<AppTokenService>();
        builder.Services.TryAddSingleton<IConfinedProcessRunner>(static sp =>
            ConfinedProcessRunners.ForCurrentPlatform(sp.GetService<ILoggerFactory>()));
        _ = builder.Services.AddSingleton<HttpSandboxRuntimeBridge>();
        _ = builder.Services.Replace(ServiceDescriptor.Singleton<ISandboxRuntimeBridge>(static sp => sp.GetRequiredService<HttpSandboxRuntimeBridge>()));
        _ = builder.Services.Replace(ServiceDescriptor.Singleton<IRoslynSandboxBridge>(static sp => sp.GetRequiredService<HttpSandboxRuntimeBridge>()));
        builder.Services.TryAddSingleton<ILocalSandboxExecutor>(static sp => sp.GetRequiredService<HttpSandboxRuntimeBridge>());
        builder.Services.TryAddSingleton<IBehaviorSandboxExecutor>(static sp => sp.GetRequiredService<HttpSandboxRuntimeBridge>());
        _ = builder.Services.AddBuiltIn<IWorkspaceSandbox, PairedPcWorkspaceAdapter>();
        _ = builder.Services.Replace(ServiceDescriptor.Singleton<IDeviceChatRoute>(static sp => new ComputeWaterfallRouter(
            tier0LocalGpu: sp.GetService<JailedLocalGpuBackend>(),
            tier1PersonalPair: sp.GetService<NvidiaPairClusterBackend>(),
            tier1SovereignMesh: null,
            tier2CloudRelayRoute: sp.GetService<RelayDeviceChatRoute>())));
    }

    private static void ConfigureHttpInfrastructure(IHostApplicationBuilder builder)
    {
        _ = builder.Services.AddProblemDetails();
        _ = builder.Services.AddResponseCompression(static options =>
        {
            options.EnableForHttps = true;
            options.Providers.Add<BrotliCompressionProvider>();
            options.Providers.Add<GzipCompressionProvider>();
            options.MimeTypes = CompressedMimeTypes;
        });
        _ = builder.Services.Configure<BrotliCompressionProviderOptions>(static o => o.Level = CompressionLevel.Fastest);
        _ = builder.Services.Configure<GzipCompressionProviderOptions>(static o => o.Level = CompressionLevel.Fastest);
        _ = builder.AddIntoChatOSPlatform();
        _ = builder.Services.AddOptions<OsBrainStoreOptions>().BindConfiguration(OsBrainStoreOptions.Key)
            .PostConfigure<IConfiguration>((options, configuration) =>
            {
                var home = configuration[IntoChatOSNames.HomeKey];
                if (!string.IsNullOrWhiteSpace(home)) { options.Directory = Path.Combine(home, "state"); }
            });
        builder.Services.TryAddSingleton<IMasterKeyCustody>(provider => new ConfiguredMasterKeyCustody(
            System.Text.Encoding.UTF8.GetBytes(provider.GetRequiredService<IOptions<MasterKeyOptions>>().Value.MasterKey)));
        builder.Services.TryAddSingleton<IInvocationSink>(static sp => KernelInvocationSink.For(sp, string.Empty));
        _ = builder.Services.AddGrpc(static options => options.Interceptors.Add<BrainCallInterceptor>());
        builder.Services.TryAddSingleton<IntoChat.Host.Http.Surface.NeuronSurface>();
        _ = builder.Services.AddKernelBrainRelayTransport();
        _ = builder.Services.AddHealthChecks().AddCheck<OrleansSiloHealthCheck>("orleans-silo");
    }
}
