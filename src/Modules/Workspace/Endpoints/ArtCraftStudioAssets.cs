using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Storage;
using IntoChat.OS.Modules.ArtCraft;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

internal static partial class ArtCraftStudioAssets
{
    private static readonly FileExtensionContentTypeProvider ContentTypes = CreateContentTypeProvider();

    private static FileExtensionContentTypeProvider CreateContentTypeProvider()
    {
        var p = new FileExtensionContentTypeProvider();
        p.Mappings[".wasm"] = "application/wasm";
        p.Mappings[".js"] = "text/javascript; charset=utf-8";
        p.Mappings[".mjs"] = "text/javascript; charset=utf-8";
        p.Mappings[".html"] = "text/html; charset=utf-8";
        p.Mappings[".css"] = "text/css; charset=utf-8";
        p.Mappings[".svg"] = "image/svg+xml";
        p.Mappings[".ico"] = "image/x-icon";
        p.Mappings[".png"] = "image/png";
        p.Mappings[".json"] = "application/json; charset=utf-8";
        return p;
    }

    public static TimeProvider ClockOf(HttpContext? context)
        => context?.RequestServices.GetService(typeof(TimeProvider)) as TimeProvider ?? TimeProvider.System;

    public static async Task<IResult> GetStudioRecentsAsync(string brain, string studioId, HttpContext context, StudioRecentsStore store, CancellationToken ct)
    {
        if (!TryResolveRequest(brain, studioId, out var descriptor, out var error)) { return error!; }
        var recents = store.List(brain, descriptor.Id);
        var workspaceFiles = await ListWorkspaceStudioFilesAsync(brain, descriptor, context, ct).ConfigureAwait(false);
        var merged = MergeRecents(recents, workspaceFiles);
        return TypedResults.Json(new StudioRecentsResponse(brain, descriptor.Id, recents, workspaceFiles, merged), WorkspaceJsonContext.Default.StudioRecentsResponse);
    }

    public static async Task<IResult> RecordStudioRecentAsync(string brain, string studioId, HttpContext context, StudioRecentsStore store, CancellationToken ct)
    {
        if (!TryResolveRequest(brain, studioId, out var descriptor, out var error)) { return error!; }
        StudioRecordRecentRequest? payload;
        try { payload = await JsonSerializer.DeserializeAsync(context.Request.Body, WorkspaceJsonContext.Default.StudioRecordRecentRequest, ct).ConfigureAwait(false); }
        catch (JsonException) { return EndpointErrorResults.Error(StatusCodes.Status400BadRequest, "Invalid JSON payload."); }
        if (string.IsNullOrWhiteSpace(payload?.Path)) { return EndpointErrorResults.Error(StatusCodes.Status400BadRequest, "Document path is required."); }

        var normalizedPath = payload.Path.Trim();
        var fileName = !string.IsNullOrWhiteSpace(payload.Name) ? payload.Name.Trim() : Path.GetFileName(normalizedPath.TrimEnd('/'));
        var entry = store.Record(brain, descriptor.Id, normalizedPath, string.IsNullOrWhiteSpace(fileName) ? normalizedPath : fileName, ClockOf(context).GetUtcNow());
        var recents = store.List(brain, descriptor.Id);
        return TypedResults.Json(new StudioRecordRecentResponse(true, brain, descriptor.Id, entry, recents), WorkspaceJsonContext.Default.StudioRecordRecentResponse);
    }

    private static bool TryResolveRequest(string brain, string studioId, out ArtCraftAppDescriptor descriptor, out IResult? error)
    {
        var normalized = ArtCraftCatalog.NormalizeAppId(studioId);
        if (!ArtCraftCatalog.TryGet(normalized, out descriptor))
        {
            error = EndpointErrorResults.Error(StatusCodes.Status404NotFound, $"Unknown ArtCraft studio '{studioId}'.");
            return false;
        }
        if (string.IsNullOrWhiteSpace(brain))
        {
            error = EndpointErrorResults.Error(StatusCodes.Status400BadRequest, "Brain identifier is required.");
            return false;
        }
        error = null;
        return true;
    }

    private static List<StudioRecentEntry> MergeRecents(IReadOnlyList<StudioRecentEntry> recents, IReadOnlyList<StudioRecentEntry> workspaceFiles)
    {
        var merged = new List<StudioRecentEntry>(recents.Count + workspaceFiles.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in recents.Concat(workspaceFiles))
        {
            if (seen.Add(entry.Path)) { merged.Add(entry); }
        }
        return merged;
    }

    private static async Task<IReadOnlyList<StudioRecentEntry>> ListWorkspaceStudioFilesAsync(string brain, ArtCraftAppDescriptor descriptor, HttpContext context, CancellationToken ct)
    {
        if (context.RequestServices.GetService(typeof(ICapabilityBroker)) is not ICapabilityBroker broker) { return []; }
        var logger = context.RequestServices.GetService(typeof(ILoggerFactory)) is ILoggerFactory lf ? lf.CreateLogger(typeof(ArtCraftStudioAssets)) : null;
        try
        {
            return await WalkStudioFilesAsync(broker, new BrainId(brain), descriptor, ClockOf(context).GetUtcNow(), ct).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (logger is not null) { WarnWorkspaceFilesRead(logger, error, brain); }
            return [];
        }
    }

    private static async Task<IReadOnlyList<StudioRecentEntry>> WalkStudioFilesAsync(ICapabilityBroker broker, BrainId brainId, ArtCraftAppDescriptor descriptor, DateTimeOffset now, CancellationToken ct)
    {
        var storage = await new BrainWorkspaceFiles(broker, brainId).Storage(ct).ConfigureAwait(false);
        var roots = await storage.Roots(ct).ConfigureAwait(false);
        if (roots.Count == 0) { return []; }
        var allowed = new HashSet<string>(descriptor.SupportedExtensions, StringComparer.OrdinalIgnoreCase);
        var discovered = new List<StudioRecentEntry>();
        var queue = new Queue<(ItemId FolderId, string Prefix, int Depth)>([(roots[0].Id, "", 0)]);
        while (queue.Count > 0 && discovered.Count < 50)
        {
            var (folderId, prefix, depth) = queue.Dequeue();
            var page = await storage.List(folderId, new ListQuery(PageSize: 100), ct).ConfigureAwait(false);
            CollectPageItems(page.Items, prefix, depth, allowed, now, queue, discovered);
        }
        return discovered;
    }

    private static void CollectPageItems(IReadOnlyList<Item> items, string prefix, int depth, HashSet<string> allowed, DateTimeOffset now, Queue<(ItemId, string, int)> queue, List<StudioRecentEntry> discovered)
    {
        foreach (var item in items)
        {
            if (discovered.Count >= 50) { break; }
            var relative = string.IsNullOrEmpty(prefix) ? item.Name : $"{prefix}/{item.Name}";
            if (item.Kind == ItemKind.Folder && depth < 2) { queue.Enqueue((item.Id, relative, depth + 1)); }
            else if (item.Kind == ItemKind.File && (allowed.Count == 0 || allowed.Contains(Path.GetExtension(item.Name))))
            {
                discovered.Add(new StudioRecentEntry("/work/" + relative, item.Name, "workspace", now));
            }
        }
    }

    public static IResult ServeDiskAsset(string file, string assetPath, HttpContext context)
    {
        var contentType = ResolveContentType(file);
        var headers = context.Response.Headers;
        headers.CacheControl = ArtCraftBundleLayout.CacheControl(assetPath);
        headers.XContentTypeOptions = "nosniff";
        headers.Vary = "Accept-Encoding";
        if (ArtCraftBundleLayout.Sidecar(file, context.Request.Headers.AcceptEncoding) is var (sidecar, encoding))
        {
            headers.ContentEncoding = encoding;
            return Results.File(sidecar, contentType, enableRangeProcessing: false);
        }
        return Results.File(file, contentType, enableRangeProcessing: true);
    }

    public static string ResolveContentType(string path)
        => ContentTypes.TryGetContentType(path, out var contentType) ? contentType : "application/octet-stream";

    public static async Task<string?> ResolveOrInstallWasmBundleDirectoryAsync(ArtCraftAppDescriptor descriptor, IWebHostEnvironment? env, CancellationToken ct, ILogger? logger = null)
    {
        if (ResolveWasmBundleDirectory(descriptor, env) is { } existing) { return existing; }
        if (string.IsNullOrWhiteSpace(descriptor.WebReleaseZipUrl)) { return null; }
        var installed = await ArtCraftWasmBundleManager.EnsureInstalledAsync(descriptor, ct: ct, logger: logger).ConfigureAwait(false);
        return installed.Installed ? installed.DirectoryPath : null;
    }

    public static string? ResolveWebRootBundleDirectory(ArtCraftAppDescriptor descriptor, IWebHostEnvironment? env)
    {
        var webRoot = ResolveWebRoot(env);
        if (webRoot is null) { return null; }
        var dir = Path.Combine(webRoot, "artcraft", descriptor.Id);
        return File.Exists(Path.Combine(dir, "index.html")) ? dir : null;
    }

    private static string? ResolveWasmBundleDirectory(ArtCraftAppDescriptor descriptor, IWebHostEnvironment? env)
    {
        if (ResolveWebRootBundleDirectory(descriptor, env) is { } webRootDir) { return webRootDir; }
        if (string.IsNullOrWhiteSpace(descriptor.WebReleaseVersion)) { return null; }
        var cacheDir = Path.Combine(ArtCraftWasmBundleManager.GetCacheRootDirectory(), $"{descriptor.Id}-{descriptor.WebReleaseVersion}");
        return File.Exists(Path.Combine(cacheDir, "index.html")) ? cacheDir : null;
    }

    private static string? ResolveWebRoot(IWebHostEnvironment? env)
    {
        if (env is not null)
        {
            if (!string.IsNullOrWhiteSpace(env.WebRootPath) && Directory.Exists(env.WebRootPath)) { return env.WebRootPath; }
            if (!string.IsNullOrWhiteSpace(env.ContentRootPath))
            {
                var contentWwwRoot = Path.Combine(env.ContentRootPath, "wwwroot");
                if (Directory.Exists(contentWwwRoot)) { return contentWwwRoot; }
            }
        }
        var baseWwwRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        return Directory.Exists(baseWwwRoot) ? baseWwwRoot : null;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to enumerate workspace studio files for {Brain}.")]
    private static partial void WarnWorkspaceFilesRead(ILogger logger, Exception exception, string brain);
}
