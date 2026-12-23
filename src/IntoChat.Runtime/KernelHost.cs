using System.Reflection;
using IntoChat.Apps.Settings;
using IntoChat.Host.Configuration;
using IntoChat.Kernel.AspireServer;
using IntoChat.Kernel.Infra;
using IntoChat.Kernel.Mcp;
using Microsoft.Extensions.DependencyInjection.Extensions;
#if !INTOCHAT_OS_AOT
using Microsoft.OpenApi;
#endif

namespace IntoChat.Kernel;

public static class KernelHost
{
    public static WebApplicationBuilder AddIntoChatOSKernel(
        this WebApplicationBuilder builder,
        Assembly? rootAssembly = null,
        Action<IntoChatOSServerBuilder, IConfiguration>? configureServer = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
#if !INTOCHAT_OS_AOT
        if (IsOpenApiDocumentGeneration()) { ConfigureOpenApiBuildDefaults(builder.Configuration); }
#endif
        LocalRunDefaults.Apply(builder.Configuration);
        var topology = builder.Configuration[IntoChatOSNames.TopologyKey];
        KernelKestrelBinding.ConfigureSovereignUnixSocketKestrel(builder, topology);
        KernelKestrelBinding.ConfigureMeshMtlsKestrelIfEnabled(builder);
        var catalog = DiscoverCatalog(rootAssembly, topology);
        var dashboardEnabled = ResolveDashboardEnabled(builder, topology);
        ConfigureKernelServices(builder, topology, catalog, dashboardEnabled, configureServer);
        return builder;
    }

    public static WebApplication MapIntoChatOSKernel(
        this WebApplication app,
        Action<WebApplication>? beforeAccountSession = null,
        Action<WebApplication>? configureApp = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        _ = app.MapIntoChatOSServer(beforeAccountSession);
        app.MapIntoChatOSMcp();
        configureApp?.Invoke(app);
        return app;
    }

    public static async Task<int> RunIntoChatOSKernelAsync(
        this WebApplication app,
        string[] args,
        Assembly? rootAssembly = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(args);
        _ = rootAssembly;
        await app.RunAsync(cancellationToken);
        return Environment.ExitCode;
    }

    public static async Task<int> RunAsync(
        string[] args,
        Assembly? rootAssembly = null,
        Action<IntoChatOSServerBuilder, IConfiguration>? configureServer = null,
        Action<WebApplication>? beforeAccountSession = null,
        Action<WebApplication>? configureApp = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        var builder = WebApplication.CreateBuilder(args);
        _ = builder.AddIntoChatOSKernel(rootAssembly, configureServer);
        var app = builder.Build();
        _ = app.MapIntoChatOSKernel(beforeAccountSession, configureApp);
        return await app.RunIntoChatOSKernelAsync(args, rootAssembly, cancellationToken);
    }

    public static void ConfigureSovereignUnixSocketKestrel(WebApplicationBuilder builder, string? topology = null)
        => KernelKestrelBinding.ConfigureSovereignUnixSocketKestrel(builder, topology);

    public static string DeriveNativeGrpcSocketPath(string ownerSocketPath)
        => KernelKestrelBinding.DeriveNativeGrpcSocketPath(ownerSocketPath);

    public static string? ConfigureSandboxEdgeUnixSocketKestrel(
        WebApplicationBuilder builder,
        string? explicitEdgeSocketPath = null,
        bool deleteParentDirectoryOnDispose = false)
        => KernelKestrelBinding.ConfigureSandboxEdgeUnixSocketKestrel(builder, explicitEdgeSocketPath, deleteParentDirectoryOnDispose);

    public static void ConfigureMeshMtlsKestrelIfEnabled(WebApplicationBuilder builder)
        => KernelKestrelBinding.ConfigureMeshMtlsKestrelIfEnabled(builder);

    internal static bool IsGeneratingOpenApi()
    {
#if !INTOCHAT_OS_AOT
        return IsOpenApiDocumentGeneration();
#else
        return false;
#endif
    }

    private static Modules.ModuleDescriptor[] DiscoverCatalog(Assembly? rootAssembly, string? topology)
    {
        var discovered = OperatingSystem.IsWindows() || IsGeneratingOpenApi()
            ? OperatingSystemModules.WithWindowsEdge(rootAssembly)
            : OperatingSystemModules.Discover(rootAssembly);
        return [.. discovered.Where(module => module.SupportsTopology(topology))];
    }

    private static bool ResolveDashboardEnabled(WebApplicationBuilder builder, string? topology)
    {
        var explicitDashboard = builder.Configuration.GetValue<bool?>("OrleansDashboard:Enabled")
            ?? builder.Configuration.GetValue<bool?>("IntoChatOS:OrleansDashboard:Enabled");
        return explicitDashboard
            ?? (string.Equals(IntoChatOSNames.CanonicalTopology(topology), IntoChatOSNames.TopologyLocal, StringComparison.Ordinal)
                || (builder.Environment.IsDevelopment() && !string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"])));
    }

    private static void ConfigureKernelServices(
        WebApplicationBuilder builder,
        string? topology,
        Modules.ModuleDescriptor[] catalog,
        bool dashboardEnabled,
        Action<IntoChatOSServerBuilder, IConfiguration>? configureServer)
    {
        _ = builder.AddIntoChatOSServer(server =>
        {
#if !INTOCHAT_OS_AOT
            if (dashboardEnabled) { _ = server.UseOrleansDashboard(); }
#else
            _ = dashboardEnabled;
#endif
            _ = server.AddOperatingSystem(catalog);
            configureServer?.Invoke(server, builder.Configuration);
        });
        _ = builder.Services.AddSingleton<EmbeddedPostgresInfraProvider>();
        builder.Services.TryAddSingleton<IMeshSettingsPort, KernelMeshSettingsPort>();
        if (!IntoChatOSNames.IsSovereignTopology(topology))
        {
            _ = builder.Services.AddSingleton<DockerInfraProvider>();
            _ = builder.Services.AddSingleton<AspireInfraProvider>();
        }
        builder.Services.AddIntoChatOSMcp(builder.Configuration);
#if !INTOCHAT_OS_AOT
        if (IsOpenApiDocumentGeneration()) { AddOpenApiContract(builder.Services); }
#endif
    }

#if !INTOCHAT_OS_AOT
    private static bool IsOpenApiDocumentGeneration() =>
        string.Equals(
            Assembly.GetEntryAssembly()?.GetName().Name,
            "GetDocument.Insider",
            StringComparison.OrdinalIgnoreCase);

    private static void ConfigureOpenApiBuildDefaults(ConfigurationManager configuration)
    {
        var home = Path.Combine(Path.GetTempPath(), "intochat-os-openapi");
        _ = Directory.CreateDirectory(home);
        _ = configuration.AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologyLocal,
            [IntoChatOSNames.HomeKey] = home,
            [IntoChatOSNames.ShellEnabledKey] = "false",
            [IntoChatOSNames.FrontEnabledKey] = "false",
            ["IntoChatOS:MasterKey"] = Convert.ToBase64String(new byte[32]),
            ["OrleansDashboard:Enabled"] = "false",
        });
    }

    private static void AddOpenApiContract(IServiceCollection services)
    {
        _ = services.AddOpenApi("v1", static options => _ = options.AddDocumentTransformer(static (doc, _, _) =>
        {
            doc.Info.Title = "IntoChat OS API";
            doc.Info.Version = "v1";
            doc.Servers = [new OpenApiServer { Url = "http://localhost:5310", Description = "A local IntoChat OS kernel" }];
            return Task.CompletedTask;
        }));
    }
#endif
}
