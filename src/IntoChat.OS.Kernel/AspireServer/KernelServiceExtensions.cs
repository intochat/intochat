using System.IO.Compression;
using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Graph;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Identity.Local.Directory;
using DigitalBrain.Identity.Local.Vault;
using DigitalBrain.Invocation;
using DigitalBrain.Runtime.Orleans;
using IntoChat.ComputeFabric.Domain;
using IntoChat.ComputeFabric.Domain.Backends;
using IntoChat.OS.Host.Client;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Custody;
using IntoChat.OS.Host.Custody.PinVault;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Host.Modules;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Kernel.Auth;
using IntoChat.OS.Kernel.Composition.Capabilities;
using IntoChat.OS.Kernel.Composition.Kernel;
using IntoChat.OS.Kernel.Mcp;
using IntoChat.OS.Kernel.Platform;
using IntoChat.OS.Kernel.Platform.BrainTelemetry;
using IntoChat.OS.Kernel.Sandbox;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Link;
using IntoChat.OS.Modules.Identity;
using IntoChat.OS.Modules.Identity.Hosting;
using IntoChat.OS.Modules.Infrastructure.Secrets;
using IntoChat.OS.OrleansHost;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orleans.Configuration;
using Orleans.Hosting;
using Orleans.Serialization;
using Orleans.Storage;

namespace IntoChat.OS.Kernel.AspireServer;

public static partial class ServerHostingExtensions
{
    private static StartupPhaseTimings RegisterStartupTimings(IHostApplicationBuilder builder)
    {
        var startupTimings = new StartupPhaseTimings();
        _ = builder.Services.AddSingleton(startupTimings);
        _ = builder.Services.AddHostedService<StartupPhaseTimingsHostedService>();
        return startupTimings;
    }

    private static void ConfigureJsonSerialization(IHostApplicationBuilder builder)
    {
        RuntimeProtocol.Register(KernelMcpJsonContext.Default);
        RuntimeProtocol.Register(DigitalBrain.Capabilities.Mesh.MeshJsonContext.Default);
        _ = builder.Services.ConfigureHttpJsonOptions(static options =>
        {
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, KernelMcpJsonContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Insert(1, SandboxWireJsonContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Insert(2, SandboxEdgeJsonContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Insert(3, DigitalBrain.Capabilities.Mesh.MeshJsonContext.Default);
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

    private static (IntoChatOSServerBuilder Definition, OsModule[] Modules) ApplyServerBuilder(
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

    private static IReadOnlyList<Type> BuildNeuronModules(IntoChatOSServerBuilder definition, OsModule[] modules)
        => [.. definition.NeuronModules
            .Concat(modules.Select(static module => module.Neurons).OfType<Type>())
            .Append(typeof(AuthorityPlainNeurons))
            .Append(typeof(LocalVaultModule))
            .Append(typeof(LocalDirectoryModule))
            .Append(typeof(GraphModule))
            .Distinct()];

    private static void ConfigureClusterAndCapabilities(
        IHostApplicationBuilder builder,
        OsModule[] modules,
        IReadOnlyList<Type> neuronModules)
    {
        _ = builder.Services.AddSingleton(new ConnectionNeuronTypes(neuronModules));
        System.Reflection.Assembly[] signalAssemblies =
        [
            .. neuronModules.Select(static module => module.Assembly)
                .Concat(modules.Select(static module => module.Type.Assembly))
                .Concat(modules.Select(static module => module.Contracts).OfType<System.Reflection.Assembly>())
                .Append(typeof(Signal).Assembly)
                .Append(typeof(DigitalBrain.Brains.IBrain).Assembly)
                .Append(typeof(IConnection).Assembly)
                .Append(typeof(IConnectionRequests).Assembly)
                .Distinct()
        ];
        builder.Services.TryAddSingleton<IBrainKeyCustody>(static sp => new OsBrainKeyCustody(sp.GetRequiredService<IMasterKeyCustody>()));
        DigitalBrain.Capabilities.Http.Egress.AddEgressClient(builder.Services, ArtCraftWasmBundleManager.EgressClientName, DigitalBrain.Capabilities.Http.EgressPolicy.Public);
        builder.Services.TryAddSingleton<IArtCraftWebBundleStore, RemoteArtCraftWebBundleStore>();
        _ = builder.UseClusterStore(new BrainStorageRegistration(signalAssemblies));
        _ = builder.AddKernelCapabilities();
        DigitalBrain.Runtime.Orleans.TopologyHosting.UseRuntimeOptions(builder, OsRuntimeOptions.Value);
        DigitalBrain.Runtime.Orleans.TopologyHosting.UseModuleTopology(builder, neuronModules, [], [.. modules.SelectMany(static m => m.TopologyProfiles)]);
    }

    private static void ConfigureOrleansSilo(
        IHostApplicationBuilder builder, IntoChatOSServerBuilder definition, OsModule[] modules,
        IReadOnlyList<Type> neuronModules, StartupPhaseTimings startupTimings)
        => _ = builder.UseOrleans(silo => ConfigureSiloServices(silo, builder, definition, modules, neuronModules, startupTimings));

    private static void ConfigureSiloServices(
        ISiloBuilder silo, IHostApplicationBuilder builder, IntoChatOSServerBuilder definition,
        OsModule[] modules, IReadOnlyList<Type> neuronModules, StartupPhaseTimings startupTimings)
    {
        HostCustodyHosting.AddHostMasterKeyCustody(silo.Services, silo.Configuration);
        SovereignStorageHosting.PreConfigureSiloJournaling(silo);
        DigitalBrain.Runtime.Orleans.TopologyHosting.ConfigureTopologySilo(silo);
        _ = silo.AddIntoChatOrleansHost();
        RegisterSiloTelemetryAndCustody(silo, startupTimings);
        ConfigureSiloMembershipAndTimeouts(silo, builder);
        _ = silo.Services.AddIntoChatOSClient();
#if !INTOCHAT_OS_AOT
        _ = silo.AddOrleansDashboard(definition.Dashboard);
#endif
        _ = silo.AddIntoChatOS(modules);
        SecretsBackendHosting.RegisterPinVaultProvider(PinVaultHostingRegistration.RegisterServices);
        SecretsBackendHosting.AddSecretsBackend(silo.Services, silo.Configuration);
        SecretsBackendHosting.AddOnePasswordCredentialVault(silo.Services, silo.Configuration);
        SecretsBackendHosting.AddVaultwardenCredentialVault(silo.Services, silo.Configuration);
        silo.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IAppStorageHook, IntoChat.OS.Modules.Postgres.Tables.TableStorageHook>());
        silo.Services.TryAddSingleton<IConsentedFolderRootProvider, IntoChat.OS.Modules.Microsoft.Windows.WindowsConsentedFolderRootProvider>();
        _ = silo.AddIntoChatOSConnections();
        foreach (var module in modules) { module.ConfigureServices(silo.Services, silo.Configuration); module.Register(silo.Services); }
        OsModule.HostIndependents(silo.Services, silo.Configuration, neuronModules, modules);
        OrleansAotResponses.Register(silo.Services);
    }

    private static void RegisterSiloTelemetryAndCustody(ISiloBuilder silo, StartupPhaseTimings startupTimings)
    {
        silo.Services.TryAddSingleton<BrainActivityHub>();
        _ = silo.Services.Replace(ServiceDescriptor.Singleton<DigitalBrain.Kernel.IBrainActivityTap>(
            static sp => sp.GetRequiredService<BrainActivityHub>()));
        silo.Services.TryAddSingleton<WholeBrainGraphService>();
        _ = silo.Services.AddSerializer(static serializer => _ = serializer.AddAssembly(typeof(ServerHostingExtensions).Assembly));
        _ = silo.AddStartupTask((provider, cancellationToken) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            BrainStoreCustody.Validate(provider);
            startupTimings.MarkCustodyValidated();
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
        var isLocalhostSingleSilo = replicaCount == 1
            && (IntoChatOSNames.IsSovereignTopology(topology)
                || string.Equals(topology, IntoChatOSNames.TopologyLocal, StringComparison.OrdinalIgnoreCase));
        _ = silo.Configure<ClusterMembershipOptions>(membership => ConfigureSingleSiloMembership(membership, isDevelopment, isLocalhostSingleSilo));
        if (!isLocalhostSingleSilo)
        {
            return;
        }

        _ = silo.Configure<SiloMessagingOptions>(static msg => msg.ResponseTimeout = msg.ResponseTimeout < TimeSpan.FromMinutes(2) ? TimeSpan.FromMinutes(2) : msg.ResponseTimeout);
        _ = silo.Configure<ClientMessagingOptions>(static msg => msg.ResponseTimeout = msg.ResponseTimeout < TimeSpan.FromMinutes(2) ? TimeSpan.FromMinutes(2) : msg.ResponseTimeout);
    }

    private static void ConfigureSandboxAndComputeServices(IHostApplicationBuilder builder)
    {
        _ = builder.Services.Configure<SandboxOptions>(
            builder.Configuration.GetSection(DigitalBrain.Modules.Configuration.ModuleConfiguration.ModuleOptionsSection(SandboxOptions.SectionName)));
        _ = builder.Services.AddHttpClient("SandboxWorker");
        EgressHosting.AddOsEgressHost(builder.Services, builder.Configuration);
        builder.Services.TryAddSingleton(TimeProvider.System);
        _ = builder.Services.AddSingleton<WebViewTickets>();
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
        _ = builder.UseOrleans(static silo => silo.AddKernelPlatform());
    }
}
