using ArtCraft.Software.Suite;
using ArtCraft.Software.Suite.Contracts;
using IntoChat.Capabilities.Identity;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Storage;
using Microsoft.Extensions.Options;

namespace IntoChat.Kernel.Mcp;

internal static class ArtCraftStaticWebEndpoints
{
    public static void MapArtCraftWebHost(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/artcraft/{studioId}", (string studioId) =>
            ArtCraftKernelCatalog.IsArtCraftStudio(studioId)
                ? Results.Redirect($"/artcraft/{studioId.Trim().ToLowerInvariant()}/index.html")
                : Results.NotFound()).AllowAnonymous();

        app.MapGet("/artcraft/{studioId}/{**asset}", (string studioId, string? asset, HttpContext ctx) =>
        {
            var root = ArtCraftKernelCatalog.ResolveStudioWebDir(studioId);
            if (root is null)
            {
                return Results.NotFound();
            }

            var rel = string.IsNullOrWhiteSpace(asset) ? "index.html" : asset.TrimStart('/');
            if (rel.Contains("..", StringComparison.Ordinal))
            {
                return Results.BadRequest();
            }

            var full = Path.GetFullPath(Path.Combine(root, rel));
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                return Results.BadRequest();
            }

            ctx.Response.Headers["Cross-Origin-Opener-Policy"] = "same-origin";
            ctx.Response.Headers["Cross-Origin-Embedder-Policy"] = "require-corp";
            ctx.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";

            var contentType = ResolveContentType(rel);
            var acceptBr = ctx.Request.Headers.AcceptEncoding.ToString().Contains("br", StringComparison.OrdinalIgnoreCase);
            if (acceptBr && File.Exists(full + ".br"))
            {
                ctx.Response.Headers.ContentEncoding = "br";
                return Results.File(full + ".br", contentType);
            }

            return File.Exists(full) ? Results.File(full, contentType) : Results.NotFound();
        }).AllowAnonymous();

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
            var normalized = ArtCraftKernelCatalog.NormalizeRelativePath(relPath);
            var hostPath = ArtCraftKernelCatalog.TryResolveHostMirrorPath(artCraftOptions.Value.HostWorkspaceRoot, brain, normalized);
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
        }).RequireAuthorization(IntoChatAuthSchemes.Policy);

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
            var normalized = ArtCraftKernelCatalog.NormalizeRelativePath(relPath);
            using var ms = new MemoryStream();
            await request.Body.CopyToAsync(ms, ct).ConfigureAwait(false);
            var bytes = ms.ToArray();

            var hostPath = ArtCraftKernelCatalog.TryResolveHostMirrorPath(artCraftOptions.Value.HostWorkspaceRoot, brain, normalized);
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
        }).RequireAuthorization(IntoChatAuthSchemes.Policy);
    }

    private static string ResolveContentType(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".html" or ".htm" => "text/html; charset=utf-8",
            ".js" or ".mjs" => "application/javascript; charset=utf-8",
            ".wasm" => "application/wasm",
            ".css" => "text/css; charset=utf-8",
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
