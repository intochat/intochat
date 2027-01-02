using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using ArtCraft.Software.Suite.Contracts;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Cas;
using IntoChat.Sdk.Storage.Confinement;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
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

        app.MapGet("/artcraft/{studioId}/host.html", (string studioId, HttpContext ctx, [FromServices] SovereignHome home) =>
        {
            var desc = ArtCraftCatalog.Find(studioId);
            if (desc is null || string.Equals(desc.Id, "artcraft", StringComparison.OrdinalIgnoreCase))
            {
                return Results.NotFound();
            }

            var hasWasmBundle = ArtCraftCatalog.ResolveStudioWebDir(desc.Id, home.RootPath) is not null;
            ctx.Response.Headers["Cache-Control"] = "no-cache";
            ctx.Response.Headers["Cross-Origin-Opener-Policy"] = "same-origin";
            ctx.Response.Headers["Cross-Origin-Embedder-Policy"] = "require-corp";
            ctx.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
            return Results.Content(BuildHostWrapperHtml(desc.Id, desc.Title, hasWasmBundle), "text/html; charset=utf-8");
        }).AllowAnonymous();

        app.MapGet("/api/artcraft/{studioId}/status", (
            string studioId,
            [FromServices] SovereignHome home,
            ArtCraftBundleProvisioner? provisioner) =>
        {
            var desc = ArtCraftCatalog.Find(studioId);
            if (desc is null || string.Equals(desc.Id, "artcraft", StringComparison.OrdinalIgnoreCase))
            {
                return Results.NotFound();
            }

            if (!desc.HasUpstreamMcp)
            {
                return Results.Json(
                    new ArtCraftProvisionStatusResponse(
                        desc.Id,
                        Installed: true,
                        Version: "built-in",
                        IsDownloading: false,
                        Progress: 1.0,
                        State: "built-in",
                        Message: $"{desc.Title} built-in 3D/B-Rep engine ready."),
                    ArtCraftBridgeJsonContext.Default.ArtCraftProvisionStatusResponse);
            }

            if (provisioner is not null)
            {
                return Results.Json(provisioner.GetStudioStatus(desc.Id), ArtCraftBridgeJsonContext.Default.ArtCraftProvisionStatusResponse);
            }

            var ver = ArtCraftCatalog.GetInstalledVersion(desc.Id, home.RootPath);
            var fallback = new ArtCraftProvisionStatusResponse(
                desc.Id,
                Installed: ver is not null,
                Version: ver,
                IsDownloading: false,
                Progress: ver is not null ? 1.0 : 0.0,
                State: ver is not null ? "installed" : "not-installed",
                Message: ver is not null ? $"{desc.Title} v{ver} ready." : null);
            return Results.Json(fallback, ArtCraftBridgeJsonContext.Default.ArtCraftProvisionStatusResponse);
        }).RequireAuthorization("IntoChatOS.Policy");

        app.MapPost("/api/artcraft/{studioId}/install", async (
            string studioId,
            bool? background,
            ArtCraftBundleProvisioner? provisioner,
            CancellationToken ct) =>
        {
            var desc = ArtCraftCatalog.Find(studioId);
            if (desc is null || string.Equals(desc.Id, "artcraft", StringComparison.OrdinalIgnoreCase))
            {
                return Results.NotFound();
            }

            if (provisioner is null)
            {
                return Results.Problem("ArtCraft provisioner is not registered on this host.", statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            if (background == true)
            {
                provisioner.StartBackgroundInstall(desc.Id);
                return Results.Json(provisioner.GetStudioStatus(desc.Id), ArtCraftBridgeJsonContext.Default.ArtCraftProvisionStatusResponse);
            }

            _ = await provisioner.EnsureInstalledAsync(desc.Id, ct).ConfigureAwait(false);
            return Results.Json(provisioner.GetStudioStatus(desc.Id), ArtCraftBridgeJsonContext.Default.ArtCraftProvisionStatusResponse);
        }).RequireAuthorization("IntoChatOS.Policy");

        // Over HTTP/2 a WebSocket opens with CONNECT, which is how WebKit reaches the HTTPS endpoint.
        app.MapMethods("/artcraft/{studioId}/bridge", [HttpMethods.Get, HttpMethods.Connect], async (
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

            var brainId = new BrainId(string.IsNullOrWhiteSpace(brain) ? "owner" : brain.Trim());
            if (await BrainRouteGroups.Decide(ctx, brainId.Value).ConfigureAwait(false) is { } denied)
            {
                await denied.ExecuteAsync(ctx).ConfigureAwait(false);
                return;
            }

            using var socket = await ctx.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
            await hub.AcceptWebSocketAsync(brainId, desc.Id, socket, ctx.RequestAborted).ConfigureAwait(false);
        }).RequireAuthorization("IntoChatOS.Policy");

        app.MapGet("/artcraft/{studioId}/{**asset}", (string studioId, string? asset, HttpContext ctx, [FromServices] SovereignHome home) =>
        {
            var root = ArtCraftCatalog.ResolveStudioWebDir(studioId, home.RootPath);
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
            HttpContext ctx,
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
            if (await BrainRouteGroups.Decide(ctx, brainId.Value).ConfigureAwait(false) is { } denied)
            {
                return denied;
            }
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

            if (IsGitLfsPointer(bytes))
            {
                return Results.Json(
                    new ArtCraftLeaseErrorResponse(
                        "git_lfs_pointer",
                        string.Empty,
                        $"'{Path.GetFileName(trimmed)}' is an unfetched Git LFS pointer, not the actual studio file. Install git-lfs and run 'git lfs pull'."),
                    ArtCraftBridgeJsonContext.Default.ArtCraftLeaseErrorResponse,
                    statusCode: StatusCodes.Status422UnprocessableEntity);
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
            if (await BrainRouteGroups.Decide(httpContext, brainId.Value).ConfigureAwait(false) is { } denied)
            {
                return denied;
            }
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
            HttpContext ctx,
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
            if (await BrainRouteGroups.Decide(ctx, brainId.Value).ConfigureAwait(false) is { } denied)
            {
                return denied;
            }
            await leaseBroker.AllowRootAsync(brainId, full, ct).ConfigureAwait(false);
            return Results.Json(new ArtCraftLeaseFolderResponse(true, full), ArtCraftBridgeJsonContext.Default.ArtCraftLeaseFolderResponse);
        }).RequireAuthorization("IntoChatOS.Policy");

        app.MapPost("/api/artcraft/lfs-pull", async (
            HttpRequest request,
            HttpContext ctx,
            ILocalFolderLeaseBroker? leaseBroker,
            CancellationToken ct) =>
        {
            ArtCraftLfsPullRequest? body;
            try
            {
                body = await JsonSerializer.DeserializeAsync(request.Body, ArtCraftBridgeJsonContext.Default.ArtCraftLfsPullRequest, ct).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return Results.BadRequest();
            }

            var rawPath = body?.Path?.Trim();
            if (string.IsNullOrWhiteSpace(rawPath) || IsPathDenied(rawPath))
            {
                return Results.BadRequest();
            }

            if (TryParseStorageUri(rawPath, out var mountLabel, out var storageRelPath)
                && string.Equals(mountLabel, "local", StringComparison.OrdinalIgnoreCase)
                && Path.IsPathRooted(storageRelPath))
            {
                rawPath = storageRelPath;
            }

            if (!Path.IsPathRooted(rawPath))
            {
                return Results.BadRequest();
            }

            var brainId = new BrainId(string.IsNullOrWhiteSpace(body?.Brain) ? "owner" : body!.Brain!.Trim());
            if (await BrainRouteGroups.Decide(ctx, brainId.Value).ConfigureAwait(false) is { } denied)
            {
                return denied;
            }

            string full;
            if (leaseBroker is not null)
            {
                try
                {
                    full = await leaseBroker.AuthorizePathAsync(brainId, null, rawPath, writeAccess: true, ct).ConfigureAwait(false);
                }
                catch (ConfinementDenied)
                {
                    var folder = Path.GetDirectoryName(Path.GetFullPath(rawPath)) ?? rawPath;
                    return Results.Json(
                        new ArtCraftLeaseErrorResponse("lease_required", folder, $"Write access to '{folder}' has not been leased yet."),
                        ArtCraftBridgeJsonContext.Default.ArtCraftLeaseErrorResponse,
                        statusCode: StatusCodes.Status403Forbidden);
                }
            }
            else
            {
                full = Path.GetFullPath(rawPath);
            }

            var repoRoot = FindGitRepositoryRoot(full);
            if (repoRoot is null)
            {
                return Results.Json(
                    new ArtCraftLeaseErrorResponse("not_git_repo", string.Empty, "File is not inside a Git repository."),
                    ArtCraftBridgeJsonContext.Default.ArtCraftLeaseErrorResponse,
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var (ok, pullMessage) = await RunGitLfsPullAsync(repoRoot, full, ct).ConfigureAwait(false);
            if (!ok)
            {
                return Results.Json(
                    new ArtCraftLeaseErrorResponse("lfs_pull_failed", string.Empty, pullMessage),
                    ArtCraftBridgeJsonContext.Default.ArtCraftLeaseErrorResponse,
                    statusCode: StatusCodes.Status422UnprocessableEntity);
            }

            return Results.Json(
                new ArtCraftLfsPullResponse(true, full, pullMessage),
                ArtCraftBridgeJsonContext.Default.ArtCraftLfsPullResponse);
        }).RequireAuthorization("IntoChatOS.Policy");

        var brainWorkspaceGroup = BrainRouteGroups.Brain(app);
        brainWorkspaceGroup.MapGet("/workspace-files/{**relPath}", async (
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

        brainWorkspaceGroup.MapPut("/workspace-files/{**relPath}", async (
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

    private static readonly Lazy<string> CachedHostHtmlTemplate = new(static () => LoadEmbeddedAsset("host.html"));
    private static readonly Lazy<string> CachedFsShimScript = new(static () => LoadEmbeddedAsset("intochat-fs-shim.js"));

    private static string LoadEmbeddedAsset(string fileName)
    {
        var asm = typeof(ArtCraftWebEndpoints).Assembly;
        var resourceName = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(fileName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Embedded resource '{fileName}' not found.");
        using var stream = asm.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Failed to open embedded resource '{resourceName}'.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    internal static string BuildHostWrapperHtml(string studioId, string studioTitle, bool hasWasmBundle)
    {
        var saveHint = OperatingSystem.IsMacOS() ? "Direct ⌘S" : "Direct Ctrl+S";
        var stageHtml = hasWasmBundle
            ? """  <iframe id="studio_frame" allow="fullscreen; clipboard-read; clipboard-write" allowfullscreen></iframe>"""
            : studioId is "solidcraft" or "sculta"
                ? BuildBuiltIn3dStageHtml(studioId, studioTitle, saveHint)
                : $"""  <div id="fallback_stage"><strong>{studioTitle}</strong><span>craft-web-host {saveHint} ready (WASM bundle not installed on this host).</span></div>""";

        return CachedHostHtmlTemplate.Value
            .Replace("__STUDIO_TITLE__", studioTitle, StringComparison.Ordinal)
            .Replace("__STAGE_HTML__", stageHtml, StringComparison.Ordinal)
            .Replace("__STUDIO_ID__", studioId, StringComparison.Ordinal);
    }

    private static string BuildBuiltIn3dStageHtml(string studioId, string studioTitle, string saveHint)
        => $$"""
  <div id="fallback_stage" style="gap:14px;">
    <canvas id="builtin_3d_canvas" width="640" height="360" style="width:min(82vw,640px);height:min(52vh,360px);border-radius:12px;border:1px solid rgba(255,255,255,0.12);background:#12100c;"></canvas>
    <strong>{{studioTitle}} · Built-In 3D / B-Rep Codec</strong>
    <span style="opacity:0.75;">craft-web-host {{saveHint}} ready (.glb / .gltf / .step headless + interactive viewport).</span>
  </div>
  <script>
  (() => {
    const cv = document.getElementById("builtin_3d_canvas");
    const ctx = cv && cv.getContext ? cv.getContext("2d") : null;
    let angle = 0.6;
    function draw() {
      if (!ctx) return;
      ctx.clearRect(0, 0, cv.width, cv.height);
      const cx = cv.width / 2, cy = cv.height / 2, s = 86;
      const pts = [[-1,-1,-1],[1,-1,-1],[1,1,-1],[-1,1,-1],[-1,-1,1],[1,-1,1],[1,1,1],[-1,1,1]];
      const c = Math.cos(angle), sn = Math.sin(angle), p2d = pts.map(([x,y,z]) => {
        const rx = x * c - z * sn, rz = x * sn + z * c + 3.2;
        const ry = y * 0.92 - rz * 0.14;
        return [cx + (rx / rz) * s * 2.2, cy + (ry / rz) * s * 2.2];
      });
      const edges = [[0,1],[1,2],[2,3],[3,0],[4,5],[5,6],[6,7],[7,4],[0,4],[1,5],[2,6],[3,7]];
      ctx.strokeStyle = "{{(studioId == "sculta" ? "#38bdf8" : "#2dd4bf")}}";
      ctx.lineWidth = 2;
      ctx.beginPath();
      for (const [a,b] of edges) { ctx.moveTo(p2d[a][0], p2d[a][1]); ctx.lineTo(p2d[b][0], p2d[b][1]); }
      ctx.stroke();
      angle += 0.012;
      requestAnimationFrame(draw);
    }
    draw();
    window["{{studioId}}"] = {
      commands: async () => ({ commands: ["scene.inspect", "sculta.generateGlb"] }),
      docInspect: async () => ({ studio: "{{studioId}}", mode: "built-in-3d", mesh: "Box" }),
      screenshot: async () => ({ mime: "image/png", base64: cv.toDataURL("image/png").split(",")[1] || "" }),
      execute: async (cmd, params) => ({ ok: true, command: cmd, params: params || {} })
    };
  })();
  </script>
""";

    internal static string BuildFsShimScript() => CachedFsShimScript.Value;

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

    internal static bool IsGitLfsPointer(ReadOnlySpan<byte> bytes)
        => bytes.Length is > 0 and <= 512
            && bytes.StartsWith("version https://git-lfs.github.com/spec/v1"u8);

    internal static string? FindGitRepositoryRoot(string filePath)
    {
        var dir = Directory.Exists(filePath) ? Path.GetFullPath(filePath) : Path.GetDirectoryName(Path.GetFullPath(filePath));
        while (!string.IsNullOrEmpty(dir))
        {
            var dotGit = Path.Combine(dir, ".git");
            if (Directory.Exists(dotGit) || File.Exists(dotGit))
            {
                return dir;
            }

            dir = Path.GetDirectoryName(dir);
        }

        return null;
    }

    private static async Task<(bool Ok, string Message)> RunGitLfsPullAsync(string repoRoot, string fullPath, CancellationToken ct)
    {
        var relPath = Path.GetRelativePath(repoRoot, fullPath).Replace('\\', '/');
        if (relPath.StartsWith("..", StringComparison.Ordinal))
        {
            return (false, "File lies outside the Git repository root.");
        }

        using var process = new Process
        {
            StartInfo = new ProcessStartInfo("git")
            {
                WorkingDirectory = repoRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            },
        };
        process.StartInfo.ArgumentList.Add("lfs");
        process.StartInfo.ArgumentList.Add("pull");
        process.StartInfo.ArgumentList.Add($"--include={relPath}");

        try
        {
            if (!process.Start())
            {
                return (false, "Failed to start git lfs pull.");
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return (false, $"Could not run 'git lfs pull': {ex.Message}");
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(120));
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                _ = ex;
            }
            return (false, "Timed out waiting for 'git lfs pull'.");
        }

        var stderr = (await stderrTask.ConfigureAwait(false)).Trim();
        _ = await stdoutTask.ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            return (false, string.IsNullOrWhiteSpace(stderr)
                ? "git lfs pull failed. Install git-lfs (e.g. 'brew install git-lfs && git lfs install')."
                : stderr);
        }

        if (File.Exists(fullPath))
        {
            var head = new byte[Math.Min(512, (int)new FileInfo(fullPath).Length)];
            await using var fs = File.OpenRead(fullPath);
            var read = await fs.ReadAsync(head, ct).ConfigureAwait(false);
            if (IsGitLfsPointer(head.AsSpan(0, read)))
            {
                return (false, "git lfs pull completed, but the file is still an LFS pointer. Ensure git-lfs is installed and the LFS object exists on the remote.");
            }
        }

        return (true, $"Pulled '{Path.GetFileName(fullPath)}' from Git LFS.");
    }

    internal static bool ShouldRevalidateAsset(string normalizedRel)
    {
        var rel = NormalizeStudioAssetRelPath(normalizedRel);
        return rel.EndsWith(".html", StringComparison.OrdinalIgnoreCase)
            || rel.EndsWith("/parts.txt", StringComparison.OrdinalIgnoreCase)
            || rel.EndsWith("/manifest.txt", StringComparison.OrdinalIgnoreCase)
            || rel.Equals("app/photocraft-web.js", StringComparison.OrdinalIgnoreCase);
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
            ".wgsl" or ".glsl" => "text/plain; charset=utf-8",
            ".ico" => "image/x-icon",
            ".ttf" => "font/ttf",
            ".otf" => "font/otf",
            ".woff" => "font/woff",
            ".woff2" => "font/woff2",
            ".svg" => "image/svg+xml",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".mp3" => "audio/mpeg",
            ".wav" => "audio/wav",
            ".ogg" => "audio/ogg",
            ".json" or ".gltf" => "application/json; charset=utf-8",
            ".glb" => "model/gltf-binary",
            ".csv" => "text/csv; charset=utf-8",
            ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            _ => "application/octet-stream",
        };
    }
}
