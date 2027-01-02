using System.IO.Compression;
using DigitalBrain.Runtime.Orleans.Hosting;
using Microsoft.Software.Orleans.Kernel;
using IntoChat.Sdk.Storage.Cas;
using IntoChat.Capabilities.Connections;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.Orleans.Serialization;
using IntoChat.Identity.Hosting;
using IntoChat.Software.Mesh;
using IntoChat.Software.Mesh.Runtime.Mesh;
using IntoChat.Host.Client;
using IntoChat.Host.Configuration;
using IntoChat.Host.Custody;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Secrets;
using IntoChat.Host.Http;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Host.Http.Surface;
using IntoChat.Host.Kernel;
using IntoChat.Sdk.Orleans.Runtime;
using IntoChat.Host.Machine;
using IntoChat.Software.Mesh.Runtime.Mesh.Domain;
using IntoChat.Host.Modules;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Kernel;
using IntoChat.Kernel.Hosting;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox;
using IntoChat.Kernel.Composition.Capabilities;
using IntoChat.Kernel.Mcp;
using IntoChat.Kernel.Platform;
using IntoChat.Kernel.Sandbox;
using IntoChat.Sdk.AI.Ino;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.UI;
using IntoChat.Configuration;
using IntoChat.Devices;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Sdk.Cloud.Devices;
using IntoChat.Sdk.Cloud.Devices.Enrollment;
using IntoChat.Sdk.Cloud.Devices.Routing;
using IntoChat.Identity;
using IntoChat.Sdk.Identity;
using IntoChat.Identity.Accounts;
using Microsoft.Software.Orleans;
using Microsoft.Software.Orleans.Filters;
using Microsoft.Software.Orleans.Boot;
using IntoChat.Runtime.Relay;
using IntoChat.Sdk.Sandbox.Wire;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Orleans.Configuration;
using Orleans.Serialization;
using Orleans.Serialization.Serializers;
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
        RuntimeHostStorageConfiguration.LoadOptionalConfigurationFile(builder.Configuration);
        _ = builder.Services.AddSingleton(IntoChat.Sdk.Sandbox.Hosting.SovereignHome.Resolve(builder.Configuration));
        _ = builder.AddRuntimeDefaults();
        ConfigureJsonSerialization(builder);
        RuntimeHostStorageConfiguration.ConfigureShutdownTimeout(builder);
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
        MapCallsEndpoints(app);
        _ = app.MapGrpcService<NeuronsGrpcService>().WithMetadata(IntoChat.Sdk.Identity.GuestSurface.Door.Instance);
        return app;
    }

    public static TimeSpan ShutdownTimeout(TimeSpan? drainDelay, TimeSpan deactivationTimeout)
        => (drainDelay is { } delay && delay > TimeSpan.Zero ? delay : TimeSpan.Zero) + deactivationTimeout + ShutdownMargin;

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
        RuntimeProtocol.Register(IntoChat.Sdk.Storage.Mesh.MeshJsonContext.Default);
        RuntimeProtocol.Register(IntoChat.Sdk.AI.Models.AiContractsJson.Default);
        RuntimeProtocol.Register(IntoChat.Updates.AppUpdateJsonContext.Default);
        _ = builder.Services.ConfigureHttpJsonOptions(static options =>
        {
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, KernelMcpJsonContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Insert(1, SandboxWireJsonContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Insert(2, SandboxEdgeJsonContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Insert(3, IntoChat.Sdk.Storage.Mesh.MeshJsonContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Insert(4, IntoChat.Sdk.AI.Models.AiContractsJson.Default);
            options.SerializerOptions.TypeInfoResolverChain.Insert(5, IntoChat.Updates.AppUpdateJsonContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Add(RuntimeProtocol.Json.TypeInfoResolver!);
        });
    }

    private static void ConfigureClusterAndCapabilities(IHostApplicationBuilder builder, IntoChat.Software.SoftwareDescriptor[] modules)
    {
        var inventory = new ModuleInventory(modules);
        _ = builder.Services.AddSingleton(inventory);
        _ = builder.Services.AddSingleton<IContractAssemblySource>(inventory);
        _ = builder.Services.AddSingleton<IntoChat.Sdk.Sandbox.Hosting.IModuleAssemblyInventory>(inventory);
        _ = builder.Services.AddSingleton<CompiledTypes>();
        _ = builder.Services.AddSingleton<ICompiledTypes>(static sp => sp.GetRequiredService<CompiledTypes>());
        IntoChat.Sdk.Sandbox.PeSurfaceVerifierPort.Verifier = static pe => IntoChat.Sdk.Sandbox.PeAssemblyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(pe);
        _ = builder.Services.AddSingleton(new ConnectionNeuronTypes(modules));
        IntoChat.Sdk.Connectors.Http.Egress.AddEgressClient(
            builder.Services,
            IntoChat.Provisioning.Software.LocalSoftwareWebBundleHost.EgressClientName,
            IntoChat.Sdk.Connectors.Http.EgressPolicy.Public);
        builder.Services.TryAddSingleton<IntoChat.Sdk.Sandbox.Hosting.ISoftwareRegistry, IntoChat.Provisioning.Software.SoftwareRegistry>();
        builder.Services.TryAddSingleton<IntoChat.Software.ISoftwareWebBundleHost, IntoChat.Provisioning.Software.LocalSoftwareWebBundleHost>();
        builder.Services.AddKernelSandboxBridge();
        _ = builder.AddKernelCapabilities();
    }

    private static void ConfigureSiloServices(
        ISiloBuilder silo,
        IHostApplicationBuilder builder,
        RuntimeHostOptions options,
        IntoChat.Software.SoftwareDescriptor[] modules)
    {
        CustodyHosting.AddIntoChatCustody(silo.Services, silo.Configuration);
        silo.Services.TryAddSingleton<IPayloadEnvelopeSealer>(static sp => sp.GetRequiredService<IMasterKeyCustody>());
        IntoChat.Host.Runtime.HostCapabilityHosting.AddHostCapabilitiesAndCallerPropagation(silo.Services);
        silo.Services.TryAddSingleton<IHostBrainOpener, IntoChat.Orleans.OrleansHostBrainOpener>();
        _ = silo.UseDigitalBrainOrleans();
        _ = silo.AddBroadcastChannel(IntoChat.Sdk.AI.IModelTransfer.BroadcastChannelName);
        _ = silo.AddIntoChatOrleansHost();
        _ = silo.Services.AddSerializer(static serializer => _ = serializer.AddAssembly(typeof(RuntimeHostExtensions).Assembly));
        _ = silo.AddStartupTask((provider, ct) =>
        {
            ct.ThrowIfCancellationRequested();
            BrainStoreCustody.Validate(provider);
            return Task.CompletedTask;
        });
        _ = silo.Services.AddSingleton<IGrainStorageSerializer>(static sp =>
            new HybridOrleansGrainStorageSerializer(
                sp.GetRequiredService<Serializer>(),
                sp.GetRequiredService<ICodecProvider>()));
        RuntimeHostStorageConfiguration.ConfigureSingleSiloTimeouts(silo, builder);
        _ = silo.Services.AddIntoChatOSClient();
#if !INTOCHAT_OS_AOT
        if (options.EnableOrleansDashboard)
        {
            Microsoft.Software.Orleans.OrleansSoftware.AddDashboardServices(silo);
        }
#endif
        silo.Services.AddMachineId();
        silo.Services.TryAddSingleton<IConsentedFolderRootProvider, IntoChat.Host.Execution.HostAccessRootProvider>();
        silo.Services.TryAddSingleton<IntoChat.Sdk.Storage.Confinement.ILocalFolderLeaseBroker, IntoChat.Host.Execution.HostAccessFolderLeaseBroker>();
        foreach (var module in modules)
        {
            module.ConfigureServices(silo.Services, silo.Configuration);
        }

        RuntimeHostStorageConfiguration.ConfigureOrleansStorageProvider(silo, builder.Configuration);
        // Native AOT cannot build the codecs Orleans closes over value types. The compiler keeps the ones these two name.
        if (!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)
        {
            IntoChat.Generated.OrleansAotClosures.AddServices(silo.Services);
            _ = IntoChat.Generated.OrleansAotClosures.Implementations();
        }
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
            .PostConfigure<IntoChat.Sdk.Sandbox.Hosting.SovereignHome>(static (options, home) =>
            {
                if (home.IsInMemory || string.IsNullOrWhiteSpace(options.Directory)) { options.Directory = Path.Combine(home.RootPath, "state"); }
            });
        builder.Services.TryAddSingleton<IMasterKeyCustody>(provider => new ConfiguredMasterKeyCustody(
            System.Text.Encoding.UTF8.GetBytes(provider.GetRequiredService<IOptions<MasterKeyOptions>>().Value.MasterKey)));
        _ = builder.Services.AddGrpc(static options => options.Interceptors.Add<BrainCallInterceptor>());
        builder.Services.TryAddSingleton<INeuronContractSearch>(NeuronTypeSearch.Create);
        builder.Services.TryAddSingleton<IFastCdcInformationStore>(static sp => new FileSystemFastCdcInformationStore(
            Path.Combine(sp.GetRequiredService<IOptions<OsBrainStoreOptions>>().Value.Directory, "cas"),
            sp.GetRequiredService<TimeProvider>()));
        builder.Services.TryAddSingleton<IntoChat.Sdk.Storage.Mesh.IMeshShardStore>(static sp => new IntoChat.Capabilities.Mesh.FileSystemMeshShardStore(
            Path.Combine(sp.GetRequiredService<IOptions<OsBrainStoreOptions>>().Value.Directory, "mesh")));
        builder.Services.TryAddSingleton<IntoChat.Host.Http.Surface.NeuronSurface>();
        builder.Services.TryAddSingleton<IntoChat.Sdk.Tools.ISoftwareContractDispatcher, IntoChat.Host.Http.Surface.NeuronSurfaceContractDispatcher>();
        _ = builder.Services.AddKernelBrainRelayTransport();
        _ = builder.Services.AddAppUpdater();
        _ = builder.Services.AddHealthChecks().AddCheck<OrleansSiloHealthCheck>("orleans-silo");
    }

    private static void MapOrleansDashboard(WebApplication app)
    {
#if !INTOCHAT_OS_AOT
        if (!app.Services.GetRequiredService<RuntimeHostOptions>().EnableOrleansDashboard) { return; }
        Microsoft.Software.Orleans.OrleansSoftware.MapDashboard(app, routePrefix: "/orleans");
        RelateDb.Software.Relate.RelateSoftware.MapStudio(app, routePrefix: "/relate");
#else
        _ = app;
#endif
    }

    private static void MapCoreEndpoints(WebApplication app)
    {
        _ = app.MapRuntimeProbes();
        _ = app.MapDownloadHub();
        RuntimeShutdownEndpoints.Map(app);
        app.MapAppUpdaterEndpoints();
        SandboxEdgeEndpoints.Map(app);
        GiScorecardEndpoints.Map(app);
        _ = IntoChat.Host.Mesh.MeshHttpEndpoints.MapBrainMesh(app, "/mesh/v1", app.Services.GetService<TimeProvider>());
    }

    private static void MapCallsEndpoints(WebApplication app)
    {
        var callsGroup = app.MapGroup(string.Empty);
        callsGroup.AddEndpointFilter(static async (context, next) =>
        {
            var http = context.HttpContext;
            if (http.RequestServices.GetService<IntoChat.Sdk.Identity.Access.ICallerAmbient>()?.Current is not null)
            {
                return await next(context).ConfigureAwait(false);
            }

            var session = IntoChat.Identity.Edge.CallerSession.Current(http);
            var authOptions = http.RequestServices.GetRequiredService<IOptions<IntoChat.Identity.Accounts.AuthOptions>>().Value;
            var caller = session?.Caller ?? IntoChat.Identity.Accounts.AccountSession.ResolveCaller(http, authOptions);
            if (caller is null)
            {
                return await next(context).ConfigureAwait(false);
            }

            var edge = http.RequestServices.GetRequiredService<IntoChat.Sdk.Identity.Access.CallerAuthority>();
            using (edge.Enter(caller))
            {
                return await next(context).ConfigureAwait(false);
            }
        });
        IntoChat.Software.Calls.CallsSoftware.MapEndpoints(callsGroup);
    }
}
