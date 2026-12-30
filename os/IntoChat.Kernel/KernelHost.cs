using System.Reflection;
using IntoChat.Host.Configuration;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
#if !INTOCHAT_OS_AOT
using IntoChat.Kernel.Hosting;
#endif
using IntoChat.Kernel.Mcp;
using IntoChat.Configuration;
using IntoChat.Runtime.Hosting;
using IntoChat.Sdk.Orleans.Serialization;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;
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
        Action<IServiceCollection, IConfiguration>? configureServices = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
#if !INTOCHAT_OS_AOT
        if (IsOpenApiDocumentGeneration()) { ConfigureOpenApiBuildDefaults(builder.Configuration); }
#endif
        OsTopologyDefaults.ApplyTopologyDefaults(builder.Configuration);
        var topology = builder.Configuration[IntoChatOSNames.TopologyKey];
        var catalog = DiscoverCatalog(topology);
        var dashboardEnabled = ResolveDashboardEnabled(builder, topology);
        ConfigureKernelServices(builder, topology, catalog, dashboardEnabled, configureServices);
        builder.Services.TryAddSingleton<IntoChat.Sdk.Connectors.Http.IConnectionTokenProvider, Connections.OrleansConnectionTokenProvider>();
        builder.Services.TryAddSingleton<IntoChat.Host.Http.OAuth.IOAuthPendingLoginStore, Connections.OrleansOAuthPendingLoginStore>();
#if !INTOCHAT_OS_AOT
        builder.AddDevUIForAssistant();
#endif
        return builder;
    }

    public static WebApplication MapIntoChatOSKernel(
        this WebApplication app,
        Action<WebApplication>? beforeAccountSession = null,
        Action<WebApplication>? configureApp = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        _ = app.MapIntoChatRuntime(beforeAccountSession);
        app.MapIntoChatOSMcp();
#if !INTOCHAT_OS_AOT
        app.MapDevUIForAssistant();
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

        var endpointFile = Environment.GetEnvironmentVariable("INTOCHAT_ENDPOINT_FILE");
        await app.StartAsync(cancellationToken);
        try
        {
            if (!string.IsNullOrWhiteSpace(endpointFile))
            {
                var boundAddress = app.Services.GetRequiredService<IServer>()
                    .Features.Get<IServerAddressesFeature>()?
                    .Addresses.FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(boundAddress))
                {
                    var dir = Path.GetDirectoryName(endpointFile);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    var tmp = $"{endpointFile}.tmp";
                    await File.WriteAllTextAsync(tmp, boundAddress.TrimEnd('/'), cancellationToken);
                    File.Move(tmp, endpointFile, overwrite: true);
                }
            }

            await app.WaitForShutdownAsync(cancellationToken);
            return Environment.ExitCode;
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(endpointFile))
            {
                try { File.Delete(endpointFile); } catch { }
            }
        }
    }

    public static async Task<int> RunAsync(
        string[] args,
        Assembly? rootAssembly = null,
        Action<IServiceCollection, IConfiguration>? configureServices = null,
        Action<WebApplication>? beforeAccountSession = null,
        Action<WebApplication>? configureApp = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        var builder = WebApplication.CreateSlimBuilder(args);
        if (!HasExplicitUrls(args, builder.Configuration))
        {
            builder.WebHost.UseUrls("http://127.0.0.1:0");
        }

        builder.WebHost.UseKestrelHttpsConfiguration();
#if !INTOCHAT_OS_AOT
        if (builder.Environment.IsDevelopment())
        {
            builder.WebHost.UseStaticWebAssets();
        }
#endif
        _ = builder.AddIntoChatOSKernel(rootAssembly, configureServices);
        var app = builder.Build();
        _ = app.MapIntoChatOSKernel(beforeAccountSession, configureApp);
        return await app.RunIntoChatOSKernelAsync(args, rootAssembly, cancellationToken);
    }

    internal static bool IsGeneratingOpenApi()
    {
#if !INTOCHAT_OS_AOT
        return IsOpenApiDocumentGeneration();
#else
        return false;
#endif
    }

    private static bool HasExplicitUrls(string[] args, IConfiguration configuration)
    {
        foreach (var arg in args)
        {
            if (arg.Equals("--urls", StringComparison.OrdinalIgnoreCase)
                || arg.StartsWith("--urls=", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return !string.IsNullOrWhiteSpace(configuration["urls"])
            || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS"));
    }

    private static SoftwareDescriptor[] DiscoverCatalog(string? topology)
        => [.. RuntimeModules.All];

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
        SoftwareDescriptor[] catalog,
        bool dashboardEnabled,
        Action<IServiceCollection, IConfiguration>? configureServices)
    {
        _ = topology;
        _ = builder.AddIntoChatRuntime(
            catalog,
            new RuntimeHostOptions(EnableOrleansDashboard: dashboardEnabled),
            services =>
            {
                _ = services.AddRuntimeApps();
                configureServices?.Invoke(services, builder.Configuration);
            });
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
            ["IntoChatOS:Auth:Posture"] = "Open",
            ["IntoChatOS:Storage:UseInMemory"] = "true",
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
