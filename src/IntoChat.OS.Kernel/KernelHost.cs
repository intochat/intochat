using System.Reflection;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Kernel.AspireServer;
using IntoChat.OS.Kernel.Infra;
using IntoChat.OS.Kernel.Mcp;
using Microsoft.Extensions.DependencyInjection.Extensions;
#if !INTOCHAT_OS_AOT
using IntoChat.OS.Kernel.DevUI;
using IntoChat.OS.Kernel.Http;
#endif

namespace IntoChat.OS.Kernel;

public static class KernelHost
{
    public static WebApplicationBuilder AddIntoChatOSKernel(
        this WebApplicationBuilder builder,
        Assembly? rootAssembly = null,
        Action<IntoChatOSServerBuilder, IConfiguration>? configureServer = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
#if !INTOCHAT_OS_AOT
        if (OpenApiContract.IsGenerating) { OpenApiContract.ApplyBuildDefaults(builder.Configuration); }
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
#if !INTOCHAT_OS_AOT
        app.MapDevUIForIno();
#endif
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
        return OpenApiContract.IsGenerating;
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
        _ = builder.Services.AddSingleton<LocalSqliteInfraProvider>();
        builder.Services.TryAddSingleton<IMeshSettingsPort, KernelMeshSettingsPort>();
        if (!IntoChatOSNames.IsSovereignTopology(topology))
        {
            _ = builder.Services.AddSingleton<DockerInfraProvider>();
            _ = builder.Services.AddSingleton<AspireInfraProvider>();
        }
        builder.Services.AddIntoChatOSMcp(builder.Configuration);
#if !INTOCHAT_OS_AOT
        builder.AddDevUIForIno();
        if (OpenApiContract.IsGenerating) { _ = builder.Services.AddOpenApiContract(); }
#endif
    }
}
