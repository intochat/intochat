using System.Globalization;
using System.Text;
using IntoChat.Access;
using IntoChat.Host.Http.Surface;
using IntoChat.Host.Http;
using IntoChat.Modules.AI.Agents.Tools;
using ArtCraft.Suite;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.Modules.Apps;

internal static partial class ArtCraftWebEndpoints
{
    private static readonly StudioRecentsStore DefaultRecentsStore = new();
    private static readonly StudioDocumentEventHub DefaultEventHub = new();

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        StudioMountWaiterRegistry.Register(WaitForStudioBridgeReadyAsync);
        endpoints.MapGet("/artcraft/catalog.json", static () =>
            TypedResults.Json(ArtCraftCatalog.All.Select(ToCatalogWire).ToArray(), WorkspaceJsonContext.Default.ArtCraftCatalogItemWireArray))
            .AllowAnonymous().WithOrder(-100);
        MapStudioRoutes(endpoints);
        MapStudioDataRoutes(endpoints);
    }

    private static void MapStudioRoutes(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/artcraft/{appId}", static (string appId, HttpContext context, IWebHostEnvironment env, CancellationToken ct) =>
            ServeStudioPageAsync(appId, context, env, ct))
            .AllowAnonymous().WithMetadata(OptionalSessionMetadata.Instance).WithOrder(-100);
        endpoints.MapGet("/artcraft/{appId}/index.html", static (string appId, HttpContext context, IWebHostEnvironment env, CancellationToken ct) =>
            ServeStudioPageAsync(appId, context, env, ct))
            .AllowAnonymous().WithMetadata(OptionalSessionMetadata.Instance).WithOrder(-100);
        endpoints.MapGet("/artcraft/{appId}/{**assetPath}", static (string appId, string assetPath, HttpContext context, IWebHostEnvironment env, CancellationToken ct) =>
            ServeStudioAssetAsync(appId, assetPath, context, env, ct))
            .AllowAnonymous().WithMetadata(OptionalSessionMetadata.Instance).WithOrder(-100);
    }

    private static void MapStudioDataRoutes(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/brains/{brain}/studios/{studioId}/events", StreamEventsAsync).AllowAnonymous().WithOrder(-100);
        endpoints.MapGet("/brains/{brain}/studios/{studioId}/recents", static (string brain, string studioId, HttpContext context, CancellationToken ct) =>
            GetStudioRecentsAsync(brain, studioId, context, ct)).AllowAnonymous().WithMetadata(OptionalSessionMetadata.Instance).WithOrder(-100);
        endpoints.MapPost("/brains/{brain}/studios/{studioId}/recents", static (string brain, string studioId, HttpContext context, CancellationToken ct) =>
            RecordStudioRecentAsync(brain, studioId, context, ct)).AllowAnonymous().WithMetadata(OptionalSessionMetadata.Instance).WithOrder(-100);
        endpoints.MapPost("/brains/{brain}/studios/{studioId}/bridge-ready", static (string brain, string studioId, HttpContext context, CancellationToken ct) =>
            MarkBridgeReadyAsync(brain, studioId, context, ct)).WithOrder(-100);
        endpoints.MapGet("/brains/{brain}/studios/{studioId}/bridge-ready", static (string brain, string studioId, HttpContext context) =>
            GetBridgeReady(brain, studioId, context)).WithOrder(-100);
        endpoints.MapGet("/brains/{brain}/studios/{studioId}/state", static (string brain, string studioId, HttpContext context, CancellationToken ct) =>
            GetStudioStateAsync(brain, studioId, context, ct)).WithOrder(-100);
        endpoints.MapGet("/brains/{brain}/studios/{studioId}/rpc", AcceptStudioLoopbackRpcAsync).WithOrder(-100);
    }

    private static ArtCraftCatalogItemWire ToCatalogWire(ArtCraftAppDescriptor d) => new(
        d.Id, d.Title, d.Subtitle, d.Category, d.AccentHex, d.Icon, d.StaticWebPath,
        d.WebReleaseVersion, d.WebReleaseZipUrl, d.DefaultWebPort, d.DefaultMcpPort, d.CliBinary,
        d.DefaultDocument, d.DefaultOutputDocument, d.DefaultCommandId, d.DefaultCommandTitle,
        d.SupportedExtensions, d.DefaultLayersOrTracks);

    private static async Task StreamEventsAsync(string brain, string studioId, HttpContext context, CancellationToken ct)
    {
        context.Response.Headers.ContentType = "text/event-stream; charset=utf-8";
        context.Response.Headers.CacheControl = "no-cache";
        context.Response.Headers.Connection = "keep-alive";
        await context.Response.WriteAsync(": connected\n\n", ct).ConfigureAwait(false);
        await context.Response.Body.FlushAsync(ct).ConfigureAwait(false);

        var hub = context.RequestServices.GetService(typeof(StudioDocumentEventHub)) as StudioDocumentEventHub ?? DefaultEventHub;
        var reader = hub.Subscribe(brain, studioId, out var unsubscribe);
        try
        {
            await foreach (var payload in reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                await context.Response.WriteAsync($"event: studio-document-updated\ndata: {payload}\n\n", ct).ConfigureAwait(false);
                await context.Response.Body.FlushAsync(ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
        finally { unsubscribe(); }
    }

    internal static Task<IResult> GetStudioRecentsAsync(string brain, string studioId, HttpContext context, CancellationToken ct = default)
        => ArtCraftStudioAssets.GetStudioRecentsAsync(brain, studioId, context, StoreOf(context), ct);

    internal static Task<IResult> RecordStudioRecentAsync(string brain, string studioId, HttpContext context, CancellationToken ct = default)
        => ArtCraftStudioAssets.RecordStudioRecentAsync(brain, studioId, context, StoreOf(context), ct);

    private static StudioRecentsStore StoreOf(HttpContext context)
        => context.RequestServices.GetService(typeof(StudioRecentsStore)) as StudioRecentsStore ?? DefaultRecentsStore;

    public static void PublishStudioDocumentUpdated(string brain, string studioId, string documentPath, string? revision = null)
    {
        var now = TimeProvider.System.GetUtcNow();
        var json = JsonSerializer.Serialize(
            new StudioDocumentUpdatedWire(brain, studioId, documentPath, revision ?? now.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture), now),
            WorkspaceJsonContext.Default.StudioDocumentUpdatedWire);
        DefaultEventHub.Publish(brain, studioId, json);
    }

    internal static async Task<IResult> ServeStudioPageAsync(string appId, HttpContext context, IWebHostEnvironment? env = null, CancellationToken ct = default)
    {
        if (!ArtCraftCatalog.TryGet(ArtCraftCatalog.NormalizeAppId(appId), out var descriptor))
        {
            return EndpointErrorResults.Error(StatusCodes.Status404NotFound, $"Unknown ArtCraft studio '{appId}'.");
        }
        var docQuery = context.Request.Query["doc"].FirstOrDefault();
        var activeDoc = !string.IsNullOrWhiteSpace(docQuery) ? docQuery! : descriptor.DefaultDocument;
        context.Response.Headers.CacheControl = "no-cache";
        descriptor = ResolveHubTarget(descriptor, docQuery);
        var brain = RecordRecentIfSignedIn(context, descriptor, docQuery);

        var bundleHtml = await TryReadBundledHtmlAsync(descriptor, activeDoc, brain, context, env, ct).ConfigureAwait(false);
        if (bundleHtml is not null) { return Results.Content(bundleHtml, "text/html; charset=utf-8", Encoding.UTF8); }

        var html = RenderInteractiveStudioHtml(descriptor, activeDoc, brain, canInstall: true);
        if (!html.Contains("<base ", StringComparison.OrdinalIgnoreCase)) { html = IntoHead(html, $"\n  <base href=\"/artcraft/{descriptor.Id}/\">"); }
        return Results.Content(html, "text/html; charset=utf-8", Encoding.UTF8);
    }

    private static ArtCraftAppDescriptor ResolveHubTarget(ArtCraftAppDescriptor descriptor, string? docQuery)
        => descriptor.Id == ArtCraftCatalog.HubId && !string.IsNullOrWhiteSpace(docQuery)
            && ArtCraftCatalog.FindByExtension(docQuery) is { } studio && studio.Id != ArtCraftCatalog.HubId
            ? studio
            : descriptor;

    private static string? RecordRecentIfSignedIn(HttpContext context, ArtCraftAppDescriptor descriptor, string? docQuery)
    {
        var brain = HttpCaller.Current(context) is { Actor: Actor.Person } person ? person.Brain.Value : null;
        if (!string.IsNullOrWhiteSpace(brain) && !string.IsNullOrWhiteSpace(docQuery))
        {
            var trimmed = docQuery.Trim();
            var fileName = Path.GetFileName(trimmed.TrimEnd('/'));
            StoreOf(context).Record(brain, descriptor.Id, trimmed, string.IsNullOrWhiteSpace(fileName) ? trimmed : fileName, ArtCraftStudioAssets.ClockOf(context).GetUtcNow());
        }
        return brain;
    }

    private static async Task<string?> TryReadBundledHtmlAsync(ArtCraftAppDescriptor descriptor, string activeDoc, string? brain, HttpContext context, IWebHostEnvironment? env, CancellationToken ct)
    {
        var baseHref = $"/artcraft/{descriptor.Id}/";
        if (ArtCraftStudioAssets.ResolveWebRootBundleDirectory(descriptor, env) is { } dir && File.Exists(Path.Combine(dir, "index.html")))
        {
            return InjectBaseAndBridge(await File.ReadAllTextAsync(Path.Combine(dir, "index.html"), Encoding.UTF8, ct).ConfigureAwait(false), baseHref, descriptor, activeDoc, brain);
        }
        if (context.RequestServices.GetService(typeof(IntoChat.Software.ISoftwareWebBundleHost)) is IntoChat.Software.ISoftwareWebBundleHost softwareHost
            && !string.IsNullOrWhiteSpace(descriptor.WebReleaseZipUrl)
            && await softwareHost.ReadIndexHtmlAsync(ToSoftwareDescriptor(descriptor), ct).ConfigureAwait(false) is { } softwareHtml)
        {
            return InjectBaseAndBridge(softwareHtml, baseHref, descriptor, activeDoc, brain);
        }
        if (context.RequestServices.GetService(typeof(IArtCraftWebBundleStore)) is IArtCraftWebBundleStore store
            && await store.ReadIndexHtmlAsync(descriptor, ct).ConfigureAwait(false) is { } remoteHtml)
        {
            return InjectBaseAndBridge(remoteHtml, baseHref, descriptor, activeDoc, brain);
        }
        return null;
    }

    internal static async Task<IResult> ServeStudioAssetAsync(string appId, string assetPath, HttpContext context, IWebHostEnvironment? env = null, CancellationToken ct = default)
    {
        if (!ArtCraftCatalog.TryGet(ArtCraftCatalog.NormalizeAppId(appId), out var descriptor))
        {
            return EndpointErrorResults.Error(StatusCodes.Status404NotFound, $"Unknown ArtCraft studio '{appId}'.");
        }
        if (string.IsNullOrWhiteSpace(assetPath) || string.Equals(assetPath.Trim('/'), "index.html", StringComparison.OrdinalIgnoreCase))
        {
            return await ServeStudioPageAsync(descriptor.Id, context, env, ct).ConfigureAwait(false);
        }
        if (ArtCraftStudioAssets.ResolveWebRootBundleDirectory(descriptor, env) is { } dir && ArtCraftBundleLayout.Resolve(dir, assetPath) is { } file)
        {
            return ArtCraftStudioAssets.ServeDiskAsset(file, assetPath, context);
        }
        if (await TryServeRemoteAssetAsync(descriptor, assetPath, context, ct).ConfigureAwait(false) is { } remote) { return remote; }
        if (string.Equals(assetPath.Trim('/'), "fonts/manifest.txt", StringComparison.OrdinalIgnoreCase)) { return Results.Text(string.Empty, "text/plain"); }
        return ArtCraftBundleLayout.IsDeepLink(assetPath) ? await ServeStudioPageAsync(descriptor.Id, context, env, ct).ConfigureAwait(false) : Results.NotFound();
    }

    private static async Task<IResult?> TryServeRemoteAssetAsync(ArtCraftAppDescriptor descriptor, string assetPath, HttpContext context, CancellationToken ct)
    {
        if (context.RequestServices.GetService(typeof(IntoChat.Software.ISoftwareWebBundleHost)) is IntoChat.Software.ISoftwareWebBundleHost softwareHost
            && !string.IsNullOrWhiteSpace(descriptor.WebReleaseZipUrl)
            && await softwareHost.OpenAssetAsync(ToSoftwareDescriptor(descriptor), assetPath, context.Request.Headers.AcceptEncoding, ct).ConfigureAwait(false) is { } softwareAsset)
        {
            var softHeaders = context.Response.Headers;
            softHeaders.CacheControl = ArtCraftBundleLayout.CacheControl(assetPath);
            softHeaders.XContentTypeOptions = "nosniff";
            softHeaders.Vary = "Accept-Encoding";
            if (!string.IsNullOrWhiteSpace(softwareAsset.ContentEncoding)) { softHeaders.ContentEncoding = softwareAsset.ContentEncoding; }
            return Results.Stream(softwareAsset.Content, ArtCraftStudioAssets.ResolveContentType(assetPath));
        }

        if (context.RequestServices.GetService(typeof(IArtCraftWebBundleStore)) is not IArtCraftWebBundleStore store
            || await store.OpenAssetAsync(descriptor, assetPath, context.Request.Headers.AcceptEncoding, ct).ConfigureAwait(false) is not { } asset)
        {
            return null;
        }
        var headers = context.Response.Headers;
        headers.CacheControl = ArtCraftBundleLayout.CacheControl(assetPath);
        headers.XContentTypeOptions = "nosniff";
        headers.Vary = "Accept-Encoding";
        if (!string.IsNullOrWhiteSpace(asset.ContentEncoding)) { headers.ContentEncoding = asset.ContentEncoding; }
        return Results.Stream(asset.Content, ArtCraftStudioAssets.ResolveContentType(assetPath));
    }

    private static IntoChat.Software.SoftwareDescriptor ToSoftwareDescriptor(ArtCraftAppDescriptor descriptor)
        => new(new IntoChat.Software.SoftwareId("artcraft", descriptor.Id), string.IsNullOrWhiteSpace(descriptor.WebReleaseVersion) ? "latest" : descriptor.WebReleaseVersion)
        {
            Title = descriptor.Title,
            Hosting = new IntoChat.Software.SoftwareHosting(
                ResourceName: descriptor.Id,
                WebBundle: string.IsNullOrWhiteSpace(descriptor.WebReleaseZipUrl)
                    ? null
                    : new IntoChat.Software.SoftwareWebBundle(descriptor.WebReleaseZipUrl, StaticPathPrefix: descriptor.StaticWebPath)),
        };

    internal static string IntoHead(string html, string markup) => ArtCraftWebAssets.IntoHead(html, markup);

    private static string InjectBaseAndBridge(string rawHtml, string baseHref, ArtCraftAppDescriptor descriptor, string activeDoc, string? brain)
    {
        var head = new StringBuilder();
        if (!rawHtml.Contains("<base ", StringComparison.OrdinalIgnoreCase)) { head.Append($"\n  <base href=\"{baseHref}\">"); }
        if (!rawHtml.Contains("data-artcraft-vfs-bridge", StringComparison.OrdinalIgnoreCase)) { head.Append('\n').Append(RenderVfsBridgeScript(descriptor, activeDoc, brain)); }
        return ArtCraftWebAssets.IntoHead(rawHtml, head.ToString());
    }

    public static string RenderVfsBridgeScript(ArtCraftAppDescriptor d, string? activeDocument = null, string? brain = null)
    {
        ArgumentNullException.ThrowIfNull(d);
        return ArtCraftWebAssets.RenderBridgeScript(d, activeDocument, brain);
    }

    public static string RenderInteractiveStudioHtml(ArtCraftAppDescriptor d, string? activeDocument = null, string? brain = null, bool canInstall = true)
    {
        ArgumentNullException.ThrowIfNull(d);
        if (string.Equals(d.Id, ArtCraftCatalog.HubId, StringComparison.OrdinalIgnoreCase)) { return ArtCraftWebAssets.RenderHub(d, activeDocument, brain); }
        if (string.IsNullOrWhiteSpace(d.WebReleaseZipUrl)) { return ArtCraftSceneStudio.Render(d, activeDocument, RenderVfsBridgeScript(d, activeDocument, brain)); }
        return ArtCraftWebAssets.RenderInteractiveStudio(d, activeDocument, brain, canInstall);
    }
}
