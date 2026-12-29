using System.Net;
using System.Text;
using System.Text.Json;
using ArtCraft.Software.Suite.Contracts;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Confinement;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace ArtCraft.Software.Suite.Internal;

internal static class ArtCraftWebEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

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
            if (Path.IsPathRooted(trimmed))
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
            else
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
            _ = await neuron.OpenDocumentAsync(new StorageRef(new StorageUri($"storage://local/{trimmed.Replace('\\', '/')}")), ct).ConfigureAwait(false);
            return Results.File(bytes, ResolveContentType(trimmed), Path.GetFileName(trimmed));
        }).RequireAuthorization("IntoChatOS.Policy");

        app.MapPut("/api/artcraft/leased-file", async (
            string studio,
            string path,
            string? saveId,
            bool? saveAs,
            string? brain,
            HttpRequest request,
            INeuronProxies proxies,
            ILocalFolderLeaseBroker? leaseBroker,
            CancellationToken ct) =>
        {
            var desc = ArtCraftCatalog.Find(studio);
            if (desc is null || string.IsNullOrWhiteSpace(path) || IsPathDenied(path))
            {
                return Results.BadRequest();
            }

            var brainId = new BrainId(string.IsNullOrWhiteSpace(brain) ? "owner" : brain.Trim());
            var trimmed = path.Trim();
            if (Path.IsPathRooted(trimmed) && leaseBroker is not null)
            {
                try
                {
                    _ = await leaseBroker.AuthorizePathAsync(brainId, null, trimmed, writeAccess: true, ct).ConfigureAwait(false);
                }
                catch (ConfinementDenied)
                {
                    var folder = Path.GetDirectoryName(Path.GetFullPath(trimmed)) ?? trimmed;
                    return Results.Json(
                        new ArtCraftLeaseErrorResponse("lease_required", folder, $"Write access to '{folder}' has not been leased yet."),
                        ArtCraftBridgeJsonContext.Default.ArtCraftLeaseErrorResponse,
                        statusCode: StatusCodes.Status403Forbidden);
                }
            }

            using var ms = new MemoryStream();
            await request.Body.CopyToAsync(ms, ct).ConfigureAwait(false);
            var bytes = ms.ToArray();

            var neuron = proxies.Get<IArtCraftStudio>(new NeuronId(brainId, IArtCraftStudio.TypeName, desc.Id));
            var result = await neuron.SaveLeasedDocumentAsync(trimmed, bytes, saveId, saveAs ?? false, ct).ConfigureAwait(false);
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
                const brain = params.get("brain") || "owner";
                try {
                  localStorage.setItem("intochat.author", author);
                  localStorage.setItem("intochat.theme", theme);
                } catch (_) {}

                const frame = document.getElementById("studio_frame");
                const hasWebView2 = !!(window.chrome && window.chrome.webview);
                let bridgeSocket = null;
                let pendingRpcSave = null;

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

                async function submitSaveBytes(base64, saveId, rpcId, fileName, targetPath, isSaveAs) {
                  if (hasWebView2) {
                    postToHost({
                      type: studio + ":save",
                      id: saveId || "",
                      rpcId: rpcId || "",
                      name: fileName || "",
                      targetPath: targetPath,
                      saveAs: !!isSaveAs,
                      base64: base64
                    });
                    return;
                  }
                  if (!targetPath) {
                    if (rpcId) sendBridgeReply(rpcId, false, null, "No target file path specified for save.");
                    return;
                  }
                  try {
                    const bodyBytes = base64ToUint8Array(base64);
                    const r = await fetch(`/api/artcraft/leased-file?brain=${encodeURIComponent(brain)}&studio=${encodeURIComponent(studio)}&path=${encodeURIComponent(targetPath)}&saveId=${encodeURIComponent(saveId || "")}&saveAs=${!!isSaveAs}`, { method: "PUT", body: bodyBytes, credentials: "include" });
                    const json = r.ok ? await r.json() : null;
                    if (r.ok) {
                      activeDocPath = targetPath;
                      if (saveId && frame && frame.contentWindow) {
                        frame.contentWindow.postMessage({ type: studio + ":saved", id: saveId }, window.location.origin);
                      }
                      postToHost({ type: studio + ":saved", id: saveId || "", ok: true });
                      postToHost({ type: studio + ":dirty", dirty: false });
                      if (rpcId) sendBridgeReply(rpcId, true, json, null);
                    } else if (rpcId) {
                      sendBridgeReply(rpcId, false, null, `Save failed with HTTP ${r.status}`);
                    }
                  } catch (err) {
                    if (rpcId) sendBridgeReply(rpcId, false, null, String(err));
                  }
                }

                function connectBridgeSocket() {
                  if (bridgeSocket && (bridgeSocket.readyState === WebSocket.OPEN || bridgeSocket.readyState === WebSocket.CONNECTING)) return;
                  const wsProto = window.location.protocol === "https:" ? "wss:" : "ws:";
                  const wsUrl = `${wsProto}//${window.location.host}/artcraft/${encodeURIComponent(studio)}/bridge?brain=${encodeURIComponent(brain)}`;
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
                            const r = await fetch(`/api/artcraft/leased-file?brain=${encodeURIComponent(brain)}&studio=${encodeURIComponent(studio)}&path=${encodeURIComponent(reloadPath)}`, { credentials: "include" });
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

                function handleFromHost(raw) {
                  const msg = typeof raw === "string" ? JSON.parse(raw) : raw;
                  if (!msg || !msg.type || !frame || !frame.contentWindow) return;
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
                          const r = await fetch(`/api/artcraft/leased-file?brain=${encodeURIComponent(brain)}&studio=${encodeURIComponent(studio)}&path=${encodeURIComponent(activeDocPath)}`, { credentials: "include" });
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
                      const targetPath = (pending && pending.targetPath) || activeDocPath;
                      const isSaveAs = !!(data.saveAs || (pending && pending.saveAs));
                      await submitSaveBytes(
                        arrayBufferToBase64(data.bytes),
                        data.id || "",
                        pending ? pending.rpcId : "",
                        data.name || "",
                        targetPath,
                        isSaveAs
                      );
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
