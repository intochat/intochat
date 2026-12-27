using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArtCraft.Software.Suite;
using ArtCraft.Software.Suite.Contracts;
using IntoChat.Capabilities.Identity;
using IntoChat.Neurons;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Storage;
using Microsoft.Extensions.Options;

namespace IntoChat.Kernel.Mcp;

internal sealed record ArtCraftLeasedSaveResponse(
    bool Ok,
    string Id,
    string StudioId,
    string FilePath,
    long BytesWritten,
    long Revision,
    string? RollbackCid);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(ArtCraftLeasedSaveResponse))]
internal sealed partial class ArtCraftHostBridgeJsonContext : JsonSerializerContext;

internal static class ArtCraftStaticWebEndpoints
{
    public static void MapArtCraftWebHost(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/artcraft/{studioId}", (string studioId) =>
            ArtCraftKernelCatalog.IsArtCraftStudio(studioId)
                ? Results.Redirect($"/artcraft/{studioId.Trim().ToLowerInvariant()}/host.html")
                : Results.NotFound()).AllowAnonymous();

        app.MapGet("/artcraft/{studioId}/host.html", (string studioId, HttpContext ctx) =>
        {
            var desc = ArtCraftKernelCatalog.Find(studioId);
            if (desc is null || string.Equals(desc.Id, "artcraft", StringComparison.OrdinalIgnoreCase))
            {
                return Results.NotFound();
            }

            var hasWasmBundle = ArtCraftKernelCatalog.ResolveStudioWebDir(desc.Id) is not null;
            ctx.Response.Headers["Cache-Control"] = "no-cache";
            ctx.Response.Headers["Cross-Origin-Opener-Policy"] = "same-origin";
            ctx.Response.Headers["Cross-Origin-Embedder-Policy"] = "require-corp";
            ctx.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
            return Results.Content(BuildHostWrapperHtml(desc.Id, desc.Title, hasWasmBundle), "text/html; charset=utf-8");
        }).AllowAnonymous();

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
            ctx.Response.Headers["Cache-Control"] = rel.EndsWith(".html", StringComparison.OrdinalIgnoreCase)
                ? "no-cache"
                : "public, max-age=31536000, immutable";

            var contentType = ResolveContentType(rel);
            var acceptBr = ctx.Request.Headers.AcceptEncoding.ToString().Contains("br", StringComparison.OrdinalIgnoreCase);
            if (acceptBr && File.Exists(full + ".br"))
            {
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
            CancellationToken ct) =>
        {
            var desc = ArtCraftKernelCatalog.Find(studio);
            if (desc is null || string.IsNullOrWhiteSpace(path) || IsPathDenied(path))
            {
                return Results.BadRequest();
            }

            var brainId = new BrainId(string.IsNullOrWhiteSpace(brain) ? "local" : brain.Trim());
            byte[]? bytes = null;
            var trimmed = path.Trim();
            if (Path.IsPathRooted(trimmed))
            {
                var full = Path.GetFullPath(trimmed);
                if (File.Exists(full))
                {
                    bytes = await File.ReadAllBytesAsync(full, ct).ConfigureAwait(false);
                }
            }
            else
            {
                var storage = await storageMounts.TryGetWorkspaceAsync(brainId, ct).ConfigureAwait(false);
                if (storage is not null)
                {
                    var item = await storage.ResolvePath(ArtCraftKernelCatalog.NormalizeRelativePath(trimmed), ct).ConfigureAwait(false);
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

            var neuron = proxies.Get<IArtCraftStudio>(new NeuronId(brainId, IArtCraftStudio.TypeName, $"{brainId.Value}/{desc.Id}"));
            _ = await neuron.OpenDocumentAsync(new StorageRef(new StorageUri($"storage://local/{trimmed.Replace('\\', '/')}")), ct).ConfigureAwait(false);
            return Results.File(bytes, ResolveContentType(trimmed), Path.GetFileName(trimmed));
        }).RequireAuthorization(IntoChatAuthSchemes.Policy);

        app.MapPut("/api/artcraft/leased-file", async (
            string studio,
            string path,
            string? saveId,
            bool? saveAs,
            string? brain,
            HttpRequest request,
            INeuronProxies proxies,
            CancellationToken ct) =>
        {
            var desc = ArtCraftKernelCatalog.Find(studio);
            if (desc is null || string.IsNullOrWhiteSpace(path) || IsPathDenied(path))
            {
                return Results.BadRequest();
            }

            using var ms = new MemoryStream();
            await request.Body.CopyToAsync(ms, ct).ConfigureAwait(false);
            var bytes = ms.ToArray();

            var brainId = new BrainId(string.IsNullOrWhiteSpace(brain) ? "local" : brain.Trim());
            var neuron = proxies.Get<IArtCraftStudio>(new NeuronId(brainId, IArtCraftStudio.TypeName, $"{brainId.Value}/{desc.Id}"));
            var result = await neuron.SaveLeasedDocumentAsync(path.Trim(), bytes, saveId, saveAs ?? false, ct).ConfigureAwait(false);
            var payload = new ArtCraftLeasedSaveResponse(
                result.Succeeded,
                result.SaveId ?? saveId ?? string.Empty,
                result.StudioId,
                result.FilePath,
                result.BytesWritten,
                result.Revision,
                result.RollbackCid);
            var json = JsonSerializer.Serialize(payload, ArtCraftHostBridgeJsonContext.Default.ArtCraftLeasedSaveResponse);
            return Results.Content(json, "application/json; charset=utf-8");
        }).RequireAuthorization(IntoChatAuthSchemes.Policy);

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
        var sb = new StringBuilder(2048);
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
                const docPath = params.get("doc") || "";
                const brain = params.get("brain") || "local";
                try {
                  localStorage.setItem("intochat.author", author);
                  localStorage.setItem("intochat.theme", theme);
                } catch (_) {}

                const frame = document.getElementById("studio_frame");
                const hasWebView2 = !!(window.chrome && window.chrome.webview);

                function postToHost(obj) {
                  if (hasWebView2) {
                    window.chrome.webview.postMessage(JSON.stringify(obj));
                  }
                  if (window.parent && window.parent !== window) {
                    window.parent.postMessage(obj, "*");
                  }
                }

                function arrayBufferToBase64(buf) {
                  const bytes = new Uint8Array(buf);
                  let bin = "";
                  for (let i = 0; i < bytes.length; i++) bin += String.fromCharCode(bytes[i]);
                  return btoa(bin);
                }

                function base64ToUint8Array(b64) {
                  const bin = atob(b64 || "");
                  const out = new Uint8Array(bin.length);
                  for (let i = 0; i < bin.length; i++) out[i] = bin.charCodeAt(i);
                  return out;
                }

                function handleFromHost(raw) {
                  const msg = typeof raw === "string" ? JSON.parse(raw) : raw;
                  if (!msg || !msg.type || !frame || !frame.contentWindow) return;
                  if (msg.type === studio + ":open" && typeof msg.base64 === "string") {
                    const u8 = base64ToUint8Array(msg.base64);
                    frame.contentWindow.postMessage({ type: studio + ":open", name: msg.name || "Untitled", bytes: u8.buffer }, window.location.origin, [u8.buffer]);
                  } else if (msg.type === studio + ":saved") {
                    frame.contentWindow.postMessage({ type: studio + ":saved", id: msg.id }, window.location.origin);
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
                      postToHost({ type: data.type, version: data.version || "1", appVersion: data.appVersion || "" });
                      if (!hasWebView2 && docPath) {
                        try {
                          const r = await fetch(`/api/artcraft/leased-file?brain=${encodeURIComponent(brain)}&studio=${encodeURIComponent(studio)}&path=${encodeURIComponent(docPath)}`, { credentials: "include" });
                          if (r.ok) {
                            const buf = await r.arrayBuffer();
                            const name = docPath.split(/[\\/]/).pop() || "Untitled";
                            frame.contentWindow.postMessage({ type: studio + ":open", name, bytes: buf }, window.location.origin, [buf]);
                          }
                        } catch (_) {}
                      }
                    } else if (data.type === studio + ":save") {
                      if (hasWebView2) {
                        postToHost({ type: data.type, id: data.id || "", name: data.name || "", saveAs: !!data.saveAs, base64: arrayBufferToBase64(data.bytes) });
                      } else if (docPath) {
                        const r = await fetch(`/api/artcraft/leased-file?brain=${encodeURIComponent(brain)}&studio=${encodeURIComponent(studio)}&path=${encodeURIComponent(docPath)}&saveId=${encodeURIComponent(data.id || "")}&saveAs=${!!data.saveAs}`, { method: "PUT", body: data.bytes, credentials: "include" });
                        if (r.ok && data.id) {
                          frame.contentWindow.postMessage({ type: studio + ":saved", id: data.id }, window.location.origin);
                          postToHost({ type: studio + ":saved", id: data.id, ok: true });
                          postToHost({ type: studio + ":dirty", dirty: false });
                        }
                      }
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
                  frame.src = `./index.html?host=parent&save=managed&author=${encodeURIComponent(author)}${webgl}`;
                } else {
                  postToHost({ type: studio + ":ready", version: "1", appVersion: "fallback" });
                }
              })();
              </script>
            </body>
            </html>
            """);
        return sb.ToString();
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
