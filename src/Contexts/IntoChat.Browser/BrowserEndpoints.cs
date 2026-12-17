using System.Text.Json.Serialization;
using IntoChat.OS.Modules.AI.Browser;
using IntoChat.OS.Modules.AI.Browser.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.OS.Modules.AI.Browser.Presentation;

public static class BrowserEndpoints
{
    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapPost("/api/browser/sessions", (BrowserSessionRegistry registry) =>
        {
            var session = registry.CreateSession();
            return Results.Json(
                new CreateBrowserSessionResponse(session.SessionId, session.CurrentUrl),
                BrowserEndpointsJsonContext.Default.CreateBrowserSessionResponse);
        });

        endpoints.MapPost("/api/browser/sessions/{id}/open", async (
            string id,
            BrowserOpenRequest request,
            BrowserSessionRegistry registry,
            CancellationToken ct) =>
        {
            if (!registry.TryGet(id, out var session))
            {
                return Results.NotFound();
            }

            var result = await session.OpenAsync(request.Url, ct).ConfigureAwait(false);
            return Results.Json(result, BrowserEndpointsJsonContext.Default.BrowserActionResult);
        });

        endpoints.MapGet("/api/browser/sessions/{id}/snapshot", async (
            string id,
            BrowserSessionRegistry registry,
            CancellationToken ct) =>
        {
            if (!registry.TryGet(id, out var session))
            {
                return Results.NotFound();
            }

            var tree = await session.SnapshotAccessibilityTreeAsync(ct).ConfigureAwait(false);
            return Results.Json(tree, BrowserEndpointsJsonContext.Default.BrowserAccessibilityNode);
        });

        endpoints.MapGet("/api/browser/sessions/{id}/frame", async (
            string id,
            BrowserSessionRegistry registry,
            CancellationToken ct) =>
        {
            if (!registry.TryGet(id, out var session))
            {
                return Results.NotFound();
            }

            var frame = await session.CaptureFrameAsync(ct).ConfigureAwait(false);
            return frame.ImageBytes.Length > 0
                ? Results.File(frame.ImageBytes, frame.ContentType)
                : Results.NoContent();
        });

        endpoints.MapPost("/api/browser/sessions/{id}/click", async (
            string id,
            BrowserClickRequest request,
            BrowserSessionRegistry registry,
            CancellationToken ct) =>
        {
            if (!registry.TryGet(id, out var session))
            {
                return Results.NotFound();
            }

            var result = !string.IsNullOrWhiteSpace(request.Selector)
                ? await session.ClickSelectorAsync(request.Selector, ct).ConfigureAwait(false)
                : await session.ClickAsync(request.Nx ?? 0.5, request.Ny ?? 0.5, ct).ConfigureAwait(false);
            return Results.Json(result, BrowserEndpointsJsonContext.Default.BrowserActionResult);
        });

        endpoints.MapPost("/api/browser/sessions/{id}/type", async (
            string id,
            BrowserTypeRequest request,
            BrowserSessionRegistry registry,
            CancellationToken ct) =>
        {
            if (!registry.TryGet(id, out var session))
            {
                return Results.NotFound();
            }

            var result = await session.TypeAsync(request.Text, request.PressEnter, ct).ConfigureAwait(false);
            return Results.Json(result, BrowserEndpointsJsonContext.Default.BrowserActionResult);
        });

        endpoints.MapDelete("/api/browser/sessions/{id}", async (
            string id,
            BrowserSessionRegistry registry) =>
        {
            var removed = await registry.CloseAsync(id).ConfigureAwait(false);
            return removed ? Results.NoContent() : Results.NotFound();
        });
    }
}

public sealed record CreateBrowserSessionResponse(string SessionId, string CurrentUrl);
public sealed record BrowserOpenRequest(string Url);
public sealed record BrowserClickRequest(double? Nx = null, double? Ny = null, string? Selector = null);
public sealed record BrowserTypeRequest(string Text, bool PressEnter = false);

[JsonSerializable(typeof(CreateBrowserSessionResponse))]
[JsonSerializable(typeof(BrowserOpenRequest))]
[JsonSerializable(typeof(BrowserClickRequest))]
[JsonSerializable(typeof(BrowserTypeRequest))]
[JsonSerializable(typeof(BrowserActionResult))]
[JsonSerializable(typeof(BrowserAccessibilityNode))]
[JsonSerializable(typeof(IReadOnlyList<BrowserAccessibilityNode>))]
internal sealed partial class BrowserEndpointsJsonContext : JsonSerializerContext;
