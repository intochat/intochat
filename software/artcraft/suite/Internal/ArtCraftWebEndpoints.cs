using System.Net;
using System.Text;
using System.Text.Json;
using ArtCraft.Software.Suite.Contracts;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Cas;
using IntoChat.Sdk.Storage.Confinement;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace ArtCraft.Software.Suite.Internal;

internal static class ArtCraftWebEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/artcraft/intochat-fs-shim.js", (HttpContext ctx) =>
        {
            ctx.Response.Headers["Cache-Control"] = "no-cache";
            ctx.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.Content(BuildFsShimScript(), "text/javascript; charset=utf-8");
        }).AllowAnonymous();

        app.MapGet("/artcraft/{studioId}", (string studioId) =>
            ArtCraftCatalog.IsArtCraftStudio(studioId)
                ? Results.Redirect($"/artcraft/{studioId.Trim().ToLowerInvariant()}/host.html")
                : Results.NotFound()).AllowAnonymous();

        app.MapGet("/artcraft/{studioId}/host.html", (string studioId, HttpContext ctx) =>
        {
            var desc = ArtCraftCatalog.Find(studioId);
            if (desc is null || string.Equals(desc.Id, "artcraft", StringComparison.OrdinalIgnoreCase))
            {
                return Results.NotFound();
            }

            var hasWasmBundle = ArtCraftCatalog.ResolveStudioWebDir(desc.Id) is not null;
            ctx.Response.Headers["Cache-Control"] = "no-cache";
            ctx.Response.Headers["Cross-Origin-Opener-Policy"] = "same-origin";
            ctx.Response.Headers["Cross-Origin-Embedder-Policy"] = "require-corp";
            ctx.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
            return Results.Content(BuildHostWrapperHtml(desc.Id, desc.Title, hasWasmBundle), "text/html; charset=utf-8");
        }).AllowAnonymous();

        app.MapGet("/artcraft/{studioId}/bridge", async (
            string studioId,
            string? brain,
            HttpContext ctx,
            StudioBridgeHub hub) =>
        {
            var desc = ArtCraftCatalog.Find(studioId);
            if (desc is null || !ctx.WebSockets.IsWebSocketRequest)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            var remoteIp = ctx.Connection.RemoteIpAddress;
            var isLoopback = remoteIp is null || IPAddress.IsLoopback(remoteIp);
            if (!isLoopback && ctx.User.Identity?.IsAuthenticated != true)
            {
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            var brainId = new BrainId(string.IsNullOrWhiteSpace(brain) ? "owner" : brain.Trim());
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
            await hub.AcceptWebSocketAsync(brainId, desc.Id, socket, ctx.RequestAborted).ConfigureAwait(false);
        }).AllowAnonymous();

        app.MapGet("/artcraft/{studioId}/{**asset}", (string studioId, string? asset, HttpContext ctx) =>
        {
            var root = ArtCraftCatalog.ResolveStudioWebDir(studioId);
            if (root is null)
            {
                return Results.NotFound();
            }

            var rel = NormalizeStudioAssetRelPath(asset);
            var full = ResolveStudioAssetPath(root, rel);
            if (full is null)
            {
                return Results.BadRequest();
            }

            ctx.Response.Headers["Cross-Origin-Opener-Policy"] = "same-origin";
            ctx.Response.Headers["Cross-Origin-Embedder-Policy"] = "require-corp";
            ctx.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers["Cache-Control"] = ShouldRevalidateAsset(rel)
                ? "no-cache"
                : "public, max-age=31536000, immutable";

            var contentType = ResolveContentType(rel);
            if (rel.Equals("index.html", StringComparison.OrdinalIgnoreCase) && File.Exists(full))
            {
                var html = File.ReadAllText(full, Encoding.UTF8);
                var shimTag = """<script src="/artcraft/intochat-fs-shim.js"></script>""";
                if (!html.Contains("/artcraft/intochat-fs-shim.js", StringComparison.Ordinal))
                {
                    var headIdx = html.IndexOf("<head>", StringComparison.OrdinalIgnoreCase);
                    html = headIdx >= 0
                        ? html.Insert(headIdx + "<head>".Length, "\n  " + shimTag)
                        : shimTag + "\n" + html;
                }

                return Results.Content(html, "text/html; charset=utf-8");
            }

            var acceptBr = ctx.Request.Headers.AcceptEncoding.ToString().Contains("br", StringComparison.OrdinalIgnoreCase);
            if (acceptBr && File.Exists(full + ".br"))
            {
                ctx.Response.Headers.Vary = "Accept-Encoding";
                ctx.Response.Headers.ContentEncoding = "br";
                return Results.File(full + ".br", contentType);
            }

            return File.Exists(full) ? Results.File(full, contentType) : Results.NotFound();
        }).AllowAnonymous();

        app.MapGet("/api/artcraft/leased-file", async (
            string studio,
            string path,
            string? brain,
            INeuronProxies proxies,
            IStorageMounts storageMounts,
            ILocalFolderLeaseBroker? leaseBroker,
            CancellationToken ct) =>
        {
            var desc = ArtCraftCatalog.Find(studio);
            if (desc is null || string.IsNullOrWhiteSpace(path) || IsPathDenied(path))
            {
                return Results.BadRequest();
            }

            var brainId = new BrainId(string.IsNullOrWhiteSpace(brain) ? "owner" : brain.Trim());
            byte[]? bytes = null;
            var trimmed = path.Trim();
            if (TryParseStorageUri(trimmed, out var mountLabel, out var storageRelPath))
            {
                if (string.Equals(mountLabel, "local", StringComparison.OrdinalIgnoreCase) && Path.IsPathRooted(storageRelPath))
                {
                    trimmed = storageRelPath;
                }
                else
                {
                    var storage = await TryResolveStorageMountAsync(storageMounts, brainId, mountLabel, ct).ConfigureAwait(false);
                    if (storage is not null)
                    {
                        var item = await storage.ResolvePath(ArtCraftCatalog.NormalizeRelativePath(storageRelPath), ct).ConfigureAwait(false);
                        if (item is { Kind: ItemKind.File })
                        {
                            var content = await storage.Read(item.Id, new ByteRange(0, 64 * 1024 * 1024), ct).ConfigureAwait(false);
                            bytes = content.Bytes.ToArray();
                        }
                    }
                }
            }

            if (bytes is null && Path.IsPathRooted(trimmed))
            {
                string full;
                if (leaseBroker is not null)
                {
                    try
                    {
                        full = await leaseBroker.AuthorizePathAsync(brainId, null, trimmed, writeAccess: false, ct).ConfigureAwait(false);
                    }
                    catch (ConfinementDenied)
                    {
                        var folder = Path.GetDirectoryName(Path.GetFullPath(trimmed)) ?? trimmed;
                        return Results.Json(
                            new ArtCraftLeaseErrorResponse("lease_required", folder, $"Folder '{folder}' has not been leased yet."),
                            ArtCraftBridgeJsonContext.Default.ArtCraftLeaseErrorResponse,
                            statusCode: StatusCodes.Status403Forbidden);
                    }
                }
                else
                {
                    full = Path.GetFullPath(trimmed);
                }

                if (File.Exists(full))
                {
                    bytes = await File.ReadAllBytesAsync(full, ct).ConfigureAwait(false);
                }
            }
            else if (bytes is null && !trimmed.StartsWith("storage://", StringComparison.OrdinalIgnoreCase))
            {
                var storage = await storageMounts.TryGetWorkspaceAsync(brainId, ct).ConfigureAwait(false);
                if (storage is not null)
                {
                    var item = await storage.ResolvePath(ArtCraftCatalog.NormalizeRelativePath(trimmed), ct).ConfigureAwait(false);
                    if (item is { Kind: ItemKind.File })
                    {
                        var content = await storage.Read(item.Id, new ByteRange(0, 64 * 1024 * 1024), ct).ConfigureAwait(false);
                        bytes = content.Bytes.ToArray();
                    }
                }
            }

            if (bytes is null)
            {
                return Results.NotFound();
            }

            var neuron = proxies.Get<IArtCraftStudio>(new NeuronId(brainId, IArtCraftStudio.TypeName, desc.Id));
            var openUri = trimmed.StartsWith("storage://", StringComparison.OrdinalIgnoreCase)
                ? trimmed
                : $"storage://local/{trimmed.Replace('\\', '/')}";
            _ = await neuron.OpenDocumentAsync(new StorageRef(new StorageUri(openUri)), ct).ConfigureAwait(false);
            return Results.File(bytes, ResolveContentType(trimmed), Path.GetFileName(trimmed));
        }).RequireAuthorization("IntoChatOS.Policy");

        app.MapPut("/api/artcraft/leased-file", async (
            string studio,
            string path,
            string? saveId,
            bool? saveAs,
            string? brain,
            HttpContext httpContext,
            INeuronProxies proxies,
            IStorageMounts storageMounts,
            IFastCdcInformationStore casStore,
            ILocalFolderLeaseBroker? leaseBroker,
            CancellationToken ct) =>
        {
            if (httpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodyLimit)
            {
                bodyLimit.MaxRequestBodySize = 256L * 1024 * 1024;
            }

            var desc = ArtCraftCatalog.Find(studio);
            if (desc is null || string.IsNullOrWhiteSpace(path) || IsPathDenied(path))
            {
                return Results.BadRequest();
            }

            var brainId = new BrainId(string.IsNullOrWhiteSpace(brain) ? "owner" : brain.Trim());
            var trimmed = path.Trim();
            var isStorageUri = TryParseStorageUri(trimmed, out var mountLabel, out var storageRelPath);
            if (isStorageUri && string.Equals(mountLabel, "local", StringComparison.OrdinalIgnoreCase) && Path.IsPathRooted(storageRelPath))
            {
                trimmed = storageRelPath;
                isStorageUri = false;
            }

            if (isStorageUri)
            {
                var storage = await TryResolveStorageMountAsync(storageMounts, brainId, mountLabel, ct).ConfigureAwait(false);
                if (storage is null)
                {
                    return Results.NotFound();
                }

                var normalizedRel = ArtCraftCatalog.NormalizeRelativePath(storageRelPath);
                var fileName = Path.GetFileName(normalizedRel);
                if (string.IsNullOrWhiteSpace(fileName))
                {
                    return Results.BadRequest();
                }

                using var ms = new MemoryStream();
                await httpContext.Request.Body.CopyToAsync(ms, ct).ConfigureAwait(false);
                var bytes = ms.ToArray();

                string? rollbackCid = null;
                var existing = await storage.ResolvePath(normalizedRel, ct).ConfigureAwait(false);
                if (existing is { Kind: ItemKind.File })
                {
                    var prev = await storage.Read(existing.Id, null, ct).ConfigureAwait(false);
                    var rollback = await casStore.PutAsync(prev.Bytes, "application/octet-stream", ct).ConfigureAwait(false);
                    rollbackCid = rollback.Manifest.RootCid.Value;
                }

                var roots = await storage.Roots(ct).ConfigureAwait(false);
                var targetFolder = roots.Count > 0 ? roots[0].Id : new ItemId(string.Empty);
                _ = await storage.Write(WritePlan.WriteFile(targetFolder, fileName, bytes, ConflictPolicy.Overwrite), ct).ConfigureAwait(false);

                var putResult = await casStore.PutAsync(bytes, "application/octet-stream", ct).ConfigureAwait(false);
                var neuron = proxies.Get<IArtCraftStudio>(new NeuronId(brainId, IArtCraftStudio.TypeName, desc.Id));
                var result = await neuron.RecordLeasedSaveAsync(
                    trimmed,
                    bytes.LongLength,
                    putResult.Manifest.RootCid.Value,
                    rollbackCid,
                    saveId,
                    saveAs ?? false,
                    ct).ConfigureAwait(false);
                var payload = new ArtCraftLeasedSaveResponse(
                    result.Succeeded,
                    result.SaveId ?? saveId ?? string.Empty,
                    result.StudioId,
                    result.FilePath,
                    result.BytesWritten,
                    result.Revision,
                    result.RollbackCid);
                var json = JsonSerializer.Serialize(payload, ArtCraftBridgeJsonContext.Default.ArtCraftLeasedSaveResponse);
                return Results.Content(json, "application/json; charset=utf-8");
            }

            if (!Path.IsPathRooted(trimmed))
            {
                return Results.BadRequest("Target path must be a storage:// URI or an absolute leased local path.");
            }

            var fullPath = Path.GetFullPath(trimmed);
            if (leaseBroker is not null)
            {
                try
                {
                    fullPath = await leaseBroker.AuthorizePathAsync(brainId, null, trimmed, writeAccess: true, ct).ConfigureAwait(false);
                }
                catch (ConfinementDenied)
                {
                    var folder = Path.GetDirectoryName(fullPath) ?? trimmed;
                    return Results.Json(
                        new ArtCraftLeaseErrorResponse("lease_required", folder, $"Write access to '{folder}' has not been leased yet."),
                        ArtCraftBridgeJsonContext.Default.ArtCraftLeaseErrorResponse,
                        statusCode: StatusCodes.Status403Forbidden);
                }
            }

            // Stream directly to temp file + atomic move so multi-MB studio files
            // never cross Orleans's 10 MiB RPC ceiling and avoid double-buffering the upload.
            var dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir))
            {
                _ = Directory.CreateDirectory(dir);
            }

            var tmpPath = $"{fullPath}.tmp.{Guid.NewGuid():N}";
            long bytesWritten;
            await using (var fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await httpContext.Request.Body.CopyToAsync(fs, ct).ConfigureAwait(false);
                await fs.FlushAsync(ct).ConfigureAwait(false);
                bytesWritten = fs.Length;
            }

            string? localRollbackCid = null;
            if (File.Exists(fullPath))
            {
                var existingBytes = await File.ReadAllBytesAsync(fullPath, ct).ConfigureAwait(false);
                var rollback = await casStore.PutAsync(existingBytes, "application/octet-stream", ct).ConfigureAwait(false);
                localRollbackCid = rollback.Manifest.RootCid.Value;
            }

            File.Move(tmpPath, fullPath, overwrite: true);

            var savedBytes = await File.ReadAllBytesAsync(fullPath, ct).ConfigureAwait(false);
            var localPutResult = await casStore.PutAsync(savedBytes, "application/octet-stream", ct).ConfigureAwait(false);
            var localNeuron = proxies.Get<IArtCraftStudio>(new NeuronId(brainId, IArtCraftStudio.TypeName, desc.Id));
            var localResult = await localNeuron.RecordLeasedSaveAsync(
                fullPath,
                bytesWritten,
                localPutResult.Manifest.RootCid.Value,
                localRollbackCid,
                saveId,
                saveAs ?? false,
                ct).ConfigureAwait(false);
            var localPayload = new ArtCraftLeasedSaveResponse(
                localResult.Succeeded,
                localResult.SaveId ?? saveId ?? string.Empty,
                localResult.StudioId,
                localResult.FilePath,
                localResult.BytesWritten,
                localResult.Revision,
                localResult.RollbackCid);
            var localJson = JsonSerializer.Serialize(localPayload, ArtCraftBridgeJsonContext.Default.ArtCraftLeasedSaveResponse);
            return Results.Content(localJson, "application/json; charset=utf-8");
        }).RequireAuthorization("IntoChatOS.Policy");

        app.MapPost("/api/artcraft/lease-folder", async (
            HttpRequest request,
            ILocalFolderLeaseBroker? leaseBroker,
            CancellationToken ct) =>
        {
            if (leaseBroker is null)
            {
                return Results.Problem("Local folder lease broker is not available on this host.", statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            ArtCraftLeaseFolderRequest? body;
            try
            {
                body = await JsonSerializer.DeserializeAsync(request.Body, ArtCraftBridgeJsonContext.Default.ArtCraftLeaseFolderRequest, ct).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return Results.BadRequest();
            }

            var folder = body?.Folder?.Trim();
            if (string.IsNullOrWhiteSpace(folder) || IsPathDenied(folder))
            {
                return Results.BadRequest();
            }

            var full = Path.GetFullPath(folder);
            if (!Directory.Exists(full))
            {
                return Results.NotFound();
            }

            var brainId = new BrainId(string.IsNullOrWhiteSpace(body?.Brain) ? "owner" : body!.Brain!.Trim());
            await leaseBroker.AllowRootAsync(brainId, full, ct).ConfigureAwait(false);
            return Results.Json(new ArtCraftLeaseFolderResponse(true, full), ArtCraftBridgeJsonContext.Default.ArtCraftLeaseFolderResponse);
        }).RequireAuthorization("IntoChatOS.Policy");

        app.MapGet("/brains/{brainId}/workspace-files/{**relPath}", async (
            string brainId,
            string relPath,
            IStorageMounts storageMounts,
            IOptions<ArtCraftOptions> artCraftOptions,
            CancellationToken ct) =>
        {
            if (!BrainId.IsValid(brainId) || string.IsNullOrWhiteSpace(relPath) || relPath.Contains("..", StringComparison.Ordinal))
            {
                return Results.BadRequest();
            }

            var brain = new BrainId(brainId);
            var normalized = ArtCraftCatalog.NormalizeRelativePath(relPath);
            var hostPath = ArtCraftCatalog.TryResolveHostMirrorPath(artCraftOptions.Value.HostWorkspaceRoot, brain, normalized);
            if (!string.IsNullOrEmpty(hostPath) && File.Exists(hostPath))
            {
                return Results.File(hostPath, ResolveContentType(normalized), Path.GetFileName(normalized));
            }

            var storage = await storageMounts.TryGetWorkspaceAsync(brain, ct).ConfigureAwait(false);
            if (storage is null)
            {
                return Results.NotFound();
            }

            var item = await storage.ResolvePath(normalized, ct).ConfigureAwait(false);
            if (item is not { Kind: ItemKind.File })
            {
                return Results.NotFound();
            }

            var content = await storage.Read(item.Id, new ByteRange(0, 32 * 1024 * 1024), ct).ConfigureAwait(false);
            return Results.File(content.Bytes.ToArray(), ResolveContentType(normalized), Path.GetFileName(normalized));
        }).RequireAuthorization("IntoChatOS.Policy");

        app.MapPut("/brains/{brainId}/workspace-files/{**relPath}", async (
            string brainId,
            string relPath,
            HttpRequest request,
            IStorageMounts storageMounts,
            IOptions<ArtCraftOptions> artCraftOptions,
            CancellationToken ct) =>
        {
            if (!BrainId.IsValid(brainId) || string.IsNullOrWhiteSpace(relPath) || relPath.Contains("..", StringComparison.Ordinal))
            {
                return Results.BadRequest();
            }

            var brain = new BrainId(brainId);
            var normalized = ArtCraftCatalog.NormalizeRelativePath(relPath);
            using var ms = new MemoryStream();
            await request.Body.CopyToAsync(ms, ct).ConfigureAwait(false);
            var bytes = ms.ToArray();

            var hostPath = ArtCraftCatalog.TryResolveHostMirrorPath(artCraftOptions.Value.HostWorkspaceRoot, brain, normalized);
            if (!string.IsNullOrEmpty(hostPath))
            {
                var dir = Path.GetDirectoryName(hostPath);
                if (!string.IsNullOrEmpty(dir)) { _ = Directory.CreateDirectory(dir); }
                await File.WriteAllBytesAsync(hostPath, bytes, ct).ConfigureAwait(false);
            }

            var storage = await storageMounts.TryGetWorkspaceAsync(brain, ct).ConfigureAwait(false);
            if (storage is not null)
            {
                var roots = await storage.Roots(ct).ConfigureAwait(false);
                if (roots.Count > 0)
                {
                    var fileName = Path.GetFileName(normalized);
                    _ = await storage.Write(WritePlan.WriteFile(roots[0].Id, fileName, bytes, ConflictPolicy.Overwrite), ct).ConfigureAwait(false);
                }
            }

            return Results.Ok();
        }).RequireAuthorization("IntoChatOS.Policy");
    }

    private static bool TryParseStorageUri(string raw, out string mountLabel, out string relativePath)
    {
        const string scheme = "storage://";
        if (!raw.StartsWith(scheme, StringComparison.OrdinalIgnoreCase))
        {
            mountLabel = string.Empty;
            relativePath = string.Empty;
            return false;
        }

        var rest = raw[scheme.Length..];
        var slash = rest.IndexOf('/');
        mountLabel = slash >= 0 ? rest[..slash].Trim() : rest.Trim();
        relativePath = slash >= 0 ? rest[(slash + 1)..] : string.Empty;
        return !string.IsNullOrWhiteSpace(mountLabel);
    }

    private static async Task<IStorage?> TryResolveStorageMountAsync(
        IStorageMounts mounts,
        BrainId brain,
        string mountLabel,
        CancellationToken ct)
    {
        if (string.Equals(mountLabel, "workspace", StringComparison.OrdinalIgnoreCase))
        {
            var ws = await mounts.TryGetWorkspaceAsync(brain, ct).ConfigureAwait(false);
            if (ws is not null) { return ws; }
        }

        var list = await mounts.ListAsync(brain, ct).ConfigureAwait(false);
        return list.FirstOrDefault(m =>
            string.Equals(m.Label, mountLabel, StringComparison.OrdinalIgnoreCase)
            || (string.Equals(mountLabel, "workspace", StringComparison.OrdinalIgnoreCase) && m.SourceKind == StorageSourceKind.Workspace)
            || (string.Equals(mountLabel, "gdrive", StringComparison.OrdinalIgnoreCase) && m.SourceKind == StorageSourceKind.GoogleDrive)
            || (string.Equals(mountLabel, "cloud", StringComparison.OrdinalIgnoreCase) && m.SourceKind == StorageSourceKind.Cloud)
            || (string.Equals(mountLabel, "mesh", StringComparison.OrdinalIgnoreCase) && m.SourceKind == StorageSourceKind.Mesh))?.Storage;
    }

    private static bool IsPathDenied(string rawPath)
    {
        if (rawPath.Contains("..", StringComparison.Ordinal) || rawPath.Contains('\0', StringComparison.Ordinal))
        {
            return true;
        }

        foreach (var seg in rawPath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (string.Equals(seg, ".ssh", StringComparison.OrdinalIgnoreCase)
                || string.Equals(seg, ".intochat", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string BuildHostWrapperHtml(string studioId, string studioTitle, bool hasWasmBundle)
    {
        var sb = new StringBuilder(3072);
        sb.Append("""
            <!DOCTYPE html>
            <html lang="en">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <title>
            """);
        sb.Append(studioTitle);
        sb.Append("""
             — IntoChat craft-web-host</title>
              <style>
                html, body { margin: 0; padding: 0; width: 100%; height: 100%; overflow: hidden; background: #17140f; color: #f5f2eb; font: 13px/1.4 system-ui, sans-serif; }
                #studio_frame { position: fixed; inset: 0; width: 100%; height: 100%; border: 0; display: block; }
                #fallback_stage { position: fixed; inset: 0; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 10px; background: #17140f; }
              </style>
            </head>
            <body>
            """);
        if (hasWasmBundle)
        {
            sb.Append("""
              <iframe id="studio_frame" allow="fullscreen; clipboard-read; clipboard-write" allowfullscreen></iframe>
            """);
        }
        else
        {
            sb.Append($"""
              <div id="fallback_stage"><strong>{studioTitle}</strong><span>craft-web-host Direct Ctrl+S ready (WASM bundle not installed on this host).</span></div>
            """);
        }

        sb.Append($$"""
              <script>
              (() => {
                const studio = "{{studioId}}";
                const params = new URLSearchParams(window.location.search);
                const author = params.get("author") || "Owner";
                const theme = params.get("theme") || "dark";
                let activeDocPath = params.get("doc") || "";
                let activeBrain = params.get("brain") || "owner";
                let hostPresenceToken = "";
                try {
                  localStorage.setItem("intochat.author", author);
                  localStorage.setItem("intochat.theme", theme);
                } catch (_) {}

                const frame = document.getElementById("studio_frame");
                const hasWebView2 = !!(window.chrome && window.chrome.webview);
                let bridgeSocket = null;
                let pendingRpcSave = null;
                const pendingInteractiveSaves = new Map();
                const defaultExtMap = {
                  figcraft: "figcraft", effectcraft: "ecproj", gridcraft: "xlsx",
                  pdfcraft: "pdf", wordcraft: "wordcraft", deckcraft: "deckcraft",
                  vectorcraft: "vectorcraft", photocraft: "photocraft", filmcraft: "filmcraft",
                  soundcraft: "soundcraft", cadcraft: "cadcraft"
                };
                const primaryExtsByStudio = {
                  figcraft: [".figcraft", ".fig"],
                  effectcraft: [".ecproj", ".effectcraft"],
                  gridcraft: [".xlsx", ".xls", ".csv", ".tsv", ".gridcraft"],
                  pdfcraft: [".pdf"],
                  wordcraft: [".wordcraft", ".docx", ".doc"],
                  deckcraft: [".deckcraft", ".pptx"],
                  vectorcraft: [".vectorcraft", ".svg"],
                  photocraft: [".photocraft"],
                  filmcraft: [".filmcraft", ".fcproj"],
                  soundcraft: [".soundcraft"],
                  cadcraft: [".cadcraft", ".step", ".stl"]
                };
                const defaultExt = defaultExtMap[studio] || studio;
                function isPrimaryStudioDoc(path) {
                  const lower = (path || "").toLowerCase();
                  const exts = primaryExtsByStudio[studio] || ["." + defaultExt];
                  return exts.some((ext) => lower.endsWith(ext));
                }

                function postToHost(obj) {
                  if (hasWebView2) {
                    window.chrome.webview.postMessage(JSON.stringify(obj));
                  }
                  if (window.parent && window.parent !== window) {
                    window.parent.postMessage(obj, "*");
                  }
                }

                function sendBridgeReply(rpcId, ok, result, error) {
                  if (!rpcId || !bridgeSocket || bridgeSocket.readyState !== WebSocket.OPEN) return;
                  bridgeSocket.send(JSON.stringify({ rpcId, ok: !!ok, result: result ?? null, error: error ?? null }));
                }

                function arrayBufferToBase64(buf) {
                  const bytes = buf instanceof Uint8Array ? buf : new Uint8Array(buf);
                  const chunks = [];
                  for (let i = 0; i < bytes.length; i += 0x8000) {
                    chunks.push(String.fromCharCode.apply(null, bytes.subarray(i, i + 0x8000)));
                  }
                  return btoa(chunks.join(""));
                }

                function base64ToUint8Array(b64) {
                  const bin = atob(b64 || "");
                  const out = new Uint8Array(bin.length);
                  for (let i = 0; i < bin.length; i++) out[i] = bin.charCodeAt(i);
                  return out;
                }

                function extractBase64(res) {
                  if (!res || typeof res !== "object") return null;
                  if (typeof res.base64 === "string" && res.base64.length > 0) return res.base64;
                  if (res.result && typeof res.result.base64 === "string" && res.result.base64.length > 0) return res.result.base64;
                  return null;
                }

                async function submitSaveRawBytes(rawBytes, saveId, rpcId, fileName, targetPath, isSaveAs) {
                  if (!targetPath) {
                    const errMsg = "No target file path specified for save.";
                    if (saveId && frame && frame.contentWindow) {
                      frame.contentWindow.postMessage({ type: studio + ":saved", id: saveId, ok: false, error: errMsg }, window.location.origin);
                    }
                    postToHost({ type: studio + ":save-error", id: saveId || "", status: 400, message: errMsg, folder: "" });
                    if (rpcId) sendBridgeReply(rpcId, false, null, errMsg);
                    return;
                  }
                  try {
                    const bodyBytes = rawBytes instanceof Uint8Array ? rawBytes : new Uint8Array(rawBytes);
                    const headers = { "content-type": "application/octet-stream" };
                    if (hostPresenceToken) headers["x-intochat-presence"] = hostPresenceToken;
                    const r = await fetch(`/api/artcraft/leased-file?brain=${encodeURIComponent(activeBrain)}&studio=${encodeURIComponent(studio)}&path=${encodeURIComponent(targetPath)}&saveId=${encodeURIComponent(saveId || "")}&saveAs=${!!isSaveAs}`, { method: "PUT", body: bodyBytes, credentials: "include", headers });
                    if (r.ok) {
                      const json = await r.json().catch(() => null);
                      activeDocPath = (json && json.filePath) ? json.filePath : targetPath;
                      if (saveId && frame && frame.contentWindow) {
                        frame.contentWindow.postMessage({ type: studio + ":saved", id: saveId, ok: true }, window.location.origin);
                      }
                      postToHost({ type: studio + ":saved", id: saveId || "", ok: true, result: json });
                      postToHost({ type: studio + ":doc-changed", path: activeDocPath, name: (activeDocPath.split(/[\\/]/).pop() || fileName || "") });
                      postToHost({ type: studio + ":dirty", dirty: false });
                      if (rpcId) sendBridgeReply(rpcId, true, json, null);
                    } else {
                      let errMsg = `Save failed with HTTP ${r.status}`;
                      let folder = "";
                      try {
                        const errJson = await r.json();
                        if (errJson && errJson.message) errMsg = errJson.message;
                        if (errJson && errJson.folder) folder = errJson.folder;
                      } catch (_) {}
                      if (saveId && frame && frame.contentWindow) {
                        frame.contentWindow.postMessage({ type: studio + ":saved", id: saveId, ok: false, error: errMsg }, window.location.origin);
                      }
                      postToHost({ type: studio + ":save-error", id: saveId || "", status: r.status, message: errMsg, folder });
                      if (rpcId) sendBridgeReply(rpcId, false, null, errMsg);
                    }
                  } catch (err) {
                    const errMsg = err && err.message ? err.message : String(err);
                    if (saveId && frame && frame.contentWindow) {
                      frame.contentWindow.postMessage({ type: studio + ":saved", id: saveId, ok: false, error: errMsg }, window.location.origin);
                    }
                    postToHost({ type: studio + ":save-error", id: saveId || "", status: 0, message: errMsg, folder: "" });
                    if (rpcId) sendBridgeReply(rpcId, false, null, errMsg);
                  }
                }

                async function submitSaveBytes(base64, saveId, rpcId, fileName, targetPath, isSaveAs) {
                  await submitSaveRawBytes(base64ToUint8Array(base64), saveId, rpcId, fileName, targetPath, isSaveAs);
                }

                function connectBridgeSocket() {
                  if (bridgeSocket && (bridgeSocket.readyState === WebSocket.OPEN || bridgeSocket.readyState === WebSocket.CONNECTING)) return;
                  const wsProto = window.location.protocol === "https:" ? "wss:" : "ws:";
                  const wsUrl = `${wsProto}//${window.location.host}/artcraft/${encodeURIComponent(studio)}/bridge?brain=${encodeURIComponent(activeBrain)}`;
                  const ws = new WebSocket(wsUrl);
                  bridgeSocket = ws;
                  ws.onmessage = async (ev) => {
                    let msg;
                    try { msg = JSON.parse(ev.data); } catch (_) { return; }
                    if (!msg || !msg.action) return;
                    if (msg.action === "request") {
                      try {
                        const api = frame && frame.contentWindow && frame.contentWindow[studio];
                        if (!api) {
                          sendBridgeReply(msg.rpcId, false, null, `craft-web-api window.${studio} is not available.`);
                          return;
                        }
                        const method = msg.method || "";
                        const p = msg.params || {};
                        let res;
                        if (method === "docInspect" && typeof api.docInspect === "function") {
                          res = await api.docInspect(p);
                        } else if (method === "commands" && typeof api.commands === "function") {
                          res = await api.commands();
                        } else if (method === "screenshot" && typeof api.screenshot === "function") {
                          res = await api.screenshot(p);
                        } else if (method === "execute" && typeof api.execute === "function") {
                          res = await api.execute(p.command || "", p.params || {});
                        } else if (typeof api.request === "function") {
                          res = await api.request(method, p);
                        } else {
                          throw new Error(`Unsupported studio method '${method}'.`);
                        }
                        sendBridgeReply(msg.rpcId, true, res, null);
                      } catch (err) {
                        sendBridgeReply(msg.rpcId, false, null, err && err.message ? err.message : String(err));
                      }
                    } else if (msg.action === "save") {
                      const targetPath = (msg.saveAsPath || activeDocPath || "").trim();
                      if (!targetPath) {
                        sendBridgeReply(msg.rpcId, false, null, "No target file path specified for save.");
                        return;
                      }
                      const api = frame && frame.contentWindow && frame.contentWindow[studio];
                      if (!api || typeof api.execute !== "function") {
                        sendBridgeReply(msg.rpcId, false, null, `craft-web-api window.${studio}.execute is not available.`);
                        return;
                      }
                      const isSaveAs = !!msg.saveAsPath;
                      const fileName = targetPath.split(/[\\/]/).pop() || "Untitled";
                      const ext = fileName.includes(".") ? fileName.split(".").pop().toLowerCase() : "xlsx";
                      const saveBytesFormat = ["xlsx", "csv", "tsv", "json", "html"].includes(ext) ? ext : null;

                      if (isSaveAs && saveBytesFormat) {
                        try {
                          const b64 = extractBase64(await api.execute("file.saveBytes", { format: saveBytesFormat }));
                          if (b64) {
                            await submitSaveBytes(b64, "", msg.rpcId, fileName, targetPath, true);
                            return;
                          }
                        } catch (_) {}
                      }

                      pendingRpcSave = { rpcId: msg.rpcId, targetPath, saveAs: isSaveAs };
                      try {
                        let res;
                        try {
                          res = await api.execute(isSaveAs ? "file.saveAs" : "file.save", { path: fileName });
                        } catch (_) {
                          res = await api.execute("file.save", {});
                        }
                        if (pendingRpcSave && pendingRpcSave.rpcId === msg.rpcId) {
                          let b64 = extractBase64(res);
                          if (!b64 && saveBytesFormat) {
                            try {
                              b64 = extractBase64(await api.execute("file.saveBytes", { format: saveBytesFormat }));
                            } catch (_) {}
                          }
                          if (b64) {
                            pendingRpcSave = null;
                            await submitSaveBytes(b64, "", msg.rpcId, fileName, targetPath, isSaveAs);
                          }
                        }
                      } catch (err) {
                        const pending = pendingRpcSave;
                        pendingRpcSave = null;
                        if (pending) sendBridgeReply(pending.rpcId, false, null, err && err.message ? err.message : String(err));
                      }
                    } else if (msg.action === "reload") {
                      const reloadPath = (msg.path || activeDocPath || "").trim();
                      if (reloadPath) {
                        activeDocPath = reloadPath;
                        if (hasWebView2) {
                          postToHost({ type: studio + ":reload", path: reloadPath });
                        } else {
                          try {
                            const r = await fetch(`/api/artcraft/leased-file?brain=${encodeURIComponent(activeBrain)}&studio=${encodeURIComponent(studio)}&path=${encodeURIComponent(reloadPath)}`, { credentials: "include" });
                            if (r.ok && frame && frame.contentWindow) {
                              const buf = await r.arrayBuffer();
                              const name = reloadPath.split(/[\\/]/).pop() || "Untitled";
                              frame.contentWindow.postMessage({ type: studio + ":open", name, bytes: buf }, window.location.origin, [buf]);
                            }
                          } catch (_) {}
                        }
                      }
                    }
                  };
                  ws.onclose = () => {
                    if (bridgeSocket === ws) bridgeSocket = null;
                    setTimeout(connectBridgeSocket, 2000);
                  };
                }

                async function openPathInFrame(docPath) {
                  if (!docPath || !frame || !frame.contentWindow) return;
                  try {
                    const headers = {};
                    if (hostPresenceToken) headers["x-intochat-presence"] = hostPresenceToken;
                    const r = await fetch(`/api/artcraft/leased-file?brain=${encodeURIComponent(activeBrain)}&studio=${encodeURIComponent(studio)}&path=${encodeURIComponent(docPath)}`, { credentials: "include", headers });
                    if (r.ok) {
                      const buf = await r.arrayBuffer();
                      activeDocPath = docPath;
                      const name = docPath.split(/[\\/]/).pop() || ("Untitled." + defaultExt);
                      frame.contentWindow.postMessage({ type: studio + ":open", name, bytes: buf }, window.location.origin, [buf]);
                      postToHost({ type: studio + ":doc-changed", path: docPath, name });
                      postToHost({ type: studio + ":dirty", dirty: false });
                    } else {
                      let errMsg = `Open failed with HTTP ${r.status}`;
                      let folder = "";
                      try {
                        const errJson = await r.json();
                        if (errJson && errJson.message) errMsg = errJson.message;
                        if (errJson && errJson.folder) folder = errJson.folder;
                      } catch (_) {}
                      postToHost({ type: studio + ":save-error", id: "", status: r.status, message: errMsg, folder });
                    }
                  } catch (err) {
                    postToHost({ type: studio + ":save-error", id: "", status: 0, message: err && err.message ? err.message : String(err), folder: "" });
                  }
                }

                async function handleFromHost(raw) {
                  const msg = typeof raw === "string" ? JSON.parse(raw) : raw;
                  if (!msg || !msg.type) return;
                  if (typeof msg.presenceToken === "string" && msg.presenceToken.length > 0) hostPresenceToken = msg.presenceToken;
                  if (typeof msg.brain === "string" && msg.brain.trim()) activeBrain = msg.brain.trim();
                  if (msg.type === studio + ":auth") {
                    return;
                  }
                  if (msg.type === studio + ":save-target-picked") {
                    const id = msg.id || "";
                    const item = pendingInteractiveSaves.get(id);
                    pendingInteractiveSaves.delete(id);
                    if (!item) return;
                    const chosen = (msg.path || "").trim();
                    if (msg.cancelled || !chosen) {
                      const errMsg = "Save cancelled.";
                      if (id && frame && frame.contentWindow) {
                        frame.contentWindow.postMessage({ type: studio + ":saved", id, ok: false, error: errMsg }, window.location.origin);
                      }
                      if (item.rpcId) sendBridgeReply(item.rpcId, false, null, errMsg);
                      return;
                    }
                    await submitSaveRawBytes(item.bytes, id, item.rpcId, item.name, chosen, item.isSaveAs);
                    return;
                  }
                  if (msg.type === studio + ":open-path" && typeof msg.path === "string" && msg.path.trim()) {
                    await openPathInFrame(msg.path.trim());
                    return;
                  }
                  if (msg.type === studio + ":fs-open-result") {
                    const reqId = msg.reqId || "";
                    const paths = Array.isArray(msg.paths) ? msg.paths : (msg.path ? [msg.path] : []);
                    const cancelled = !!msg.cancelled || paths.length === 0;
                    if (cancelled) {
                      if (frame && frame.contentWindow) {
                        frame.contentWindow.postMessage({ type: "intochat:fs-open-result", reqId, cancelled: true, files: [] }, window.location.origin);
                      }
                      return;
                    }
                    if (paths.length === 1 && isPrimaryStudioDoc(paths[0])) {
                      if (frame && frame.contentWindow) {
                        frame.contentWindow.postMessage({ type: "intochat:fs-open-result", reqId, cancelled: true, files: [] }, window.location.origin);
                      }
                      await openPathInFrame(paths[0]);
                      return;
                    }
                    const headers = {};
                    if (hostPresenceToken) headers["x-intochat-presence"] = hostPresenceToken;
                    const files = [];
                    const transfer = [];
                    for (const p of paths) {
                      try {
                        const r = await fetch(`/api/artcraft/leased-file?brain=${encodeURIComponent(activeBrain)}&studio=${encodeURIComponent(studio)}&path=${encodeURIComponent(p)}`, { credentials: "include", headers });
                        if (r.ok) {
                          const buf = await r.arrayBuffer();
                          const name = p.split(/[\\/]/).pop() || "file";
                          const mime = r.headers.get("content-type") || "application/octet-stream";
                          files.push({ name, mime, bytes: buf });
                          transfer.push(buf);
                        }
                      } catch (_) {}
                    }
                    if (frame && frame.contentWindow) {
                      frame.contentWindow.postMessage({ type: "intochat:fs-open-result", reqId, cancelled: files.length === 0, files }, window.location.origin, transfer);
                    }
                    return;
                  }
                  if (!frame || !frame.contentWindow) return;
                  if (msg.type === studio + ":open" && typeof msg.base64 === "string") {
                    if (msg.path) activeDocPath = msg.path;
                    const u8 = base64ToUint8Array(msg.base64);
                    frame.contentWindow.postMessage({ type: studio + ":open", name: msg.name || "Untitled", bytes: u8.buffer }, window.location.origin, [u8.buffer]);
                  } else if (msg.type === studio + ":saved") {
                    if (msg.id) {
                      frame.contentWindow.postMessage({ type: studio + ":saved", id: msg.id }, window.location.origin);
                    }
                    if (msg.rpcId) {
                      if (msg.ok && msg.result && msg.result.filePath) activeDocPath = msg.result.filePath;
                      sendBridgeReply(msg.rpcId, !!msg.ok, msg.result || null, msg.error || null);
                    }
                  }
                }

                if (hasWebView2) {
                  window.chrome.webview.addEventListener("message", (ev) => handleFromHost(ev.data));
                }

                window.addEventListener("message", async (ev) => {
                  const data = ev.data;
                  if (!data || typeof data.type !== "string") return;
                  if (frame && ev.source === frame.contentWindow) {
                    if (data.type === studio + ":ready") {
                      connectBridgeSocket();
                      postToHost({ type: data.type, version: data.version || "1", appVersion: data.appVersion || "" });
                      if (!hasWebView2 && activeDocPath) {
                        try {
                          const r = await fetch(`/api/artcraft/leased-file?brain=${encodeURIComponent(activeBrain)}&studio=${encodeURIComponent(studio)}&path=${encodeURIComponent(activeDocPath)}`, { credentials: "include" });
                          if (r.ok) {
                            const buf = await r.arrayBuffer();
                            const name = activeDocPath.split(/[\\/]/).pop() || "Untitled";
                            frame.contentWindow.postMessage({ type: studio + ":open", name, bytes: buf }, window.location.origin, [buf]);
                          }
                        } catch (_) {}
                      }
                    } else if (data.type === studio + ":save") {
                      const pending = pendingRpcSave;
                      pendingRpcSave = null;
                      const isSaveAs = !!(data.saveAs || (pending && pending.saveAs));
                      const targetPath = (pending && pending.targetPath) || (isSaveAs ? "" : activeDocPath);
                      if (!targetPath) {
                        const saveId = data.id || ("save-" + Date.now());
                        const suggestedName = data.name || ("Untitled." + defaultExt);
                        pendingInteractiveSaves.set(saveId, {
                          bytes: data.bytes,
                          rpcId: pending ? pending.rpcId : "",
                          name: suggestedName,
                          isSaveAs: true,
                        });
                        postToHost({
                          type: studio + ":pick-save-target",
                          id: saveId,
                          suggestedName,
                          currentPath: activeDocPath,
                        });
                        return;
                      }
                      await submitSaveRawBytes(
                        data.bytes,
                        data.id || "",
                        pending ? pending.rpcId : "",
                        data.name || "",
                        targetPath,
                        isSaveAs
                      );
                    } else if (data.type === "intochat:fs-open") {
                      postToHost({
                        type: studio + ":fs-open",
                        reqId: data.reqId || "",
                        accept: data.accept || "",
                        multiple: !!data.multiple,
                      });
                    } else if (data.type === studio + ":dirty") {
                      postToHost({ type: data.type, dirty: !!data.dirty });
                    } else if (data.type === studio + ":failed") {
                      postToHost({ type: data.type, error: data.error || "", id: data.id || "" });
                    }
                  } else if (ev.source === window.parent) {
                    handleFromHost(data);
                  }
                });

                if (frame) {
                  const webgl = (navigator.webdriver || params.has("webgl")) ? "&webgl" : "";
                  frame.src = `./index.html?host=parent&save=managed&chrome=notitlebar&author=${encodeURIComponent(author)}${webgl}`;
                } else {
                  connectBridgeSocket();
                  postToHost({ type: studio + ":ready", version: "1", appVersion: "fallback" });
                }
              })();
              </script>
            </body>
            </html>
            """);
        return sb.ToString();
    }

    internal static string BuildFsShimScript() => """
        (() => {
          if (window.__intochatFsShimInstalled) return;
          window.__intochatFsShimInstalled = true;
          const origClick = HTMLInputElement.prototype.click;
          const pending = new Map();
          let seq = 0;

          HTMLInputElement.prototype.click = function () {
            if (this && this.type === "file" && window.parent && window.parent !== window) {
              const reqId = "fs-" + (++seq);
              pending.set(reqId, this);
              window.parent.postMessage({
                type: "intochat:fs-open",
                reqId,
                accept: this.accept || "",
                multiple: !!this.multiple,
              }, window.location.origin);
              return;
            }
            return origClick.apply(this, arguments);
          };

          if (typeof window.showOpenFilePicker === "function" && window.parent && window.parent !== window) {
            window.showOpenFilePicker = function (options) {
              return new Promise((resolve, reject) => {
                const reqId = "fs-" + (++seq);
                const acceptList = [];
                if (options && Array.isArray(options.types)) {
                  for (const t of options.types) {
                    if (t && t.accept && typeof t.accept === "object") {
                      for (const exts of Object.values(t.accept)) {
                        if (Array.isArray(exts)) acceptList.push(...exts);
                      }
                    }
                  }
                }
                pending.set(reqId, { resolve, reject, isPickerApi: true });
                window.parent.postMessage({
                  type: "intochat:fs-open",
                  reqId,
                  accept: acceptList.join(","),
                  multiple: !!(options && options.multiple),
                }, window.location.origin);
              });
            };
          }

          window.addEventListener("message", (ev) => {
            if (ev.origin !== window.location.origin || !ev.data || ev.data.type !== "intochat:fs-open-result") return;
            const entry = pending.get(ev.data.reqId);
            pending.delete(ev.data.reqId);
            if (!entry) return;
            if (entry.isPickerApi) {
              if (ev.data.cancelled || !Array.isArray(ev.data.files) || ev.data.files.length === 0) {
                entry.reject(new DOMException("The user aborted a request.", "AbortError"));
                return;
              }
              const handles = ev.data.files.map((f) => ({
                kind: "file",
                name: f.name,
                async getFile() { return new File([f.bytes], f.name, { type: f.mime || "application/octet-stream" }); },
              }));
              entry.resolve(handles);
              return;
            }
            if (ev.data.cancelled || !Array.isArray(ev.data.files) || ev.data.files.length === 0) return;
            const dt = new DataTransfer();
            for (const f of ev.data.files) {
              dt.items.add(new File([f.bytes], f.name, { type: f.mime || "application/octet-stream" }));
            }
            Object.defineProperty(entry, "files", { value: dt.files, configurable: true });
            entry.dispatchEvent(new Event("change", { bubbles: true }));
          });
        })();
        """;

    internal static string NormalizeStudioAssetRelPath(string? asset)
        => string.IsNullOrWhiteSpace(asset) ? "index.html" : asset.TrimStart('/').Replace('\\', '/');

    internal static string? ResolveStudioAssetPath(string root, string? asset)
    {
        var rel = NormalizeStudioAssetRelPath(asset);
        if (rel.Contains("..", StringComparison.Ordinal) || rel.Contains('\0', StringComparison.Ordinal))
        {
            return null;
        }

        var fullRoot = Path.GetFullPath(root);
        var rootWithSep = fullRoot.EndsWith(Path.DirectorySeparatorChar)
            ? fullRoot
            : fullRoot + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(fullRoot, rel));
        if (!full.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (!File.Exists(full) && !File.Exists(full + ".br")
            && rel.StartsWith("app/snippets/", StringComparison.OrdinalIgnoreCase))
        {
            var fallback = Path.GetFullPath(Path.Combine(fullRoot, rel["app/".Length..]));
            if (fallback.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
            {
                full = fallback;
            }
        }

        return full;
    }

    internal static bool ShouldRevalidateAsset(string normalizedRel)
    {
        var rel = NormalizeStudioAssetRelPath(normalizedRel);
        return rel.EndsWith(".html", StringComparison.OrdinalIgnoreCase)
            || rel.Equals("app/parts.txt", StringComparison.OrdinalIgnoreCase)
            || rel.Equals("app/photocraft-web.js", StringComparison.OrdinalIgnoreCase)
            || rel.Equals("fonts/manifest.txt", StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveContentType(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".html" or ".htm" => "text/html; charset=utf-8",
            ".js" or ".mjs" => "text/javascript; charset=utf-8",
            ".wasm" => "application/wasm",
            ".css" => "text/css; charset=utf-8",
            ".txt" => "text/plain; charset=utf-8",
            ".ico" => "image/x-icon",
            ".ttf" => "font/ttf",
            ".otf" => "font/otf",
            ".woff2" => "font/woff2",
            ".svg" => "image/svg+xml",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".json" => "application/json; charset=utf-8",
            ".csv" => "text/csv; charset=utf-8",
            ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            _ => "application/octet-stream",
        };
    }
}
