using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;

namespace IntoChat.Runtime.Hosting;

public static partial class StaticWebShellExtensions
{
    private const string ArtCraftPath = "/artcraft";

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
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            LogWebRootCreateFailed(logger, error, baseWebRoot);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure creating fallback webroot directory '{WebRoot}'.")]
    private static partial void LogWebRootCreateFailed(ILogger logger, Exception error, string webRoot);
}
