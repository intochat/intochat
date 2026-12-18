using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Kernel.Composition;
using IntoChat.OS.Kernel.Composition.Kernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orleans.Configuration;
using Orleans.Hosting;
using Orleans.Serialization;
using TopologyHosting = DigitalBrain.Runtime.Orleans.TopologyHosting;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Host.Modules;
using IntoChat.OS.Host.Client;
using IntoChat.OS.Kernel.Platform;
using IntoChat.OS.Modules.Identity;
using IntoChat.OS.Modules.Identity.Hosting;
using IntoChat.OS.Modules.Identity.Accounts;

namespace IntoChat.OS.Kernel.AspireServer;

public static partial class ServerHostingExtensions
{
    // An optional JSON file of additional configuration the server loads last (the secrets-file
    // pattern): deployment credentials, test seeds, any setting that must not travel as plain env.
    public const string ConfigurationFileKey = "IntoChatOS:ConfigurationFile";
    public const string ConfigurationFileEnvironmentVariable = "IntoChatOS__ConfigurationFile";

    public static IHostApplicationBuilder AddIntoChatOSServer(this IHostApplicationBuilder builder, Action<IntoChatOSServerBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var startupTimings = new StartupPhaseTimings();
        builder.Services.AddSingleton(startupTimings);
        builder.Services.AddHostedService<StartupPhaseTimingsHostedService>();
        // Every IntoChat.OS server carries the process defaults; hosts cannot forget them.
        builder.AddServiceDefaults();
        DigitalBrain.Invocation.RuntimeProtocol.Register(IntoChat.OS.Kernel.Mcp.KernelMcpJsonContext.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(DigitalBrain.Capabilities.Mesh.MeshJsonContext.Default);
        builder.Services.ConfigureHttpJsonOptions(static options =>
        {
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, IntoChat.OS.Kernel.Mcp.KernelMcpJsonContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Insert(1, IntoChat.OS.Sandbox.Wire.SandboxWireJsonContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Insert(2, IntoChat.OS.Kernel.Sandbox.SandboxEdgeJsonContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Insert(3, DigitalBrain.Capabilities.Mesh.MeshJsonContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Add(DigitalBrain.Invocation.RuntimeProtocol.Json.TypeInfoResolver!);
        });
        // The stop holds the drain (DrainDelay, then the web server's bounded stop), then Orleans deactivates every
        // grain (GrainCollectionOptions.DeactivationTimeout) before it writes Dead: the host waits for all of it.
        builder.Services.AddOptions<HostOptions>().Configure<IOptions<GrainCollectionOptions>, IConfiguration>(
            static (options, grains, configuration) => options.ShutdownTimeout = ShutdownTimeout(configuration.GetValue<TimeSpan?>(HealthProbes.DrainDelayKey), grains.Value.DeactivationTimeout));

        if (builder.Configuration[ConfigurationFileKey] is { Length: > 0 } configurationFile)
        { builder.Configuration.AddJsonFile(configurationFile, optional: false, reloadOnChange: false); }

        ArgumentNullException.ThrowIfNull(configure);
        var definition = new IntoChatOSServerBuilder();
        configure(definition);
        definition.ApplyServiceActions(builder.Services);
        builder.Services.AddSingleton(definition);
        var (modules, statuses) = definition.SelectModules(builder.Configuration);
        // BrainHosting reads the statuses into ModuleInventory; /health shows the unlicensed ones as Degraded.
        builder.Services.AddSingleton<IReadOnlyList<ModuleStatus>>(statuses);
        foreach (var status in statuses.Where(status => status.State == ModuleState.Unlicensed))
        {
            // Untagged: /health reports it, /ready (live and drain checks only) never does.
            builder.Services.AddHealthChecks().AddCheck("module-" + status.Module, () => HealthCheckResult.Degraded(status.Reason));
        }
        builder.Services.AddHostedService<ModuleStatusLogger>();
        // IntoChatOS:Topology is the one setting that picks clustering, grain stores, streams, reminders and secrets (TOPO-01):
        // the digitalbrain topology is selected and validated before the silo exists, and a partial or unknown setting stops
        // the host naming every issue. The cluster store is the runtime BrainLog over the DigitalBrain modules' assemblies
        // (06-02, R4-09); their manifests pass through UseModuleTopology, which refuses a Need the topology does not bind.
        // os never calls AddDigitalBrainRuntime itself: ConfigureTopologySilo does.
        // A Framework module that brings plain neurons names its DigitalBrain module (Module.Neurons, 06-03); it is hosted when
        // the Framework module is selected.
        // The Authority's plain neurons (the connection index and requests, 06-08) are hosted on every silo, as its grains are.
        IReadOnlyList<Type> neuronModules = [.. definition.NeuronModules.Concat(modules.Select(static module => module.Neurons).OfType<Type>())
            .Append(typeof(IntoChat.OS.Modules.Identity.AuthorityPlainNeurons))
            .Append(typeof(DigitalBrain.Identity.Local.Vault.LocalVaultModule))
            .Append(typeof(DigitalBrain.Identity.Local.Directory.LocalDirectoryModule))
            // The brain graph projection (brain-graph-plan Phase 1) is hosted on every silo; it reads the kernel observer and nothing else.
            .Append(typeof(DigitalBrain.Graph.GraphModule)).Distinct()];
        // A connection key addresses only a connector a hosted connection neuron serves (06-08).
        builder.Services.AddSingleton(new DigitalBrain.Capabilities.Connections.ConnectionNeuronTypes(neuronModules));
        // Its [Signal] records may live in its Contracts assembly (Flutter, 06-04): the journal registers both. The kernel's own
        // signals (the brain neuron's Created, Activated and instance announcements, 06-08) live in IntoChat.OS, and every
        // connector's connection signals (ConnectionConnected and the rest, 06-08) in IntoChat.OS.Connections.
        var signalAssemblies = neuronModules.Select(static module => module.Assembly)
            .Concat(modules.Select(static module => module.Type.Assembly))
            .Concat(modules.Select(static module => module.Contracts).OfType<System.Reflection.Assembly>())
            .Append(typeof(DigitalBrain.Signal).Assembly)
            .Append(typeof(IBrain).Assembly)
            .Append(typeof(DigitalBrain.Capabilities.Connections.IConnection).Assembly)
            // The Authority's connection requests publish ConnectionsChanged and ConnectionRequested (06-08).
            .Append(typeof(DigitalBrain.Capabilities.Connections.Requests.IConnectionRequests).Assembly)
            .Distinct()
            .ToArray();
        builder.Services.TryAddSingleton<IBrainKeyCustody>(static services => new OsBrainKeyCustody(services.GetRequiredService<DigitalBrain.Identity.Local.Custody.IMasterKeyCustody>()));
        DigitalBrain.Capabilities.Http.Egress.AddEgressClient(builder.Services, IntoChat.OS.Modules.Apps.ArtCraftWasmBundleManager.EgressClientName, DigitalBrain.Capabilities.Http.EgressPolicy.Public);
        builder.Services.TryAddSingleton<IntoChat.OS.Modules.Apps.IArtCraftWebBundleStore, RemoteArtCraftWebBundleStore>();
        builder.UseClusterStore(new BrainStorageRegistration(signalAssemblies));
        // Capabilities (05-07): the registry accepts the os storage binding before ConfigureTopologySilo validates every module's
        // Provides, and the kernel lists and binds connections for the runtime broker.
        IntoChat.OS.Kernel.Composition.Capabilities.KernelCapabilities.AddKernelCapabilities(builder);
        TopologyHosting.UseRuntimeOptions(builder, OsRuntimeOptions.Value);
        TopologyHosting.UseModuleTopology(builder, neuronModules, [],
            [.. modules.SelectMany(static module => module.TopologyProfiles)]);
        builder.UseOrleans(silo =>
        {
            IntoChat.OS.Host.Custody.HostCustodyHosting.AddHostMasterKeyCustody(silo.Services, silo.Configuration);
            // Bind durable Sovereign SQLite WAL journal storage (or Amnesic RAM journal storage) BEFORE ConfigureTopologySilo
            // runs BrainStorageHosting so [DurableNeuron] never falls back to data-losing VolatileJournalStorage.
            IntoChat.OS.Kernel.Composition.Kernel.SovereignStorageHosting.PreConfigureSiloJournaling(silo);
            // The topology first; it runs the host-bound cluster store (BrainLog) last, then the legacy store and journal of
            // the unmigrated Framework neurons compose over the same logs, then the modules.
            TopologyHosting.ConfigureTopologySilo(silo);
            silo.Services.TryAddSingleton<IntoChat.OS.Kernel.Platform.BrainTelemetry.BrainActivityHub>();
            silo.Services.Replace(ServiceDescriptor.Singleton<DigitalBrain.Kernel.IBrainActivityTap>(
                static sp => sp.GetRequiredService<IntoChat.OS.Kernel.Platform.BrainTelemetry.BrainActivityHub>()));
            silo.Services.TryAddSingleton<IntoChat.OS.Kernel.Platform.BrainTelemetry.WholeBrainGraphService>();
            silo.Services.AddSerializer(serializer => serializer.AddAssembly(typeof(ServerHostingExtensions).Assembly));
            silo.AddStartupTask((provider, cancellationToken) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                IntoChat.OS.Kernel.Platform.BrainStoreCustody.Validate(provider);
                startupTimings.MarkCustodyValidated();
                return Task.CompletedTask;
            });
            // os grain state keeps the Orleans binary format it had in memory and on blob storage (persisted-format rule):
            // the topology's file and blob stores use the silo serializer, so it is this one, not the JSON default.
            silo.Services.AddSingleton<Orleans.Storage.IGrainStorageSerializer>(static services =>
                new Orleans.Storage.OrleansGrainStorageSerializer(services.GetRequiredService<Orleans.Serialization.Serializer>()));
            // Single-silo hosts run in ACA/cloud where rollouts and crash-restarts must converge fast instead of waiting on
            // Orleans's multi-node defaults (30s * 3 = 90s IAmAlive miss window, 60s table refresh, 5m join timeout,
            // 1h cleanup / 7d defunct retention). Startup connectivity validation stays on; tune membership liveness and
            // defunct-row cleanup for all environments, with an even faster defunct sweep in Development where Aspire restarts
            // constantly (R105).
            var isDevelopment = builder.Environment.IsDevelopment();
            var replicaCount = ResolveConfiguredReplicaCount(builder.Configuration);
            var isLocalhostSingleSilo = replicaCount == 1
                && (IntoChat.OS.Host.Configuration.IntoChatOSNames.IsSovereignTopology(builder.Configuration[IntoChat.OS.Host.Configuration.IntoChatOSNames.TopologyKey])
                    || string.Equals(builder.Configuration[IntoChat.OS.Host.Configuration.IntoChatOSNames.TopologyKey], IntoChat.OS.Host.Configuration.IntoChatOSNames.TopologyLocal, StringComparison.OrdinalIgnoreCase));
            silo.Configure<ClusterMembershipOptions>(membership => ConfigureSingleSiloMembership(membership, isDevelopment, isLocalhostSingleSilo));
            if (isLocalhostSingleSilo)
            {
                silo.Configure<SiloMessagingOptions>(static msg =>
                {
                    if (msg.ResponseTimeout < TimeSpan.FromMinutes(2))
                    {
                        msg.ResponseTimeout = TimeSpan.FromMinutes(2);
                    }
                });
                silo.Configure<ClientMessagingOptions>(static msg =>
                {
                    if (msg.ResponseTimeout < TimeSpan.FromMinutes(2))
                    {
                        msg.ResponseTimeout = TimeSpan.FromMinutes(2);
                    }
                });
            }
            silo.Services.AddIntoChatOSClient();
            // Orleans hosting already registers one activity-propagation filter pair. An explicit
            // `silo.AddActivityPropagation()` here registered a second pair and doubled every grain
            // call to 4 spans (measured); it was removed so exactly one registration remains.
#if !INTOCHAT_OS_AOT
            if (definition.Dashboard) { Orleans.Dashboard.ServiceCollectionExtensions.AddDashboard(silo); }
#endif
            silo.AddIntoChatOS(modules);
            // Pluggable secrets backend (Default, LocalFile, AzureKeyVault, Bitwarden) wired unconditionally
            // outside AzureModule so non-Azure backends and fail-closed startup validation run regardless of enabled modules.
            IntoChat.OS.Modules.Infrastructure.Secrets.SecretsBackendHosting.AddSecretsBackend(silo.Services, silo.Configuration);
            IntoChat.OS.Modules.Infrastructure.Secrets.SecretsBackendHosting.AddOnePasswordCredentialVault(silo.Services, silo.Configuration);
            IntoChat.OS.Modules.Infrastructure.Secrets.SecretsBackendHosting.AddVaultwardenCredentialVault(silo.Services, silo.Configuration);
            // Identity-backed brain membership, connector types, secret redaction and connection bindings (D-18).
            silo.AddIntoChatOSConnections();
            foreach (var module in modules)
            {
                module.ConfigureServices(silo.Services, silo.Configuration);
                module.Register(silo.Services);
            }
            OsModule.HostIndependents(silo.Services, silo.Configuration, neuronModules, modules);
            OrleansAotResponses.Register(silo.Services);
        });
        builder.Services.Configure<IntoChat.OS.Kernel.Sandbox.SandboxOptions>(
            builder.Configuration.GetSection(
                DigitalBrain.Modules.Configuration.ModuleConfiguration.ModuleOptionsSection(
                    IntoChat.OS.Kernel.Sandbox.SandboxOptions.SectionName)));
        builder.Services.AddHttpClient("SandboxWorker");
        // Where the kernel runs, for every egress client: a loopback callback reaches loopback only on a local kernel.
        IntoChat.OS.Host.ServiceDefaults.EgressHosting.AddOsEgressHost(builder.Services, builder.Configuration);
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<IntoChat.OS.Kernel.Auth.WebViewTickets>();
        builder.Services.AddSingleton<IntoChat.OS.Kernel.Sandbox.AppTokenService>();
        builder.Services.TryAddSingleton<IntoChat.OS.Host.Execution.IConfinedProcessRunner>(static sp =>
            IntoChat.OS.Host.Execution.ConfinedProcessRunners.ForCurrentPlatform(sp.GetService<ILoggerFactory>()));
        builder.Services.AddSingleton<IntoChat.OS.Kernel.Sandbox.HttpSandboxRuntimeBridge>();
        builder.Services.Replace(ServiceDescriptor.Singleton<IntoChat.OS.Modules.Apps.ISandboxRuntimeBridge>(
            static sp => sp.GetRequiredService<IntoChat.OS.Kernel.Sandbox.HttpSandboxRuntimeBridge>()));
        builder.Services.Replace(ServiceDescriptor.Singleton<IntoChat.OS.Sandbox.Wire.IRoslynSandboxBridge>(
            static sp => sp.GetRequiredService<IntoChat.OS.Kernel.Sandbox.HttpSandboxRuntimeBridge>()));
        builder.Services.TryAddSingleton<IntoChat.OS.Modules.Devices.ILocalSandboxExecutor>(
            static sp => sp.GetRequiredService<IntoChat.OS.Kernel.Sandbox.HttpSandboxRuntimeBridge>());
        builder.Services.TryAddSingleton<IntoChat.OS.Modules.Apps.Scripts.IBehaviorSandboxExecutor>(
            static sp => sp.GetRequiredService<IntoChat.OS.Kernel.Sandbox.HttpSandboxRuntimeBridge>());
        builder.Services.AddBuiltIn<IntoChat.OS.Modules.Apps.IWorkspaceSandbox, IntoChat.OS.Kernel.Sandbox.PairedPcWorkspaceAdapter>();

        // Unified 3-Tier Sovereign Compute Waterfall wrapping RelayDeviceChatRoute ("New in, old out": single IDeviceChatRoute authority).
        builder.Services.Replace(ServiceDescriptor.Singleton<IntoChat.OS.Modules.Devices.IDeviceChatRoute>(static sp =>
            new IntoChat.ComputeFabric.Domain.ComputeWaterfallRouter(
                tier0LocalGpu: sp.GetService<IntoChat.ComputeFabric.Domain.Backends.JailedLocalGpuBackend>(),
                tier1PersonalPair: sp.GetService<IntoChat.ComputeFabric.Domain.Backends.NvidiaPairClusterBackend>(),
                tier1SovereignMesh: null,
                tier2CloudRelayRoute: sp.GetService<IntoChat.OS.Modules.Devices.Link.RelayDeviceChatRoute>())));
        builder.Services.AddProblemDetails();
        builder.Services.AddResponseCompression(static options =>
        {
            options.EnableForHttps = true;
            options.Providers.Add<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProvider>();
            options.Providers.Add<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProvider>();
            options.MimeTypes = CompressedMimeTypes;
        });
        builder.Services.Configure<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProviderOptions>(static o => o.Level = System.IO.Compression.CompressionLevel.Fastest);
        builder.Services.Configure<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProviderOptions>(static o => o.Level = System.IO.Compression.CompressionLevel.Fastest);
        // Storage, clustering and reminders are the topology's; the platform composes over whatever it registered.
        builder.AddIntoChatOSPlatform();
        // The silo's own platform pieces (store custody, diagnostics, the gRPC edge) right after identity's.
        builder.UseOrleans(static silo => silo.AddKernelPlatform());
        startupTimings.MarkConfigurationCompleted();
        return builder;
    }

    public static WebApplication MapIntoChatOSServer(this WebApplication app, Action<WebApplication>? beforeAccountSession = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (!((IApplicationBuilder)app).Properties.TryAdd("IntoChat.OS.Mapped", true)) { throw new InvalidOperationException("MapIntoChatOSServer runs once per application."); }

        // CRITICAL ISOLATION INVARIANT (#908): UseMeshPortIsolation MUST execute FIRST before SandboxEdge, Day0EphemeralBootstrap,
        // static files, or auth so a peer hitting :7443 on any non-/mesh/v1/* path receives 404 immediately!
        var meshSection = app.Configuration.GetSection(DigitalBrain.Modules.Configuration.ModuleConfiguration.ModuleOptionsSection(IntoChat.Mesh.MeshModule.ManifestName));
        var meshOptions = app.Services.GetService<IntoChat.Mesh.MeshOptions>();
        if (meshSection["Enabled"] is null)
        {
            meshOptions = IntoChat.Mesh.MeshOptions.ResolveDesktopAware(
                meshOptions,
                app.Configuration[IntoChat.OS.Host.Configuration.IntoChatOSNames.TopologyKey]);
        }

        if (meshOptions is { Enabled: true })
        {
            DigitalBrain.Runtime.Http.Mesh.MeshHttpEndpoints.UseMeshPortIsolation(
                app,
                meshOptions.MeshPort,
                DigitalBrain.Runtime.Http.Mesh.MeshHttpEndpoints.DefaultPrefix,
                requireDedicatedMeshPort: true);
        }

        IntoChat.OS.Kernel.Sandbox.SandboxEdgeUnixSocketHost.UseSandboxEdgeSocketRouteIsolation(app);
        app.UseDay0EphemeralBootstrap();
        UseStaticWebShell(app);
        app.UsePlatformHttp(beforeAccountSession: beforeAccountSession);
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15) });
        // The shell targets web and the front proxies HTTP/1.1: every gRPC route also answers gRPC-Web.
        app.UseGrpcWeb(new GrpcWebOptions { DefaultEnabled = true });
        // The RelateDB studio lives beside the Orleans dashboard and, unlike it, never on a cloud topology (RelateDashboard.MapsOn).
        if (app.Services.GetRequiredService<IntoChatOSServerBuilder>().Dashboard)
        {
#if !INTOCHAT_OS_AOT
            app.MapOrleansDashboard();
#endif
            app.MapRelateDashboard();
        }
        // /health, /ready and /alive (ServiceDefaults.HealthProbes): deployments and the YARP front probe them.
        app.MapDefaultEndpoints();
        app.MapDownloadHub();
        IntoChat.OS.Kernel.RuntimeShutdownEndpoints.Map(app);
        IntoChat.OS.Kernel.Auth.WebViewTicketEndpoints.Map(app);
        IntoChat.OS.Kernel.Sandbox.SandboxEdgeEndpoints.Map(app);
        MarketplaceSkillEndpoints.Map(app);
        MarketplacePackageEndpoints.Map(app);
        if (meshOptions is { Enabled: true })
        {
            var meshClock = app.Services.GetService<TimeProvider>();
            DigitalBrain.Runtime.Http.Mesh.MeshHttpEndpoints.MapBrainMesh(
                app,
                DigitalBrain.Runtime.Http.Mesh.MeshHttpEndpoints.DefaultPrefix,
                meshClock,
                meshOptions.MaxShardBytes);
            IntoChat.Mesh.Presentation.MeshOwnerEdgeEndpoints.MapOwnerEdge(
                app,
                DigitalBrain.Runtime.Http.Mesh.MeshHttpEndpoints.DefaultPrefix,
                meshClock);
            MeshSkillEndpoints.Map(app, meshClock, meshOptions.MaxShardBytes);
        }
        app.MapIntoChatOSModules();
        app.MapIntoChatOSPlatform();
        app.MapKernelPlatform();
        return app;
    }

    public static readonly TimeSpan ShutdownMargin = TimeSpan.FromSeconds(10);

    private const string ArtCraftPath = "/artcraft";

    // Only static, secret-free payloads are compressed over HTTPS: compressing pages or API JSON that mix secrets with request
    // input would open a BREACH-style oracle.
    internal static readonly string[] CompressedMimeTypes =
        ["application/wasm", "text/javascript", "application/javascript", "text/css", "image/svg+xml", "font/ttf", "font/otf"];

    public static WebApplication UseStaticWebShell(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        // Brotli/gzip for the shell's own scripts, styles and wasm (AddIntoChatOSServer registers it); the ArtCraft studios send
        // pre-compressed sidecars instead.
        if (app.Services.GetService<Microsoft.AspNetCore.ResponseCompression.IResponseCompressionProvider>() is not null)
        {
            app.UseResponseCompression();
        }
        var webRoot = ResolveWebRoot(app.Environment, app.Logger);
        if (webRoot is null)
        {
            return app;
        }

        var fileProvider = new PhysicalFileProvider(webRoot);
        app.Lifetime.ApplicationStopped.Register(fileProvider.Dispose);

        var contentTypes = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
        contentTypes.Mappings[".wasm"] = "application/wasm";

        // /artcraft/* is never served raw: ArtCraftWebEndpoints serves every studio page (with its base href and VFS bridge) and
        // asset (with its MIME type, cache policy and sidecars), and a missing asset there is a 404, not the page.
        app.UseWhen(static context => !context.Request.Path.StartsWithSegments(ArtCraftPath), shell =>
        {
            shell.Use(static (ctx, next) =>
            {
                if ((HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method))
                    && ctx.Request.Path.Value is { } p
                    && p.StartsWith("/join/", StringComparison.OrdinalIgnoreCase)
                    && p["/join/".Length..].Trim('/') is { Length: >= 3 and <= 200 } code
                    && !code.Contains('/', StringComparison.Ordinal))
                {
                    ctx.Request.Path = "/index.html";
                }
                return next(ctx);
            });
            shell.UseDefaultFiles(new DefaultFilesOptions
            {
                FileProvider = fileProvider,
            });
            shell.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = fileProvider,
                ContentTypeProvider = contentTypes,
                ServeUnknownFileTypes = true,
                DefaultContentType = "application/octet-stream",
                OnPrepareResponse = static ctx =>
                {
                    if (ctx.Context.Request.Path.Equals("/config.json", StringComparison.OrdinalIgnoreCase))
                    {
                        ctx.Context.Response.Headers.CacheControl = "no-store";
                    }
                },
            });
        });

        app.Use((context, next) =>
        {
            if ((HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
                && context.Request.Path.Equals("/config.json", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.Headers.CacheControl = "no-store";
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return Task.CompletedTask;
            }

            return next(context);
        });

        // Files win before routing, as nginx served them: WebApplication otherwise matches endpoints first, and the static
        // middleware skips any request an endpoint claimed (/{handle}/{collection}/{key} claims every three-segment path).
        app.UseRouting();
        return app;
    }

    private static string? ResolveWebRoot(IWebHostEnvironment environment, ILogger logger)
    {
        if (!string.IsNullOrWhiteSpace(environment.WebRootPath) && Directory.Exists(environment.WebRootPath))
        {
            return Path.GetFullPath(environment.WebRootPath);
        }

        if (!string.IsNullOrWhiteSpace(environment.ContentRootPath))
        {
            var contentWebRoot = Path.Combine(environment.ContentRootPath, "wwwroot");
            if (Directory.Exists(contentWebRoot))
            {
                return Path.GetFullPath(contentWebRoot);
            }
        }

        var baseWebRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        try
        {
            Directory.CreateDirectory(baseWebRoot);
            return Path.GetFullPath(baseWebRoot);
        }
        catch (Exception error)
        {
            LogWebRootCreateFailed(logger, error, baseWebRoot);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure creating fallback webroot directory '{WebRoot}'.")]
    private static partial void LogWebRootCreateFailed(ILogger logger, Exception error, string webRoot);

    public static TimeSpan ShutdownTimeout(TimeSpan? drainDelay, TimeSpan deactivationTimeout)
        => (drainDelay is { } delay && delay > TimeSpan.Zero ? delay + HealthProbes.ServerStop : TimeSpan.Zero) + deactivationTimeout + ShutdownMargin;

    public static int ResolveConfiguredReplicaCount(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (int.TryParse(configuration["IntoChatOS:Kernel:ReplicaCount"], out var explicitCount) && explicitCount > 0)
        {
            return explicitCount;
        }

        var csvReplicas = configuration["IntoChatOS:Kernel:Replicas"] ?? configuration["INTOCHAT_OS_REPLICAS"];
        if (!string.IsNullOrWhiteSpace(csvReplicas))
        {
            if (int.TryParse(csvReplicas.Trim(), out var parsedCount) && parsedCount > 0)
            {
                return parsedCount;
            }

            var count = csvReplicas
                .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();
            if (count > 0)
            {
                return count;
            }
        }

        return 1;
    }

    public static void ConfigureSingleSiloMembership(ClusterMembershipOptions membership, bool isDevelopment, bool isLocalhostSingleSilo = false)
    {
        ArgumentNullException.ThrowIfNull(membership);
        membership.IAmAliveTablePublishTimeout = TimeSpan.FromSeconds(10);
        membership.NumMissedTableIAmAliveLimit = 2;
        membership.TableRefreshTimeout = isLocalhostSingleSilo ? TimeSpan.FromSeconds(5) : TimeSpan.FromSeconds(15);
        membership.MaxJoinAttemptTime = isLocalhostSingleSilo ? TimeSpan.FromSeconds(5) : TimeSpan.FromMinutes(2);
        if (isLocalhostSingleSilo)
        {
            membership.ProbeTimeout = TimeSpan.FromMilliseconds(250);
            membership.NumVotesForDeathDeclaration = 1;
        }

        membership.DefunctSiloCleanupPeriod = isDevelopment ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(5);
        membership.DefunctSiloExpiration = isDevelopment ? TimeSpan.FromMinutes(5) : TimeSpan.FromHours(1);
    }

    private sealed class ModuleStatusLogger(IReadOnlyList<ModuleStatus> statuses, ILoggerFactory loggers) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            var logger = loggers.CreateLogger("IntoChat.OS.Modules");
            foreach (var status in statuses.Where(status => status.State == ModuleState.Unlicensed))
            { logger.LogWarning("Module {Module} is not running: {Reason}", status.Module, status.Reason); }
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
