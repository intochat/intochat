using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Storage;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Modules.ArtCraft;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Serves all 17 ArtCraft studios directly from the OS Kernel over <c>/artcraft/{appId}/*</c>.
/// When a prebuilt WASM bundle exists on disk under <c>wwwroot/artcraft/{appId}</c> or in the local
/// ArtCraft WASM release cache, the compiled <c>.wasm</c>/<c>.js</c>/<c>.html</c> files are served.
/// Otherwise, serves a minimal studio host page configured from <see cref="ArtCraftCatalog"/>.
/// </summary>
internal static partial class ArtCraftWebEndpoints
{
    private static readonly FileExtensionContentTypeProvider ContentTypes = CreateContentTypeProvider();

    private static FileExtensionContentTypeProvider CreateContentTypeProvider()
    {
        var provider = new FileExtensionContentTypeProvider();
        provider.Mappings[".wasm"] = "application/wasm";
        provider.Mappings[".js"] = "text/javascript; charset=utf-8";
        provider.Mappings[".mjs"] = "text/javascript; charset=utf-8";
        provider.Mappings[".html"] = "text/html; charset=utf-8";
        provider.Mappings[".css"] = "text/css; charset=utf-8";
        provider.Mappings[".svg"] = "image/svg+xml";
        provider.Mappings[".ico"] = "image/x-icon";
        provider.Mappings[".png"] = "image/png";
        provider.Mappings[".json"] = "application/json; charset=utf-8";
        return provider;
    }

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/artcraft/catalog.json", static () =>
            Results.Json(
                ArtCraftCatalog.All.Select(static d => new ArtCraftCatalogItemWire(
                    Id: d.Id,
                    Title: d.Title,
                    Subtitle: d.Subtitle,
                    Category: d.Category,
                    AccentHex: d.AccentHex,
                    Icon: d.Icon,
                    StaticWebPath: d.StaticWebPath,
                    WebReleaseVersion: d.WebReleaseVersion,
                    WebReleaseZipUrl: d.WebReleaseZipUrl,
                    DefaultWebPort: d.DefaultWebPort,
                    DefaultMcpPort: d.DefaultMcpPort,
                    CliBinary: d.CliBinary,
                    DefaultDocument: d.DefaultDocument,
                    DefaultOutputDocument: d.DefaultOutputDocument,
                    DefaultCommandId: d.DefaultCommandId,
                    DefaultCommandTitle: d.DefaultCommandTitle,
                    SupportedExtensions: d.SupportedExtensions,
                    DefaultLayersOrTracks: d.DefaultLayersOrTracks)).ToArray(),
                WorkspaceFocusJsonContext.Default.ArtCraftCatalogItemWireArray))
            .AllowAnonymous()
            .WithOrder(-100);

        endpoints.MapGet("/artcraft/{appId}", static (string appId, HttpContext context, IWebHostEnvironment env, [FromServices] ILoggerFactory loggerFactory, CancellationToken ct) =>
            ServeStudioPageAsync(appId, context, env, ct, loggerFactory.CreateLogger(typeof(ArtCraftWebEndpoints))))
            .AllowAnonymous()
            .WithMetadata(OptionalSessionMetadata.Instance)
            .WithOrder(-100);

        endpoints.MapGet("/artcraft/{appId}/index.html", static (string appId, HttpContext context, IWebHostEnvironment env, [FromServices] ILoggerFactory loggerFactory, CancellationToken ct) =>
            ServeStudioPageAsync(appId, context, env, ct, loggerFactory.CreateLogger(typeof(ArtCraftWebEndpoints))))
            .AllowAnonymous()
            .WithMetadata(OptionalSessionMetadata.Instance)
            .WithOrder(-100);

        endpoints.MapPost("/artcraft/{appId}/install", static async (string appId, HttpContext context, [FromServices] ILoggerFactory loggerFactory, CancellationToken ct) =>
        {
            var normalized = ArtCraftCatalog.NormalizeAppId(appId);
            if (!ArtCraftCatalog.TryGet(normalized, out var descriptor))
            {
                return Results.Json(new WorkspaceErrorResponse($"Unknown ArtCraft studio '{appId}'."), WorkspaceAppsJsonContext.Default.WorkspaceErrorResponse, statusCode: StatusCodes.Status404NotFound);
            }

            var result = await ArtCraftWasmBundleManager.EnsureInstalledAsync(
                descriptor,
                ct: ct,
                logger: loggerFactory.CreateLogger(typeof(ArtCraftWebEndpoints))).ConfigureAwait(false);
            return result.Installed
                ? Results.Json(new ArtCraftInstallResultWire(true, descriptor.Id, descriptor.StaticWebPath), WorkspaceFocusJsonContext.Default.ArtCraftInstallResultWire)
                : Results.Problem(detail: result.Error, statusCode: StatusCodes.Status502BadGateway);
        }).AllowAnonymous().WithOrder(-100);

        endpoints.MapGet("/artcraft/{appId}/{**assetPath}", static (string appId, string assetPath, HttpContext context, IWebHostEnvironment env, [FromServices] ILoggerFactory loggerFactory, CancellationToken ct) =>
            ServeStudioAssetAsync(appId, assetPath, context, env, ct, loggerFactory.CreateLogger(typeof(ArtCraftWebEndpoints))))
            .AllowAnonymous()
            .WithMetadata(OptionalSessionMetadata.Instance)
            .WithOrder(-100);

        endpoints.MapGet("/brains/{brain}/studios/{studioId}/events", static async (string brain, string studioId, HttpContext context, CancellationToken ct) =>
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
            catch (OperationCanceledException)
            {
                // Client disconnected.
            }
            finally
            {
                unsubscribe();
            }
        }).AllowAnonymous().WithOrder(-100);

        endpoints.MapGet("/brains/{brain}/studios/{studioId}/recents", static (string brain, string studioId, HttpContext context, CancellationToken ct) =>
            GetStudioRecentsAsync(brain, studioId, context, ct))
            .AllowAnonymous()
            .WithMetadata(OptionalSessionMetadata.Instance)
            .WithOrder(-100);

        endpoints.MapPost("/brains/{brain}/studios/{studioId}/recents", static (string brain, string studioId, HttpContext context, CancellationToken ct) =>
            RecordStudioRecentAsync(brain, studioId, context, ct))
            .AllowAnonymous()
            .WithMetadata(OptionalSessionMetadata.Instance)
            .WithOrder(-100);
    }

    internal static async Task<IResult> GetStudioRecentsAsync(
        string brain,
        string studioId,
        HttpContext context,
        CancellationToken ct = default)
    {
        var normalized = ArtCraftCatalog.NormalizeAppId(studioId);
        if (!ArtCraftCatalog.TryGet(normalized, out var descriptor))
        {
            return Results.Json(
                new WorkspaceErrorResponse($"Unknown ArtCraft studio '{studioId}'."),
                WorkspaceAppsJsonContext.Default.WorkspaceErrorResponse,
                statusCode: StatusCodes.Status404NotFound);
        }

        if (string.IsNullOrWhiteSpace(brain))
        {
            return Results.BadRequest(new { error = "Brain identifier is required." });
        }

        var recentsStore = context.RequestServices.GetService(typeof(StudioRecentsStore)) as StudioRecentsStore ?? DefaultRecentsStore;
        var recents = recentsStore.List(brain, descriptor.Id);
        var workspaceFiles = await ListWorkspaceStudioFilesAsync(brain, descriptor, context, ct).ConfigureAwait(false);

        var merged = new List<StudioRecentEntry>(recents.Count + workspaceFiles.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in recents)
        {
            if (seen.Add(entry.Path))
            {
                merged.Add(entry);
            }
        }
        foreach (var file in workspaceFiles)
        {
            if (seen.Add(file.Path))
            {
                merged.Add(file);
            }
        }

        return WriteRecentsJson(brain, descriptor.Id, recents, workspaceFiles, merged);
    }

    internal static async Task<IResult> RecordStudioRecentAsync(
        string brain,
        string studioId,
        HttpContext context,
        CancellationToken ct = default)
    {
        var normalized = ArtCraftCatalog.NormalizeAppId(studioId);
        if (!ArtCraftCatalog.TryGet(normalized, out var descriptor))
        {
            return Results.Json(
                new WorkspaceErrorResponse($"Unknown ArtCraft studio '{studioId}'."),
                WorkspaceAppsJsonContext.Default.WorkspaceErrorResponse,
                statusCode: StatusCodes.Status404NotFound);
        }

        if (string.IsNullOrWhiteSpace(brain))
        {
            return Results.BadRequest(new { error = "Brain identifier is required." });
        }

        string? rawPath = null;
        string? rawName = null;
        try
        {
            using var doc = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: ct).ConfigureAwait(false);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                if (doc.RootElement.TryGetProperty("path", out var pathProp) && pathProp.ValueKind == JsonValueKind.String)
                {
                    rawPath = pathProp.GetString();
                }
                if (doc.RootElement.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
                {
                    rawName = nameProp.GetString();
                }
            }
        }
        catch (JsonException)
        {
            return Results.BadRequest(new { error = "Invalid JSON payload." });
        }

        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return Results.BadRequest(new { error = "Document path is required." });
        }

        var normalizedPath = rawPath.Trim();
        var fileName = !string.IsNullOrWhiteSpace(rawName)
            ? rawName.Trim()
            : Path.GetFileName(normalizedPath.TrimEnd('/'));
        var recentsStore = context.RequestServices.GetService(typeof(StudioRecentsStore)) as StudioRecentsStore ?? DefaultRecentsStore;
        var entry = recentsStore.Record(brain, descriptor.Id, normalizedPath, string.IsNullOrWhiteSpace(fileName) ? normalizedPath : fileName);
        var recents = recentsStore.List(brain, descriptor.Id);

        var root = new JsonObject
        {
            ["ok"] = true,
            ["brain"] = brain,
            ["studioId"] = descriptor.Id,
            ["entry"] = ToRecentJson(entry),
            ["recents"] = ToRecentsArray(recents)
        };
        return Results.Content(root.ToJsonString(), "application/json; charset=utf-8", Encoding.UTF8);
    }

    private static IResult WriteRecentsJson(
        string brain,
        string studioId,
        IReadOnlyList<StudioRecentEntry> recents,
        IReadOnlyList<StudioRecentEntry> workspaceFiles,
        IReadOnlyList<StudioRecentEntry> items)
    {
        var root = new JsonObject
        {
            ["brain"] = brain,
            ["studioId"] = studioId,
            ["recents"] = ToRecentsArray(recents),
            ["workspaceFiles"] = ToRecentsArray(workspaceFiles),
            ["items"] = ToRecentsArray(items)
        };
        return Results.Content(root.ToJsonString(), "application/json; charset=utf-8", Encoding.UTF8);
    }

    private static JsonArray ToRecentsArray(IReadOnlyList<StudioRecentEntry> entries)
    {
        var arr = new JsonArray();
        foreach (var entry in entries)
        {
            arr.Add((JsonNode)ToRecentJson(entry));
        }
        return arr;
    }

    private static JsonObject ToRecentJson(StudioRecentEntry entry) => new()
    {
        ["path"] = entry.Path,
        ["name"] = entry.Name,
        ["source"] = entry.Source,
        ["openedAt"] = entry.OpenedAt.ToString("O")
    };

    private static async Task<IReadOnlyList<StudioRecentEntry>> ListWorkspaceStudioFilesAsync(
        string brain,
        ArtCraftAppDescriptor descriptor,
        HttpContext context,
        CancellationToken ct)
    {
        if (context.RequestServices.GetService(typeof(ICapabilityBroker)) is not ICapabilityBroker broker)
        {
            return [];
        }

        try
        {
            var files = new BrainWorkspaceFiles(broker, new BrainId(brain));
            var storage = await files.Storage(ct).ConfigureAwait(false);
            var roots = await storage.Roots(ct).ConfigureAwait(false);
            if (roots.Count == 0)
            {
                return [];
            }

            var allowedExtensions = new HashSet<string>(descriptor.SupportedExtensions, StringComparer.OrdinalIgnoreCase);
            var discovered = new List<StudioRecentEntry>();
            var queue = new Queue<(ItemId FolderId, string Prefix, int Depth)>();
            queue.Enqueue((roots[0].Id, "", 0));

            while (queue.Count > 0 && discovered.Count < 50)
            {
                var (folderId, prefix, depth) = queue.Dequeue();
                var page = await storage.List(folderId, new ListQuery(PageSize: 100), ct).ConfigureAwait(false);
                foreach (var item in page.Items)
                {
                    if (discovered.Count >= 50)
                    {
                        break;
                    }

                    var relative = string.IsNullOrEmpty(prefix) ? item.Name : $"{prefix}/{item.Name}";
                    if (item.Kind == ItemKind.Folder && depth < 2)
                    {
                        queue.Enqueue((item.Id, relative, depth + 1));
                    }
                    else if (item.Kind == ItemKind.File)
                    {
                        var ext = Path.GetExtension(item.Name);
                        if (allowedExtensions.Count == 0 || (!string.IsNullOrEmpty(ext) && allowedExtensions.Contains(ext)))
                        {
                            discovered.Add(new StudioRecentEntry(
                                Path: "/work/" + relative,
                                Name: item.Name,
                                Source: "workspace",
                                OpenedAt: DateTimeOffset.UtcNow));
                        }
                    }
                }
            }

            return discovered;
        }
        catch
        {
            return [];
        }
    }

    internal sealed record StudioRecentEntry(string Path, string Name, string Source, DateTimeOffset OpenedAt);

    internal sealed class StudioRecentsStore
    {
        private const int MaxEntriesPerStudio = 30;
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, List<StudioRecentEntry>> _entries = new(StringComparer.OrdinalIgnoreCase);

        private static string Key(string brain, string studioId) => $"{brain.Trim()}:{ArtCraftCatalog.NormalizeAppId(studioId)}";

        public StudioRecentEntry Record(string brain, string studioId, string path, string name, DateTimeOffset? openedAt = null)
        {
            var entry = new StudioRecentEntry(path.Trim(), name.Trim(), "recent", openedAt ?? DateTimeOffset.UtcNow);
            var list = _entries.GetOrAdd(Key(brain, studioId), static _ => new List<StudioRecentEntry>());
            lock (list)
            {
                list.RemoveAll(e => string.Equals(e.Path, entry.Path, StringComparison.OrdinalIgnoreCase));
                list.Insert(0, entry);
                if (list.Count > MaxEntriesPerStudio)
                {
                    list.RemoveRange(MaxEntriesPerStudio, list.Count - MaxEntriesPerStudio);
                }
            }
            return entry;
        }

        public IReadOnlyList<StudioRecentEntry> List(string brain, string studioId)
        {
            if (!_entries.TryGetValue(Key(brain, studioId), out var list))
            {
                return [];
            }

            lock (list)
            {
                return list.ToArray();
            }
        }
    }

    private static readonly StudioRecentsStore DefaultRecentsStore = new();

    public static void PublishStudioDocumentUpdated(string brain, string studioId, string documentPath, string? revision = null)
    {
        var json = JsonSerializer.Serialize(
            new IntoChat.OS.Modules.Apps.StudioDocumentUpdatedWire(
                brain,
                studioId,
                documentPath,
                revision ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture),
                DateTimeOffset.UtcNow),
            IntoChat.OS.Modules.Apps.WorkspacePascalJsonContext.Default.StudioDocumentUpdatedWire);
        DefaultEventHub.Publish(brain, studioId, json);
    }

    private static readonly StudioDocumentEventHub DefaultEventHub = new();

    internal sealed class StudioDocumentEventHub
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, System.Collections.Concurrent.ConcurrentDictionary<Guid, System.Threading.Channels.Channel<string>>> _channels = new(StringComparer.OrdinalIgnoreCase);

        private static string Key(string brain, string studioId) => $"{brain.Trim()}:{ArtCraftCatalog.NormalizeAppId(studioId)}";

        public System.Threading.Channels.ChannelReader<string> Subscribe(string brain, string studioId, out Action unsubscribe)
        {
            var key = Key(brain, studioId);
            var id = Guid.NewGuid();
            var channel = System.Threading.Channels.Channel.CreateBounded<string>(new System.Threading.Channels.BoundedChannelOptions(32)
            {
                FullMode = System.Threading.Channels.BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false
            });
            var group = _channels.GetOrAdd(key, static _ => new());
            group[id] = channel;
            unsubscribe = () =>
            {
                if (_channels.TryGetValue(key, out var g) && g.TryRemove(id, out var removed))
                {
                    removed.Writer.TryComplete();
                }
            };
            return channel.Reader;
        }

        public void Publish(string brain, string studioId, string jsonPayload)
        {
            if (!_channels.TryGetValue(Key(brain, studioId), out var group)) { return; }
            foreach (var ch in group.Values)
            {
                ch.Writer.TryWrite(jsonPayload);
            }
        }
    }

    public static string GetCacheRootDirectory() => ArtCraftWasmBundleManager.GetCacheRootDirectory();

    internal static IResult ServeStudioPage(string appId, HttpContext context, IWebHostEnvironment? env = null)
        => ServeStudioPageAsync(appId, context, env, CancellationToken.None).GetAwaiter().GetResult();

    internal static async Task<IResult> ServeStudioPageAsync(
        string appId,
        HttpContext context,
        IWebHostEnvironment? env = null,
        CancellationToken ct = default,
        ILogger? logger = null)
    {
        var normalized = ArtCraftCatalog.NormalizeAppId(appId);
        if (!ArtCraftCatalog.TryGet(normalized, out var descriptor))
        {
            return Results.NotFound(new { error = $"Unknown ArtCraft studio '{appId}'." });
        }

        var docQuery = context.Request.Query["doc"].FirstOrDefault();
        var activeDoc = !string.IsNullOrWhiteSpace(docQuery) ? docQuery! : descriptor.DefaultDocument;
        context.Response.Headers.CacheControl = "no-cache";

        // The hub routes a document to the studio that opens its extension: the studio's page answers, its base href pointing at
        // the studio's own assets.
        if (descriptor.Id == ArtCraftCatalog.HubId && !string.IsNullOrWhiteSpace(docQuery)
            && ArtCraftCatalog.FindByExtension(docQuery) is { } studio && studio.Id != ArtCraftCatalog.HubId)
        {
            descriptor = studio;
        }
        // The page is open to anyone; only a person's session gives it a brain whose workspace it reads and saves.
        var brain = DigitalBrain.Runtime.Http.Surface.HttpCaller.Current(context) is { Actor: DigitalBrain.Access.Actor.Person } person ? person.Brain.Value : null;
        if (!string.IsNullOrWhiteSpace(brain) && !string.IsNullOrWhiteSpace(docQuery))
        {
            var recentsStore = context.RequestServices.GetService(typeof(StudioRecentsStore)) as StudioRecentsStore ?? DefaultRecentsStore;
            var fileName = Path.GetFileName(docQuery.Trim().TrimEnd('/'));
            recentsStore.Record(brain, descriptor.Id, docQuery.Trim(), string.IsNullOrWhiteSpace(fileName) ? docQuery.Trim() : fileName);
        }

        var bundleDir = ResolveWebRootBundleDirectory(descriptor, env);
        if (bundleDir is not null)
        {
            var diskIndex = Path.Combine(bundleDir, "index.html");
            if (File.Exists(diskIndex))
            {
                var rawHtml = await File.ReadAllTextAsync(diskIndex, Encoding.UTF8, ct);
                return Results.Content(
                    InjectBaseAndBridge(rawHtml, $"/artcraft/{descriptor.Id}/", descriptor, activeDoc, brain),
                    "text/html; charset=utf-8",
                    Encoding.UTF8);
            }
        }

        if (context.RequestServices.GetService(typeof(IArtCraftWebBundleStore)) is IArtCraftWebBundleStore store
            && await store.ReadIndexHtmlAsync(descriptor, ct).ConfigureAwait(false) is { } remoteHtml)
        {
            return Results.Content(
                InjectBaseAndBridge(remoteHtml, $"/artcraft/{descriptor.Id}/", descriptor, activeDoc, brain),
                "text/html; charset=utf-8",
                Encoding.UTF8);
        }

        bundleDir = await ResolveOrInstallWasmBundleDirectoryAsync(descriptor, env, ct, logger).ConfigureAwait(false);
        if (bundleDir is not null)
        {
            var diskIndex = Path.Combine(bundleDir, "index.html");
            if (File.Exists(diskIndex))
            {
                var rawHtml = await File.ReadAllTextAsync(diskIndex, Encoding.UTF8, ct);
                return Results.Content(
                    InjectBaseAndBridge(rawHtml, $"/artcraft/{descriptor.Id}/", descriptor, activeDoc, brain),
                    "text/html; charset=utf-8",
                    Encoding.UTF8);
            }
        }

        var html = RenderInteractiveStudioHtml(descriptor, activeDoc, brain, canInstall: true);
        // A generated page is based at its studio's folder like a bundled one, so a deep link (/artcraft/{id}/edit/x) resolves the same.
        if (!html.Contains("<base ", StringComparison.OrdinalIgnoreCase))
        {
            html = IntoHead(html, $"\n  <base href=\"/artcraft/{descriptor.Id}/\">");
        }
        return Results.Content(html, "text/html; charset=utf-8", Encoding.UTF8);
    }

    // Puts markup first in the page's head (before any script, so the base and bridge exist when the page's modules run);
    // a page without a head gets one.
    internal static string IntoHead(string html, string markup)
    {
        if (markup.Length == 0) { return html; }
        var head = HeadTag().Match(html);
        if (head.Success) { return html.Insert(head.Index + head.Length, markup); }
        var root = HtmlTag().Match(html);
        var wrapped = "<head>" + markup + "\n</head>";
        return root.Success ? html.Insert(root.Index + root.Length, wrapped) : wrapped + html;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"<head(?:\s[^>]*)?>", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex HeadTag();

    [System.Text.RegularExpressions.GeneratedRegex(@"<html(?:\s[^>]*)?>", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex HtmlTag();

    internal static async Task<IResult> ServeStudioAssetAsync(
        string appId,
        string assetPath,
        HttpContext context,
        IWebHostEnvironment? env = null,
        CancellationToken ct = default,
        ILogger? logger = null)
    {
        var normalized = ArtCraftCatalog.NormalizeAppId(appId);
        if (!ArtCraftCatalog.TryGet(normalized, out var descriptor))
        {
            return Results.NotFound(new { error = $"Unknown ArtCraft studio '{appId}'." });
        }

        if (string.IsNullOrWhiteSpace(assetPath)
            || string.Equals(assetPath.Trim('/'), "index.html", StringComparison.OrdinalIgnoreCase))
        {
            return await ServeStudioPageAsync(descriptor.Id, context, env, ct, logger);
        }

        var bundleDir = ResolveWebRootBundleDirectory(descriptor, env);
        if (bundleDir is not null && ArtCraftBundleLayout.Resolve(bundleDir, assetPath) is { } file)
        {
            return ServeDiskAsset(file, assetPath, context);
        }

        if (context.RequestServices.GetService(typeof(IArtCraftWebBundleStore)) is IArtCraftWebBundleStore store
            && await store.OpenAssetAsync(descriptor, assetPath, context.Request.Headers.AcceptEncoding, ct).ConfigureAwait(false) is { } remoteAsset)
        {
            var contentType = ResolveContentType(assetPath);
            var headers = context.Response.Headers;
            headers.CacheControl = ArtCraftBundleLayout.CacheControl(assetPath);
            headers.XContentTypeOptions = "nosniff";
            headers.Vary = "Accept-Encoding";
            if (!string.IsNullOrWhiteSpace(remoteAsset.ContentEncoding))
            {
                headers.ContentEncoding = remoteAsset.ContentEncoding;
            }

            return Results.Stream(remoteAsset.Content, contentType);
        }

        bundleDir = await ResolveOrInstallWasmBundleDirectoryAsync(descriptor, env, ct, logger).ConfigureAwait(false);
        if (bundleDir is not null && ArtCraftBundleLayout.Resolve(bundleDir, assetPath) is { } installedFile)
        {
            return ServeDiskAsset(installedFile, assetPath, context);
        }

        if (string.Equals(assetPath.Trim('/'), "fonts/manifest.txt", StringComparison.OrdinalIgnoreCase))
        {
            return Results.Text(string.Empty, "text/plain");
        }

        // A missing file is a 404 the browser reports, never the studio page served as text/html under a .js or .wasm name;
        // only an extensionless path under the studio is a deep link into the page.
        return ArtCraftBundleLayout.IsDeepLink(assetPath)
            ? await ServeStudioPageAsync(descriptor.Id, context, env, ct, logger)
            : Results.NotFound();
    }

    private static string InjectBaseAndBridge(
        string rawHtml,
        string baseHref,
        ArtCraftAppDescriptor descriptor,
        string activeDoc,
        string? brain)
    {
        var head = new StringBuilder();
        if (!rawHtml.Contains("<base ", StringComparison.OrdinalIgnoreCase))
        {
            head.Append($"\n  <base href=\"{baseHref}\">");
        }

        if (!rawHtml.Contains("data-artcraft-vfs-bridge", StringComparison.OrdinalIgnoreCase))
        {
            head.Append('\n').Append(RenderVfsBridgeScript(descriptor, activeDoc, brain));
        }

        return IntoHead(rawHtml, head.ToString());
    }

    private static IResult ServeDiskAsset(string file, string assetPath, HttpContext context)
    {
        var contentType = ResolveContentType(file);
        var headers = context.Response.Headers;
        headers.CacheControl = ArtCraftBundleLayout.CacheControl(assetPath);
        headers.XContentTypeOptions = "nosniff";
        headers.Vary = "Accept-Encoding";
        // A sidecar written at install (or in the image) is sent as it is; the response compression middleware leaves an
        // encoded response alone. PhotoCraft's gzipped wasm parts are never re-encoded: the page inflates them itself.
        if (ArtCraftBundleLayout.Sidecar(file, context.Request.Headers.AcceptEncoding) is var (sidecar, encoding))
        {
            headers.ContentEncoding = encoding;
            return Results.File(sidecar, contentType, enableRangeProcessing: false);
        }

        return Results.File(file, contentType, enableRangeProcessing: true);
    }

    private static string ResolveContentType(string path)
        => ContentTypes.TryGetContentType(path, out var contentType) ? contentType : "application/octet-stream";

    private static async Task<string?> ResolveOrInstallWasmBundleDirectoryAsync(
        ArtCraftAppDescriptor descriptor,
        IWebHostEnvironment? env,
        CancellationToken ct,
        ILogger? logger = null)
    {
        if (ResolveWasmBundleDirectory(descriptor, env) is { } existing)
        {
            return existing;
        }

        if (string.IsNullOrWhiteSpace(descriptor.WebReleaseZipUrl))
        {
            return null;
        }

        var installed = await ArtCraftWasmBundleManager.EnsureInstalledAsync(descriptor, ct: ct, logger: logger).ConfigureAwait(false);
        return installed.Installed ? installed.DirectoryPath : null;
    }

    private static string? ResolveWebRootBundleDirectory(ArtCraftAppDescriptor descriptor, IWebHostEnvironment? env)
    {
        var webRoot = ResolveWebRoot(env);
        if (webRoot is not null)
        {
            var webRootDir = Path.Combine(webRoot, "artcraft", descriptor.Id);
            if (File.Exists(Path.Combine(webRootDir, "index.html")))
            {
                return webRootDir;
            }
        }

        return null;
    }

    private static string? ResolveWasmBundleDirectory(ArtCraftAppDescriptor descriptor, IWebHostEnvironment? env)
    {
        if (ResolveWebRootBundleDirectory(descriptor, env) is { } webRootDir)
        {
            return webRootDir;
        }

        if (!string.IsNullOrWhiteSpace(descriptor.WebReleaseVersion))
        {
            var cacheDir = Path.Combine(GetCacheRootDirectory(), $"{descriptor.Id}-{descriptor.WebReleaseVersion}");
            if (File.Exists(Path.Combine(cacheDir, "index.html")))
            {
                return cacheDir;
            }
        }

        return null;
    }

    private static string? ResolveWebRoot(IWebHostEnvironment? env)
    {
        if (env is not null)
        {
            if (!string.IsNullOrWhiteSpace(env.WebRootPath) && Directory.Exists(env.WebRootPath))
            {
                return env.WebRootPath;
            }

            if (!string.IsNullOrWhiteSpace(env.ContentRootPath))
            {
                var contentWwwRoot = Path.Combine(env.ContentRootPath, "wwwroot");
                if (Directory.Exists(contentWwwRoot))
                {
                    return contentWwwRoot;
                }
            }
        }

        var baseWwwRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        return Directory.Exists(baseWwwRoot) ? baseWwwRoot : null;
    }

    // The page's documents are files of the brain's workspace, read and saved through the hosted storage content route
    // (StorageContentHosting): the workspace item by path, its content, an upload ticket, and the person's answer when a save
    // would replace a file. brain is the brain of the person whose session opened the page; without one the page loads and
    // saves nothing.
    public static string RenderVfsBridgeScript(ArtCraftAppDescriptor d, string? activeDocument = null, string? brain = null)
    {
        ArgumentNullException.ThrowIfNull(d);
        var doc = JsonSerializer.Serialize(string.IsNullOrWhiteSpace(activeDocument) ? d.DefaultDocument : activeDocument, IntoChat.OS.Modules.Apps.WorkspacePascalJsonContext.Default.String);
        var brainJson = string.IsNullOrWhiteSpace(brain) ? "null" : "\"" + System.Text.Encodings.Web.JavaScriptEncoder.Default.Encode(brain) + "\"";
        var appId = JsonSerializer.Serialize(d.Id, IntoChat.OS.Modules.Apps.WorkspacePascalJsonContext.Default.String);
        var title = JsonSerializer.Serialize(d.Title, IntoChat.OS.Modules.Apps.WorkspacePascalJsonContext.Default.String);
        var extsJson = JsonSerializer.Serialize(d.SupportedExtensions, IntoChat.OS.Modules.Apps.WorkspacePascalJsonContext.Default.IReadOnlyListString);

        return $$"""
  <script data-artcraft-vfs-bridge="1">
    (function() {
      const appId = {{appId}};
      const title = {{title}};
      const supportedExtensions = {{extsJson}};
      const brain = {{brainJson}};
      const params = new URLSearchParams(window.location.search);
      const initialDocParam = params.get('doc');
      let activeDocument = initialDocParam || {{doc}};
      const recentsUrl = brain
        ? '/brains/' + encodeURIComponent(brain) + '/studios/' + encodeURIComponent(appId) + '/recents'
        : null;
      const mimeTypeFor = (fileName) => {
        const lower = (fileName || '').toLowerCase();
        if (lower.endsWith('.svg')) return 'image/svg+xml';
        if (lower.endsWith('.png')) return 'image/png';
        if (lower.endsWith('.jpg') || lower.endsWith('.jpeg')) return 'image/jpeg';
        if (lower.endsWith('.webp')) return 'image/webp';
        if (lower.endsWith('.json')) return 'application/json';
        return 'application/octet-stream';
      };
      const fileNameOf = (docPath) => {
        const cleaned = (docPath || '').trim().replace(/\\/g, '/').replace(/\/+$/, '');
        const idx = cleaned.lastIndexOf('/');
        return idx >= 0 ? cleaned.slice(idx + 1) : (cleaned || 'document.fig');
      };
      const dispatchSyntheticDrop = (bytes, docPath) => {
        const target = document.getElementById('figcraft_canvas') || document.querySelector('canvas') || window;
        if (!target || typeof DataTransfer !== 'function' || typeof File !== 'function') return false;
        const name = fileNameOf(docPath);
        const file = new File([bytes], name, { type: mimeTypeFor(name) });
        const dt = new DataTransfer();
        dt.items.add(file);
        const dropEvent = new DragEvent('drop', { bubbles: true, cancelable: true, dataTransfer: dt });
        target.dispatchEvent(dropEvent);
        return true;
      };
      const locate = async (path) => {
        if (!brain || typeof path !== 'string' || path.trim().length === 0) return null;
        const res = await fetch('/brains/' + encodeURIComponent(brain) + '/workspace/item?path=' + encodeURIComponent(path.trim()));
        return res.ok ? await res.json() : null;
      };
      const upload = async (found, bytes, planId) => {
        const ticket = await fetch(found.ticket + (planId ? '&planId=' + encodeURIComponent(planId) : ''), { method: 'POST' });
        if (!ticket.ok) return ticket;
        const granted = await ticket.json();
        return fetch(granted.url, { method: 'PUT', headers: { 'X-Upload': '1' }, body: bytes });
      };
      const bridge = {
        appId,
        title,
        supportedExtensions,
        getActiveDocument: () => activeDocument,
        setActiveDocument: (nextDoc) => {
          if (typeof nextDoc === 'string' && nextDoc.trim().length > 0) {
            activeDocument = nextDoc.trim();
            window.dispatchEvent(new CustomEvent('artcraft:document-changed', { detail: { appId, activeDocument } }));
          }
          return activeDocument;
        },
        getState: () => ({ appId, title, activeDocument, wasmReady: Boolean(window.wasmBindings) }),
        listRecents: async () => {
          if (!recentsUrl) return { recents: [], workspaceFiles: [], items: [] };
          const res = await fetch(recentsUrl);
          return res.ok ? await res.json() : { recents: [], workspaceFiles: [], items: [] };
        },
        recordRecent: async (docPath) => {
          if (!recentsUrl || typeof docPath !== 'string' || docPath.trim().length === 0) return null;
          const res = await fetch(recentsUrl, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ path: docPath.trim(), name: fileNameOf(docPath) })
          });
          return res.ok ? await res.json() : null;
        },
        loadArtifactBytes: async (docPath) => {
          const found = await locate(docPath || activeDocument);
          if (!found || !found.content) return null;
          const res = await fetch(found.content);
          if (!res.ok) return null;
          return new Uint8Array(await res.arrayBuffer());
        },
        openDocument: async (docPath) => {
          const targetPath = typeof docPath === 'string' && docPath.trim().length > 0 ? docPath.trim() : activeDocument;
          if (!targetPath) return false;
          bridge.setActiveDocument(targetPath);
          bridge.recordRecent(targetPath).catch(() => {});
          const bytes = await bridge.loadArtifactBytes(targetPath);
          if (!bytes) return false;
          const dropped = dispatchSyntheticDrop(bytes, targetPath);
          window.dispatchEvent(new CustomEvent('artcraft:document-opened', {
            detail: { appId, activeDocument: targetPath, byteLength: bytes.byteLength, dropped }
          }));
          return dropped;
        },
        openWorkspacePicker: async () => {
          if (!brain) return;
          const existing = document.getElementById('artcraft-vfs-picker');
          if (existing) existing.remove();
          const data = await bridge.listRecents();
          const items = Array.isArray(data.items) ? data.items : [];
          const overlay = document.createElement('div');
          overlay.id = 'artcraft-vfs-picker';
          overlay.style.cssText = 'position:fixed;inset:0;z-index:2147483647;background:rgba(11,14,20,0.76);display:grid;place-items:center;font-family:Inter,system-ui,sans-serif;color:#f3f4f6';
          const panel = document.createElement('div');
          panel.style.cssText = 'width:min(480px,92vw);max-height:75vh;overflow:auto;background:#161c2a;border:1px solid #242e42;border-radius:12px;padding:18px;box-shadow:0 20px 50px rgba(0,0,0,0.5)';
          const header = document.createElement('div');
          header.style.cssText = 'display:flex;justify-content:space-between;align-items:center;margin-bottom:12px';
          const heading = document.createElement('strong');
          heading.textContent = title + ' — Workspace & Recents';
          const closeBtn = document.createElement('button');
          closeBtn.type = 'button';
          closeBtn.textContent = 'Close';
          closeBtn.style.cssText = 'background:#242e42;color:#f3f4f6;border:none;border-radius:6px;padding:4px 10px;cursor:pointer';
          closeBtn.onclick = () => overlay.remove();
          header.append(heading, closeBtn);
          panel.append(header);
          if (items.length === 0) {
            const empty = document.createElement('div');
            empty.style.cssText = 'font-size:13px;color:#9aa7bd;padding:12px 0';
            empty.textContent = 'No matching workspace or recent files found.';
            panel.append(empty);
          } else {
            for (const item of items) {
              const row = document.createElement('button');
              row.type = 'button';
              row.style.cssText = 'width:100%;text-align:left;display:flex;justify-content:space-between;align-items:center;gap:8px;padding:10px 12px;margin-bottom:6px;background:#0e131d;color:#f3f4f6;border:1px solid #242e42;border-radius:8px;cursor:pointer';
              const label = document.createElement('span');
              label.textContent = item.name || item.path;
              const badge = document.createElement('span');
              badge.style.cssText = 'font-size:11px;color:#9aa7bd';
              badge.textContent = item.source === 'recent' ? 'Recent' : 'Workspace';
              row.append(label, badge);
              row.onclick = async () => {
                overlay.remove();
                await bridge.openDocument(item.path);
              };
              panel.append(row);
            }
          }
          overlay.onclick = (ev) => { if (ev.target === overlay) overlay.remove(); };
          overlay.append(panel);
          document.body.append(overlay);
        },
        saveArtifactBytes: async (bytes, docPath) => {
          const found = await locate(docPath || activeDocument);
          if (!found) return null;
          let res = await upload(found, bytes, null);
          if (res.status === 409) {
            // The file is there: it is replaced only when the person says so.
            const parked = await res.json();
            if (!window.confirm('Replace ' + found.name + ' in your workspace?')) return null;
            const answered = await fetch(found.overwrites + encodeURIComponent(parked.planId), {
              method: 'POST',
              headers: { 'Content-Type': 'application/json' },
              body: JSON.stringify({ approve: true })
            });
            if (!answered.ok) return null;
            res = await upload(found, bytes, parked.planId);
          }
          return res.ok ? { path: found.path, name: found.name } : null;
        },
        runCommand: (cmd, cmdParams) => {
          window.dispatchEvent(new CustomEvent('artcraft:command', { detail: { appId, cmd, params: cmdParams, activeDocument } }));
          return { ok: true, appId, cmd, activeDocument };
        }
      };
      window[appId] = bridge;
      window.artcraftStudio = bridge;
      window.addEventListener('message', (event) => {
        const data = event && event.data;
        if (!data || typeof data !== 'object') return;
        if (data.type === 'artcraft:open' && typeof data.document === 'string') {
          bridge.openDocument(data.document).catch(() => {});
        } else if (data.type === 'artcraft:open-picker') {
          bridge.openWorkspacePicker().catch(() => {});
        } else if (data.type === 'artcraft:command') {
          bridge.runCommand(data.command, data.params);
        }
      });
      if (brain && initialDocParam && initialDocParam.trim().length > 0) {
        const docToOpen = initialDocParam.trim();
        let booted = false;
        const tryOpenOnCanvas = () => {
          if (booted) return true;
          const canvas = document.getElementById('figcraft_canvas') || document.querySelector('canvas');
          if (!canvas) return false;
          booted = true;
          setTimeout(() => { bridge.openDocument(docToOpen).catch(() => {}); }, 250);
          return true;
        };
        const startCanvasWatch = () => {
          if (tryOpenOnCanvas()) return;
          const observer = new MutationObserver(() => {
            if (tryOpenOnCanvas()) observer.disconnect();
          });
          if (document.body) {
            observer.observe(document.body, { childList: true, subtree: true });
          }
          setTimeout(() => {
            observer.disconnect();
            if (!booted) {
              booted = true;
              bridge.openDocument(docToOpen).catch(() => {});
            }
          }, 10000);
        };
        if (document.readyState === 'loading') {
          document.addEventListener('DOMContentLoaded', startCanvasWatch, { once: true });
        } else {
          startCanvasWatch();
        }
      }
      if (brain && typeof EventSource === 'function') {
        try {
          const sseUrl = '/brains/' + encodeURIComponent(brain) + '/studios/' + encodeURIComponent(appId) + '/events';
          const source = new EventSource(sseUrl);
          source.addEventListener('studio-document-updated', async (ev) => {
            try {
              const payload = JSON.parse(ev.data || '{}');
              const nextDoc = payload.documentPath || activeDocument;
              if (typeof nextDoc === 'string' && nextDoc.trim().length > 0) {
                activeDocument = nextDoc.trim();
              }
              const bytes = await bridge.loadArtifactBytes(activeDocument);
              window.dispatchEvent(new CustomEvent('artcraft:document-reloaded', {
                detail: { appId, activeDocument, revision: payload.revision, byteLength: bytes ? bytes.byteLength : 0 }
              }));
            } catch (_) { /* ignore transient reload parse errors */ }
          });
          bridge.eventSource = source;
        } catch (_) { /* ignore EventSource init errors */ }
      }
    })();
  </script>
""";
    }

    public static string RenderInteractiveStudioHtml(ArtCraftAppDescriptor d, string? activeDocument = null, string? brain = null, bool canInstall = true)
    {
        ArgumentNullException.ThrowIfNull(d);
        if (string.Equals(d.Id, ArtCraftCatalog.HubId, StringComparison.OrdinalIgnoreCase))
        {
            return RenderArtCraftHubHtml(d, activeDocument, brain);
        }

        if (string.IsNullOrWhiteSpace(d.WebReleaseZipUrl))
        {
            return ArtCraftSceneStudio.Render(d, activeDocument, RenderVfsBridgeScript(d, activeDocument, brain));
        }

        var doc = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(activeDocument) ? d.DefaultDocument : activeDocument);
        var outDoc = WebUtility.HtmlEncode(d.DefaultOutputDocument);
        var title = WebUtility.HtmlEncode(d.Title);
        var subtitle = WebUtility.HtmlEncode(d.Subtitle);
        var description = WebUtility.HtmlEncode(d.Description);
        var accent = WebUtility.HtmlEncode(d.AccentHex);
        var cmdId = WebUtility.HtmlEncode(d.DefaultCommandId);
        var cliBin = WebUtility.HtmlEncode(d.CliBinary);
        var paramsJson = WebUtility.HtmlEncode(d.DefaultParametersJson);
        var bridgeScript = RenderVfsBridgeScript(d, activeDocument, brain);
        var autoBootFlag = canInstall ? "true" : "false";
        var installDisplay = canInstall ? "inline-block" : "none";
        var unavailable = canInstall ? "" : $"{title} v{WebUtility.HtmlEncode(d.WebReleaseVersion)} is not bundled on this server yet.";

        return $$"""
<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1" />
  <title>{{title}} — ArtCraft Studio</title>
{{bridgeScript}}
  <style>
    @keyframes spin { to { transform: rotate(360deg); } }
    .spinner { width: 16px; height: 16px; border: 2px solid rgba(255,255,255,0.2); border-top-color: {{accent}}; border-radius: 50%; animation: spin 0.8s linear infinite; display: inline-block; }
  </style>
</head>
<body style="margin:0;background:#0b0e14;color:#f3f4f6;font-family:Inter,system-ui,sans-serif;min-height:100vh;display:grid;place-items:center">
  <main data-artcraft-app="{{d.Id}}" style="max-width:640px;width:90%;padding:28px;background:#161c2a;border:1px solid #242e42;border-radius:14px">
    <header style="border-left:3px solid {{accent}};padding-left:12px;margin-bottom:14px">
      <strong style="font-size:18px">{{title}}</strong> · <span style="color:#9aa7bd">{{subtitle}}</span>
      <div id="active-doc" style="font-family:monospace;font-size:12px;color:#9ca3af;margin-top:4px">{{doc}}</div>
    </header>
    <p style="font-size:13.5px;color:#9aa7bd;margin-bottom:16px;line-height:1.55">{{description}}</p>
    <div style="display:flex;gap:10px;align-items:center;margin-bottom:16px">
      <button id="install-wasm-btn" style="display:{{installDisplay}};background:{{accent}};color:#0b0e14;border:none;border-radius:8px;padding:10px 16px;font-weight:700;cursor:pointer">Download &amp; Launch WASM Studio</button>
      <span id="install-spinner" class="spinner" style="display:none"></span>
      <span id="install-status" style="font-size:12.5px;color:#9aa7bd">{{unavailable}}</span>
    </div>
    <pre style="padding:10px;background:#0e131d;border:1px solid #242e42;border-radius:8px;font-size:11px;overflow:auto;color:#60a5fa">{{cliBin}} run {{doc}} --cmd {{cmdId}} --params '{{paramsJson}}' --out {{outDoc}}</pre>
  </main>
  <script>
    (function() {
      const btn = document.getElementById('install-wasm-btn');
      const status = document.getElementById('install-status');
      const spinner = document.getElementById('install-spinner');
      const autoBoot = {{autoBootFlag}};
      if (!btn || !autoBoot) return;
      async function installAndLaunch() {
        btn.disabled = true;
        if (spinner) spinner.style.display = 'inline-block';
        status.textContent = 'Downloading {{title}} WASM bundle...';
        try {
          const res = await fetch('/artcraft/{{d.Id}}/install', { method: 'POST' });
          if (res.ok) {
            status.textContent = 'Installed! Launching {{title}}...';
            window.location.reload();
          } else {
            const body = await res.json().catch(() => ({}));
            status.textContent = body.detail || ('Install failed (HTTP ' + res.status + ')');
            if (spinner) spinner.style.display = 'none';
            btn.disabled = false;
          }
        } catch (err) {
          status.textContent = 'Install error: ' + err;
          if (spinner) spinner.style.display = 'none';
          btn.disabled = false;
        }
      }
      btn.addEventListener('click', installAndLaunch);
      if (autoBoot) {
        installAndLaunch();
      }
    })();
  </script>
</body>
</html>
""";
    }

    private static string RenderArtCraftHubHtml(ArtCraftAppDescriptor hub, string? activeDocument, string? brain)
    {
        var bridgeScript = RenderVfsBridgeScript(hub, activeDocument, brain);
        var cards = new StringBuilder();
        foreach (var app in ArtCraftCatalog.All)
        {
            if (string.Equals(app.Id, ArtCraftCatalog.HubId, StringComparison.OrdinalIgnoreCase)) { continue; }
            var title = WebUtility.HtmlEncode(app.Title);
            var sub = WebUtility.HtmlEncode(app.Subtitle);
            var accent = WebUtility.HtmlEncode(app.AccentHex);
            var exts = WebUtility.HtmlEncode(string.Join(" ", app.SupportedExtensions.Take(4)));
            var badge = !string.IsNullOrWhiteSpace(app.WebReleaseVersion)
                ? $"WASM v{WebUtility.HtmlEncode(app.WebReleaseVersion)}"
                : "MCP / CLI";
            cards.Append($$"""
              <a href="/artcraft/{{app.Id}}/index.html" style="text-decoration:none;color:inherit;background:#161c2a;border:1px solid #242e42;border-top:3px solid {{accent}};border-radius:12px;padding:16px;display:flex;flex-direction:column;gap:6px;transition:transform 0.15s ease,border-color 0.15s ease">
                <div style="display:flex;justify-content:space-between;align-items:center">
                  <strong style="font-size:15px">{{title}}</strong>
                  <span style="font-size:11px;padding:2px 8px;border-radius:999px;background:rgba(255,255,255,0.06);color:{{accent}};font-weight:600">{{badge}}</span>
                </div>
                <div style="font-size:12.5px;color:#9aa7bd">{{sub}}</div>
                <div style="font-family:monospace;font-size:11px;color:#6f7d95;margin-top:auto">{{exts}}</div>
              </a>
            """);
        }

        // Every extension a studio reads, to that studio (the first studio that lists it, as ArtCraftCatalog.FindByExtension routes).
        var routes = JsonSerializer.Serialize(
            ArtCraftCatalog.All
                .Where(static app => app.Id != ArtCraftCatalog.HubId)
                .SelectMany(static app => app.SupportedExtensions.Select(ext => (ext: ext.ToLowerInvariant(), app)))
                .GroupBy(static pair => pair.ext)
                .ToDictionary(static group => group.Key, static group => new IntoChat.OS.Modules.Apps.ArtCraftRouteTargetWire(group.First().app.Id, group.First().app.Title)),
            IntoChat.OS.Modules.Apps.WorkspacePascalJsonContext.Default.DictionaryStringArtCraftRouteTargetWire);

        return $$"""
<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1" />
  <title>ArtCraft — Creative &amp; Productivity Suite</title>
{{bridgeScript}}
</head>
<body data-artcraft-app="{{hub.Id}}" style="margin:0;background:#0b0e14;color:#e6ecf5;font-family:Inter,system-ui,sans-serif;min-height:100vh;padding:28px 32px;box-sizing:border-box">
  <header style="margin-bottom:22px">
    <h1 style="margin:0 0 6px;font-size:22px;letter-spacing:-0.02em">ArtCraft Suite</h1>
    <p style="margin:0;font-size:13.5px;color:#9aa7bd">{{ArtCraftCatalog.All.Count}} studios in one suite. Open a file and the hub hands it to the studio that reads its extension, or pick a studio.</p>
    <form id="artcraft-router" style="display:flex;gap:8px;margin-top:14px;max-width:640px">
      <input id="artcraft-doc" name="doc" placeholder="/work/poster.psd, /work/cut.mp4, /work/model.step" autocomplete="off"
        style="flex:1;padding:10px 12px;border-radius:8px;border:1px solid #242e42;background:#0e131d;color:#e6ecf5;font:13px Inter,system-ui,sans-serif;font-variant-numeric:tabular-nums">
      <button type="submit" style="padding:10px 16px;border-radius:8px;border:none;background:#e87a48;color:#fff;font-weight:700;cursor:pointer">Open</button>
    </form>
    <div id="artcraft-route" role="status" style="font-size:12.5px;color:#9aa7bd;margin-top:8px;min-height:18px"></div>
  </header>
  <section style="display:grid;grid-template-columns:repeat(auto-fill,minmax(240px,1fr));gap:14px">
    {{cards}}
  </section>
  <script>
    (function() {
      const routes = {{routes}};
      const form = document.getElementById('artcraft-router');
      const input = document.getElementById('artcraft-doc');
      const status = document.getElementById('artcraft-route');
      const studioFor = (path) => {
        const dot = path.lastIndexOf('.');
        return dot < 0 ? null : routes[path.slice(dot).toLowerCase()] || null;
      };
      input.addEventListener('input', () => {
        const studio = studioFor(input.value.trim());
        status.textContent = studio ? 'Opens in ' + studio.title : (input.value.trim() ? 'No studio reads this extension.' : '');
      });
      form.addEventListener('submit', (event) => {
        event.preventDefault();
        const doc = input.value.trim();
        const studio = studioFor(doc);
        if (!studio) { status.textContent = 'No studio reads this extension.'; return; }
        window.location.href = '/artcraft/' + studio.id + '/?doc=' + encodeURIComponent(doc);
      });
    })();
  </script>
</body>
</html>
""";
    }
}
