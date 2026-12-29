using IntoChat.Provisioning.Software;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Tools;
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

        var contentTypes = new FileExtensionContentTypeProvider();
        contentTypes.Mappings[".wasm"] = "application/wasm";

        var softwareHost = app.Services.GetService<ISoftwareWebBundleHost>();
        var softwareDescriptor = app.Services.GetService<ISoftwareRegistry>()?.All
            .Select(static entry => entry.Descriptor)
            .FirstOrDefault(static descriptor => descriptor.Hosting?.WebBundle is { ReleaseZipUrl.Length: > 0 });
        if (softwareHost is not null && softwareDescriptor is not null)
        {
            _ = app.UseWhen(
                static context => ShouldServeWebBundle(context.Request.Path),
                shell => shell.Use((context, next) => ServeSoftwareWebBundleAsync(context, next, softwareHost, softwareDescriptor, contentTypes)));
        }

        var webRoot = ResolveWebRoot(app.Environment, app.Logger);
        if (webRoot is not null)
        {
            var fileProvider = new PhysicalFileProvider(webRoot);
            _ = app.Lifetime.ApplicationStopped.Register(fileProvider.Dispose);
            _ = app.UseWhen(
                static context => !context.Request.Path.StartsWithSegments(ArtCraftPath),
                shell => ConfigureStaticShell(shell, fileProvider, contentTypes));
        }

        _ = app.Use(HandleMissingConfigJsonAsync);
        _ = app.UseRouting();
        return app;
    }

    private static async Task ServeSoftwareWebBundleAsync(
        HttpContext context,
        RequestDelegate next,
        ISoftwareWebBundleHost softwareHost,
        SoftwareDescriptor descriptor,
        FileExtensionContentTypeProvider contentTypes)
    {
        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        var path = context.Request.Path.Value ?? "/";
        if (path == "/" || IsJoinSpaRoute(path))
        {
            var html = await softwareHost.ReadIndexHtmlAsync(descriptor, context.RequestAborted).ConfigureAwait(false);
            if (html is not null)
            {
                context.Response.ContentType = "text/html; charset=utf-8";
                if (HttpMethods.IsGet(context.Request.Method))
                {
                    await context.Response.WriteAsync(html, context.RequestAborted).ConfigureAwait(false);
                }

                return;
            }
        }
        else
        {
            var assetPath = path.TrimStart('/');
            var asset = await softwareHost.OpenAssetAsync(
                descriptor,
                assetPath,
                context.Request.Headers.AcceptEncoding.ToString(),
                context.RequestAborted).ConfigureAwait(false);
            if (asset is not null)
            {
                await using (asset.Content.ConfigureAwait(false))
                {
                    if (!string.IsNullOrWhiteSpace(asset.ContentEncoding))
                    {
                        context.Response.Headers.ContentEncoding = asset.ContentEncoding;
                        context.Response.Headers.Vary = "Accept-Encoding";
                    }

                    context.Response.ContentType = contentTypes.TryGetContentType(assetPath, out var mime)
                        ? mime
                        : "application/octet-stream";
                    if (HttpMethods.IsGet(context.Request.Method))
                    {
                        await asset.Content.CopyToAsync(context.Response.Body, context.RequestAborted).ConfigureAwait(false);
                    }
                }

                return;
            }
        }

        await next(context).ConfigureAwait(false);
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
            && IsJoinSpaRoute(p))
        {
            ctx.Request.Path = "/index.html";
        }

        return next(ctx);
    }

    private static bool IsJoinSpaRoute(string path)
        => path.StartsWith("/join/", StringComparison.OrdinalIgnoreCase)
            && path["/join/".Length..].Trim('/') is { Length: >= 3 and <= 200 } code
            && !code.Contains('/', StringComparison.Ordinal);

    private static bool ShouldServeWebBundle(PathString path)
    {
        var value = path.Value ?? "/";
        if (value == "/" || IsJoinSpaRoute(value)) { return true; }
        if (!Path.HasExtension(value)) { return false; }
        return !path.StartsWithSegments(ArtCraftPath)
            && !path.StartsWithSegments("/brains")
            && !path.StartsWithSegments("/api")
            && !path.StartsWithSegments("/health")
            && !path.StartsWithSegments("/auth")
            && !path.StartsWithSegments("/identity")
            && !path.StartsWithSegments("/ai")
            && !path.StartsWithSegments("/orleans")
            && !path.StartsWithSegments("/devui")
            && !path.StartsWithSegments("/relate")
            && !path.StartsWithSegments("/mcp");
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
