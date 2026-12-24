using System.IO.Compression;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.BrainHost.Kernel;
using IntoChat.Capabilities.Connections;
using IntoChat.Host.Client;
using IntoChat.Host.Configuration;
using IntoChat.Host.Custody;
using IntoChat.Host.Http;
using IntoChat.Host.Machine;
using IntoChat.Host.Mesh;
using IntoChat.Invocation;
using IntoChat.Kernel;
using IntoChat.Kernel.Composition.Capabilities;
using IntoChat.Kernel.Mcp;
using IntoChat.Kernel.Platform;
using IntoChat.Kernel.Sandbox;
using IntoChat.Modules;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Apps.Scripts;
using IntoChat.Modules.Configuration;
using IntoChat.Modules.Devices;
using IntoChat.Modules.Identity;
using IntoChat.Modules.Identity.Accounts;
using IntoChat.Modules.Identity.Hosting;
using IntoChat.OrleansHost;
using IntoChat.Runtime.Orleans;
using IntoChat.Runtime.Relay;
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
        IReadOnlyList<IntoChat.Software.SoftwareDescriptor> modules,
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

        SandboxEdgeUnixSocketHost.UseSandboxEdgeSocketRouteIsolation(app);

        _ = app.UseStaticWebShell();
        app.UsePlatformHttp(beforeAccountSession: beforeAccountSession);
        _ = app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15) });
        _ = app.UseGrpcWeb(new GrpcWebOptions { DefaultEnabled = true });
        MapOrleansDashboard(app);
        MapCoreEndpoints(app);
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

    private static IntoChat.Software.SoftwareDescriptor[] SelectEnabledModules(IReadOnlyList<IntoChat.Software.SoftwareDescriptor> modules, IConfiguration configuration)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var active = new List<IntoChat.Software.SoftwareDescriptor>(modules.Count);
        foreach (var module in modules)
        {
            if (seen.Add(module.Id.FullName) && IntoChat.Software.SoftwareConfiguration.IsEnabled(configuration, module.Id))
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

    private static void ConfigureClusterAndCapabilities(IHostApplicationBuilder builder, IntoChat.Software.SoftwareDescriptor[] modules)
    {
        _ = builder.Services.AddSingleton(new ConnectionNeuronTypes(modules));
        IntoChat.Capabilities.Http.Egress.AddEgressClient(
            builder.Services,
            IntoChat.Provisioning.Software.LocalSoftwareWebBundleHost.EgressClientName,
            IntoChat.Capabilities.Http.EgressPolicy.Public);
        builder.Services.TryAddSingleton<IntoChat.Provisioning.Software.ISoftwareRegistry, IntoChat.Provisioning.Software.SoftwareRegistry>();
        builder.Services.TryAddSingleton<IntoChat.Software.ISoftwareWebBundleHost, IntoChat.Provisioning.Software.LocalSoftwareWebBundleHost>();
        _ = builder.AddKernelCapabilities();
    }

    private static void ConfigureSiloServices(
        ISiloBuilder silo,
        IHostApplicationBuilder builder,
        RuntimeHostOptions options,
        IntoChat.Software.SoftwareDescriptor[] modules)
    {
        CustodyHosting.AddIntoChatCustody(silo.Services, silo.Configuration);
        _ = silo.UseDigitalBrainOrleans(configureRegistry: static registry =>
        {
            if (RuntimeProtocol.Json.TypeInfoResolver is { } resolver)
            {
                _ = registry.AddResolver(resolver);
            }
        });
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
            IntoChat.Orleans.OrleansSoftware.AddDashboardServices(silo);
        }
#endif
        silo.Services.AddMachineId();
        silo.Services.TryAddSingleton<IntoChat.State.IBrainStateStore, InMemoryBrainStateStore>();
        silo.Services.TryAddSingleton<IConsentedFolderRootProvider, IntoChat.Host.Execution.HostAccessRootProvider>();
        foreach (var module in modules)
        {
            module.ConfigureServices(silo.Services, silo.Configuration);
        }

        ConfigureOrleansStorageProvider(silo, builder.Configuration);
    }

    private static void ConfigureOrleansStorageProvider(ISiloBuilder silo, IConfiguration configuration)
    {
        if (string.Equals(configuration["IntoChatOS:Storage:UseInMemory"], "true", StringComparison.OrdinalIgnoreCase))
        {
            new IntoChat.Orleans.InMemoryOrleansStorageProvider().Configure(silo, configuration);
            _ = silo.Services.Replace(ServiceDescriptor.Singleton<IntoChat.State.IBrainStateStore, InMemoryBrainStateStore>());
            return;
        }

        var providers = new List<IntoChat.Orleans.IOrleansStorageProvider>();
        foreach (var descriptor in silo.Services)
        {
            if (descriptor.ServiceType != typeof(IntoChat.Orleans.IOrleansStorageProvider))
            {
                continue;
            }

            if (descriptor.ImplementationInstance is IntoChat.Orleans.IOrleansStorageProvider instance)
            {
                providers.Add(instance);
            }
            else if (descriptor.ImplementationType == typeof(IntoChat.Postgres.PostgresOrleansStorageProvider))
            {
                providers.Add(new IntoChat.Postgres.PostgresOrleansStorageProvider());
            }
            else if (descriptor.ImplementationType == typeof(IntoChat.Orleans.InMemoryOrleansStorageProvider))
            {
                providers.Add(new IntoChat.Orleans.InMemoryOrleansStorageProvider());
            }
        }

        var selected = providers
            .OrderByDescending(static p => p.Priority)
            .FirstOrDefault(p => p.CanConfigure(configuration))
            ?? new IntoChat.Orleans.InMemoryOrleansStorageProvider();

        selected.Configure(silo, configuration);
    }

    private static void ConfigureSingleSiloTimeouts(ISiloBuilder silo, IHostApplicationBuilder builder)
    {
        if (string.Equals(builder.Configuration["IntoChatOS:Storage:UseInMemory"], "true", StringComparison.OrdinalIgnoreCase))
        {
            _ = silo.UseLocalhostClustering();
        }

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
            builder.Configuration.GetSection(IntoChat.Software.SoftwareConfiguration.Section("intochat", SandboxOptions.SectionName)));
        _ = builder.Services.AddHttpClient("SandboxWorker");
        EgressHosting.AddOsEgressHost(builder.Services, builder.Configuration);
        builder.Services.TryAddSingleton(TimeProvider.System);
        _ = builder.Services.AddSingleton<AppTokenService>();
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
        _ = builder.Services.AddGrpc(static options => options.Interceptors.Add<BrainCallInterceptor>());
        builder.Services.TryAddSingleton<IntoChat.Host.Http.Surface.NeuronSurface>();
        _ = builder.Services.AddKernelBrainRelayTransport();
        _ = builder.Services.AddHealthChecks().AddCheck<OrleansSiloHealthCheck>("orleans-silo");
    }

    private static void MapOrleansDashboard(WebApplication app)
    {
#if !INTOCHAT_OS_AOT
        if (!app.Services.GetRequiredService<RuntimeHostOptions>().EnableOrleansDashboard) { return; }
        IntoChat.Orleans.OrleansSoftware.MapDashboard(app, routePrefix: "/orleans");
#else
        _ = app;
#endif
    }

    private static void MapCoreEndpoints(WebApplication app)
    {
        _ = app.MapRuntimeProbes();
        _ = app.MapDownloadHub();
        RuntimeShutdownEndpoints.Map(app);
        SandboxEdgeEndpoints.Map(app);
    }
}
