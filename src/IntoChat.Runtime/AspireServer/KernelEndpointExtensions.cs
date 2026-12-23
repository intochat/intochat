using IntoChat.Host.Mesh;
using IntoChat.Mesh;
using IntoChat.Mesh.Presentation;
using IntoChat.Host.Configuration;
using IntoChat.Host.Http;
using IntoChat.Host.Modules;
using IntoChat.Host.ServiceDefaults;
using IntoChat.Kernel.Auth;
using IntoChat.Kernel.Platform;
using IntoChat.Kernel.Sandbox;
using IntoChat.Modules.Identity;
using IntoChat.Modules.Identity.Accounts;
using IntoChat.Modules.Identity.Hosting;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;

namespace IntoChat.Kernel.AspireServer;

public static partial class ServerHostingExtensions
{
    public static WebApplication MapIntoChatOSServer(this WebApplication app, Action<WebApplication>? beforeAccountSession = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (!((IApplicationBuilder)app).Properties.TryAdd("IntoChat.Mapped", true))
        {
            throw new InvalidOperationException("MapIntoChatOSServer runs once per application.");
        }

        var meshOptions = ResolveAndApplyMeshIsolation(app);
        SandboxEdgeUnixSocketHost.UseSandboxEdgeSocketRouteIsolation(app);
        if (meshOptions is { Enabled: true })
        {
            _ = app.UseMeshOwnerEdgeGateway(MeshHttpEndpoints.DefaultPrefix, app.Services.GetService<TimeProvider>());
        }

        _ = app.UseDay0EphemeralBootstrap();
        _ = UseStaticWebShell(app);
        app.UsePlatformHttp(beforeAccountSession: beforeAccountSession);
        _ = app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15) });
        _ = app.UseGrpcWeb(new GrpcWebOptions { DefaultEnabled = true });
        MapDashboards(app);
        MapCoreEndpoints(app, meshOptions);
        _ = app.MapIntoChatOSModules();
        _ = app.MapIntoChatOSPlatform();
        _ = app.MapGrpcService<NeuronsGrpcService>().WithMetadata(IntoChat.Host.Http.Surface.GuestSurface.Door.Instance);
        return app;
    }

    private static MeshOptions? ResolveAndApplyMeshIsolation(WebApplication app)
    {
        var meshSection = app.Configuration.GetSection(IntoChat.Modules.Configuration.ModuleConfiguration.ModuleOptionsSection(MeshModule.ManifestName));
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

    private static void MapDashboards(WebApplication app)
    {
        var dashboard = app.Services.GetRequiredService<IntoChatOSServerBuilder>().Dashboard;
        if (!dashboard)
        {
            return;
        }
#if !INTOCHAT_OS_AOT
        _ = Orleans.Dashboard.ServiceCollectionExtensions.MapOrleansDashboard(app, routePrefix: "/orleans")
            .AddEndpointFilter(static (context, next) =>
                context.HttpContext.RequestServices.GetService<IntoChat.Access.ICallerAmbient>()?.Current is not null
                    ? next(context)
                    : ValueTask.FromResult<object?>(Results.Unauthorized()));
#endif
        _ = app.MapRelateDashboard();
    }

    private static void MapCoreEndpoints(WebApplication app, MeshOptions? meshOptions)
    {
        _ = app.MapDefaultEndpoints();
        _ = app.MapDownloadHub();
        RuntimeShutdownEndpoints.Map(app);
        SandboxEdgeEndpoints.Map(app);
        MarketplaceSkillEndpoints.Map(app);
        MarketplacePackageEndpoints.Map(app);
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

    public static WebApplication UseStaticWebShell(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.Services.GetService<IResponseCompressionProvider>() is not null)
        {
            _ = app.UseResponseCompression();
        }

        var webRoot = ResolveWebRoot(app.Environment, app.Logger);
        if (webRoot is null)
        {
            return app;
        }

        var fileProvider = new PhysicalFileProvider(webRoot);
        _ = app.Lifetime.ApplicationStopped.Register(fileProvider.Dispose);
        var contentTypes = new FileExtensionContentTypeProvider();
        contentTypes.Mappings[".wasm"] = "application/wasm";
        _ = app.UseWhen(static context => !context.Request.Path.StartsWithSegments(ArtCraftPath), shell => ConfigureStaticShell(shell, fileProvider, contentTypes));
        _ = app.Use(HandleMissingConfigJsonAsync);
        _ = app.UseRouting();
        return app;
    }

    private static Task HandleMissingConfigJsonAsync(HttpContext context, RequestDelegate next)
    {
        if ((HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
            && context.Request.Path.Equals("/config.json", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        }

        return next(context);
    }

    private static void ConfigureStaticShell(IApplicationBuilder shell, PhysicalFileProvider fileProvider, FileExtensionContentTypeProvider contentTypes)
    {
        _ = shell.Use(RewriteJoinSpaRouteAsync);
        _ = shell.UseDefaultFiles(new DefaultFilesOptions { FileProvider = fileProvider });
        _ = shell.UseStaticFiles(new StaticFileOptions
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
    }

    private static Task RewriteJoinSpaRouteAsync(HttpContext ctx, RequestDelegate next)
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
            _ = Directory.CreateDirectory(baseWebRoot);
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

    private sealed class ModuleStatusLogger(IReadOnlyList<ModuleStatus> statuses, ILoggerFactory loggers) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            var logger = loggers.CreateLogger("IntoChat.Modules");
            foreach (var status in statuses.Where(static status => status.State == ModuleState.Unlicensed))
            {
                logger.LogWarning("Module {Module} is not running: {Reason}", status.Module, status.Reason);
            }

            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
