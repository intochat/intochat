using System.IO.Compression;
using DigitalBrain;
using IntoChat.Capabilities.Connections;
using IntoChat.Capabilities.Connections.Requests;
using IntoChat.Host.Client;
using IntoChat.Host.Configuration;
using IntoChat.Host.Custody;
using IntoChat.Host.Directory;
using IntoChat.Host.Execution;
using IntoChat.Host.Http;
using IntoChat.Host.Mesh;
using IntoChat.Host.Modules;
using IntoChat.Host.Vault;
using IntoChat.Invocation;
using IntoChat.Kernel;
using IntoChat.Kernel.Composition.Capabilities;
using IntoChat.Kernel.Composition.Kernel;
using IntoChat.Kernel.Mcp;
using IntoChat.Kernel.Platform;
using IntoChat.Kernel.Sandbox;
using IntoChat.Mesh;
using IntoChat.Mesh.Presentation;
using IntoChat.Modules;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Apps.Scripts;
using IntoChat.Modules.Configuration;
using IntoChat.Modules.Devices;
using IntoChat.Modules.Devices.Link;
using IntoChat.Modules.Identity;
using IntoChat.Modules.Identity.Accounts;
using IntoChat.Modules.Identity.Hosting;
using IntoChat.Modules.Infrastructure.Secrets;
using IntoChat.OrleansHost;
using IntoChat.Runtime.Orleans;
using IntoChat.Sandbox.Wire;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Orleans.Configuration;
using Orleans.Serialization;
using Orleans.Storage;

namespace IntoChat.Runtime.Hosting;

public sealed record RuntimeHostOptions(bool EnableOrleansDashboard = false);

public static class RuntimeHostExtensions
{
    public const string ConfigurationFileKey = "IntoChatOS:ConfigurationFile";
    public const string ConfigurationFileEnvironmentVariable = "IntoChatOS__ConfigurationFile";

    public static readonly TimeSpan ShutdownMargin = TimeSpan.FromSeconds(10);

    internal static readonly string[] CompressedMimeTypes =
        ["application/wasm", "text/javascript", "application/javascript", "text/css", "image/svg+xml", "font/ttf", "font/otf"];

    public static IHostApplicationBuilder AddIntoChatRuntime(
        this IHostApplicationBuilder builder,
        IReadOnlyList<ModuleDescriptor> modules,
        RuntimeHostOptions? options = null,
        Action<IServiceCollection>? configureServices = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(modules);
        options ??= new RuntimeHostOptions();
        LoadOptionalConfigurationFile(builder.Configuration);
        _ = builder.AddRuntimeDefaults();
        ConfigureJsonSerialization(builder);
        ConfigureShutdownTimeout(builder);
        var active = SelectEnabledModules(modules, builder.Configuration);
        _ = builder.Services.AddSingleton(options);
        configureServices?.Invoke(builder.Services);
        ConfigureClusterAndCapabilities(builder, active);
        _ = builder.UseOrleans(silo => ConfigureSiloServices(silo, builder, options, active));
        ConfigureSandboxAndComputeServices(builder);
        ConfigureHttpInfrastructure(builder);
        return builder;
    }

    public static WebApplication MapIntoChatRuntime(
        this WebApplication app,
        Action<WebApplication>? beforeAccountSession = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (!((IApplicationBuilder)app).Properties.TryAdd("IntoChat.Mapped", true))
        {
            throw new InvalidOperationException("MapIntoChatRuntime runs once per application.");
        }

        var meshOptions = ResolveAndApplyMeshIsolation(app);
        SandboxEdgeUnixSocketHost.UseSandboxEdgeSocketRouteIsolation(app);
        if (meshOptions is { Enabled: true })
        {
            _ = app.UseMeshOwnerEdgeGateway(MeshHttpEndpoints.DefaultPrefix, app.Services.GetService<TimeProvider>());
        }

        _ = app.UseStaticWebShell();
        app.UsePlatformHttp(beforeAccountSession: beforeAccountSession);
        _ = app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15) });
        _ = app.UseGrpcWeb(new GrpcWebOptions { DefaultEnabled = true });
        MapOrleansDashboard(app);
        MapCoreEndpoints(app, meshOptions);
        _ = app.MapIntoChatOSModules();
        _ = app.MapIntoChatOSPlatform();
        _ = app.MapGrpcService<NeuronsGrpcService>().WithMetadata(IntoChat.Capabilities.Identity.GuestSurface.Door.Instance);
        return app;
    }

    public static TimeSpan ShutdownTimeout(TimeSpan? drainDelay, TimeSpan deactivationTimeout)
        => (drainDelay is { } delay && delay > TimeSpan.Zero ? delay : TimeSpan.Zero) + deactivationTimeout + ShutdownMargin;

    private static void LoadOptionalConfigurationFile(IConfigurationBuilder configuration)
    {
        if (configuration is IConfiguration config && config[ConfigurationFileKey] is { Length: > 0 } configurationFile)
        {
            _ = configuration.AddJsonFile(configurationFile, optional: false, reloadOnChange: false);
        }
    }

    private static ModuleDescriptor[] SelectEnabledModules(IReadOnlyList<ModuleDescriptor> modules, IConfiguration configuration)
    {
        var disabled = configuration.GetSection(ModuleConfiguration.ModulesSectionName)
            .GetChildren()
            .Where(static section => section.GetValue<bool?>("Enabled") == false)
            .Select(static section => section.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var active = new List<ModuleDescriptor>(modules.Count);
        foreach (var module in modules)
        {
            var id = module.Id.ToString();
            if (seen.Add(id) && !disabled.Contains(id))
            {
                active.Add(module);
            }
        }

        return [.. active];
    }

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
                options.ShutdownTimeout = ShutdownTimeout(configuration.GetValue<TimeSpan?>("IntoChatOS:Http:DrainDelay"), grains.Value.DeactivationTimeout));

    private static void ConfigureClusterAndCapabilities(IHostApplicationBuilder builder, ModuleDescriptor[] modules)
    {
        _ = builder.Services.AddSingleton(new ConnectionNeuronTypes(modules));
        IntoChat.Capabilities.Http.Egress.AddEgressClient(
            builder.Services,
            IntoChat.Provisioning.Software.LocalSoftwareWebBundleHost.EgressClientName,
            IntoChat.Capabilities.Http.EgressPolicy.Public);
        builder.Services.TryAddSingleton<IntoChat.Provisioning.Software.ISoftwareRegistry, IntoChat.Provisioning.Software.SoftwareRegistry>();
        builder.Services.TryAddSingleton<IntoChat.Software.ISoftwareWebBundleHost, IntoChat.Provisioning.Software.LocalSoftwareWebBundleHost>();
        builder.Services.TryAddSingleton<IArtCraftWebBundleStore, RemoteArtCraftWebBundleStore>();
        _ = builder.AddKernelCapabilities();
    }

    private static void ConfigureSiloServices(
        ISiloBuilder silo,
        IHostApplicationBuilder builder,
        RuntimeHostOptions options,
        ModuleDescriptor[] modules)
    {
        CustodyHosting.AddIntoChatCustody(silo.Services, silo.Configuration);
        SovereignStorageHosting.PreConfigureSiloJournaling(silo);
        _ = silo.AddIntoChatOrleansHost();
        _ = silo.Services.AddSerializer(static serializer => _ = serializer.AddAssembly(typeof(RuntimeHostExtensions).Assembly));
        _ = silo.AddStartupTask((provider, ct) =>
        {
            ct.ThrowIfCancellationRequested();
            BrainStoreCustody.Validate(provider);
            return Task.CompletedTask;
        });
        _ = silo.Services.AddSingleton<IGrainStorageSerializer>(static sp =>
            new OrleansGrainStorageSerializer(sp.GetRequiredService<Serializer>()));
        ConfigureSingleSiloTimeouts(silo, builder);
        _ = silo.Services.AddIntoChatOSClient();
#if !INTOCHAT_OS_AOT
        if (options.EnableOrleansDashboard)
        {
            _ = global::Orleans.Dashboard.ServiceCollectionExtensions.AddDashboard(silo);
        }
#endif
        _ = silo.AddIntoChatOS(modules);
        SecretsBackendHosting.AddSecretsBackend(silo.Services, silo.Configuration);
        SecretsBackendHosting.AddOnePasswordCredentialVault(silo.Services, silo.Configuration);
        SecretsBackendHosting.AddVaultwardenCredentialVault(silo.Services, silo.Configuration);
        silo.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IAppStorageHook, IntoChat.Modules.Postgres.Tables.TableStorageHook>());
        silo.Services.TryAddSingleton<IConsentedFolderRootProvider, IntoChat.Host.Execution.HostAccessRootProvider>();
        _ = silo.AddIntoChatOSConnections();
        foreach (var module in modules)
        {
            module.ConfigureServices(silo.Services, silo.Configuration);
        }

        OrleansAotResponses.Register(silo.Services);
    }

    private static void ConfigureSingleSiloTimeouts(ISiloBuilder silo, IHostApplicationBuilder builder)
    {
        var isDevelopment = builder.Environment.IsDevelopment();
        var topology = builder.Configuration[IntoChatOSNames.TopologyKey];
        var isLocalhostSingleSilo = IntoChatOSNames.IsSovereignTopology(topology)
            || string.Equals(topology, IntoChatOSNames.TopologyLocal, StringComparison.OrdinalIgnoreCase);
        _ = silo.Configure<ClusterMembershipOptions>(membership =>
            OrleansHostHostingExtensions.ConfigureSingleSiloMembership(membership, isDevelopment, isLocalhostSingleSilo));
        if (!isLocalhostSingleSilo) { return; }
        _ = silo.Configure<SiloMessagingOptions>(static msg => msg.ResponseTimeout = msg.ResponseTimeout < TimeSpan.FromMinutes(15) ? TimeSpan.FromMinutes(15) : msg.ResponseTimeout);
        _ = silo.Configure<ClientMessagingOptions>(static msg => msg.ResponseTimeout = msg.ResponseTimeout < TimeSpan.FromMinutes(15) ? TimeSpan.FromMinutes(15) : msg.ResponseTimeout);
    }

    private static void ConfigureSandboxAndComputeServices(IHostApplicationBuilder builder)
    {
        _ = builder.Services.Configure<SandboxOptions>(
            builder.Configuration.GetSection(ModuleConfiguration.ModuleOptionsSection(SandboxOptions.SectionName)));
        _ = builder.Services.AddHttpClient("SandboxWorker");
        EgressHosting.AddOsEgressHost(builder.Services, builder.Configuration);
        builder.Services.TryAddSingleton(TimeProvider.System);
        _ = builder.Services.AddSingleton<AppTokenService>();
        _ = builder.Services.AddSingleton<HttpSandboxRuntimeBridge>();
        _ = builder.Services.Replace(ServiceDescriptor.Singleton<ISandboxRuntimeBridge>(static sp => sp.GetRequiredService<HttpSandboxRuntimeBridge>()));
        _ = builder.Services.Replace(ServiceDescriptor.Singleton<IRoslynSandboxBridge>(static sp => sp.GetRequiredService<HttpSandboxRuntimeBridge>()));
        builder.Services.TryAddSingleton<ILocalSandboxExecutor>(static sp => sp.GetRequiredService<HttpSandboxRuntimeBridge>());
        builder.Services.TryAddSingleton<IBehaviorSandboxExecutor>(static sp => sp.GetRequiredService<HttpSandboxRuntimeBridge>());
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

    private static MeshOptions? ResolveAndApplyMeshIsolation(WebApplication app)
    {
        var meshSection = app.Configuration.GetSection(ModuleConfiguration.ModuleOptionsSection(MeshModule.ManifestName));
        var meshOptions = app.Services.GetService<MeshOptions>();
        if (meshSection["Enabled"] is null)
        {
            meshOptions = MeshOptions.ResolveDesktopAware(meshOptions, app.Configuration[IntoChatOSNames.TopologyKey]);
        }

        if (meshOptions is { Enabled: true })
        {
            _ = MeshHttpEndpoints.UseMeshPortIsolation(app, meshOptions.MeshPort, MeshHttpEndpoints.DefaultPrefix, requireDedicatedMeshPort: true);
        }

        return meshOptions;
    }

    private static void MapOrleansDashboard(WebApplication app)
    {
#if !INTOCHAT_OS_AOT
        if (!app.Services.GetRequiredService<RuntimeHostOptions>().EnableOrleansDashboard) { return; }
        _ = global::Orleans.Dashboard.ServiceCollectionExtensions.MapOrleansDashboard(app, routePrefix: "/orleans")
            .AddEndpointFilter(static (context, next) =>
                context.HttpContext.RequestServices.GetService<IntoChat.Access.ICallerAmbient>()?.Current is not null
                    ? next(context)
                    : ValueTask.FromResult<object?>(Results.Unauthorized()));
#else
        _ = app;
#endif
    }

    private static void MapCoreEndpoints(WebApplication app, MeshOptions? meshOptions)
    {
        _ = app.MapRuntimeProbes();
        _ = app.MapDownloadHub();
        RuntimeShutdownEndpoints.Map(app);
        SandboxEdgeEndpoints.Map(app);
        MarketplaceSkillEndpoints.Map(app);
        if (meshOptions is { Enabled: true })
        {
            var meshClock = app.Services.GetService<TimeProvider>();
            _ = MeshHttpEndpoints.MapBrainMesh(app, MeshHttpEndpoints.DefaultPrefix, meshClock, meshOptions.MaxShardBytes);
            _ = MeshOwnerEdgeEndpoints.MapOwnerEdge(app, MeshHttpEndpoints.DefaultPrefix, meshClock);
            _ = MeshOwnerEdgeMiddleware.MapBlindRelayWebSocket(app, MeshHttpEndpoints.DefaultPrefix);
            LanMeshEndpoints.MapEndpoints(app);
            MeshSkillEndpoints.Map(app, meshClock, meshOptions.MaxShardBytes);
        }
    }
}
