using IntoChat.Host.Http.Surface;
using ArtCraft.Suite;
using IntoChat.Modules.Microsoft.Playwright;
using Microsoft.AspNetCore.Http;

namespace IntoChat.Modules.Apps;

internal static partial class ArtCraftWebEndpoints
{
    private static readonly StudioMountHandshake DefaultMountHandshake = new();

    static ArtCraftWebEndpoints()
    {
        IntoChat.Modules.AI.Agents.Tools.StudioMountWaiterRegistry.Register(WaitForStudioBridgeReadyAsync);
    }

    internal static StudioMountHandshake MountHandshake => DefaultMountHandshake;

    public static Task<bool> WaitForStudioBridgeReadyAsync(
        string brain, string studioId, TimeSpan timeout, TimeProvider? timeProvider = null, CancellationToken ct = default)
        => DefaultMountHandshake.WaitForBridgeReadyAsync(brain, studioId, timeout, timeProvider ?? TimeProvider.System, ct);

    internal static IResult? AuthorizeStudioCaller(HttpContext context, string brain, out int denialStatusCode)
    {
        if (string.IsNullOrWhiteSpace(brain) || !BrainId.IsValid(brain))
        {
            denialStatusCode = StatusCodes.Status400BadRequest;
            return EndpointErrorResults.Error(denialStatusCode, "Valid brain identifier is required.");
        }

        if (HttpCaller.Current(context) is not { } caller)
        {
            denialStatusCode = StatusCodes.Status401Unauthorized;
            return EndpointErrorResults.Error(denialStatusCode, "Authenticated caller required.");
        }

        if (!string.Equals(caller.Brain.Value, brain, StringComparison.OrdinalIgnoreCase))
        {
            denialStatusCode = StatusCodes.Status403Forbidden;
            return EndpointErrorResults.Error(denialStatusCode, "Caller brain does not match requested studio brain.");
        }

        denialStatusCode = StatusCodes.Status200OK;
        return null;
    }

    private static async Task<IResult> MarkBridgeReadyAsync(string brain, string studioId, HttpContext context, CancellationToken ct)
    {
        if (AuthorizeStudioCaller(context, brain, out _) is { } denial) { return denial; }
        var norm = ArtCraftCatalog.NormalizeAppId(studioId);
        if (!ArtCraftCatalog.TryGet(norm, out var descriptor))
        {
            return EndpointErrorResults.Error(StatusCodes.Status404NotFound, $"Unknown ArtCraft studio '{studioId}'.");
        }

        StudioBridgeReadyRequest? payload = null;
        if (context.Request.ContentLength is > 0)
        {
            try { payload = await JsonSerializer.DeserializeAsync(context.Request.Body, StudioBridgeJsonContext.Default.StudioBridgeReadyRequest, ct).ConfigureAwait(false); }
            catch (JsonException) { payload = null; }
        }

        var handshake = context.RequestServices.GetService(typeof(StudioMountHandshake)) as StudioMountHandshake ?? DefaultMountHandshake;
        var status = handshake.MarkBridgeReady(brain, descriptor.Id, payload?.WindowId, payload?.DocumentPath, ArtCraftStudioAssets.ClockOf(context).GetUtcNow());
        return TypedResults.Json(status, StudioBridgeJsonContext.Default.StudioBridgeReadyResponse);
    }

    private static IResult GetBridgeReady(string brain, string studioId, HttpContext context)
    {
        if (AuthorizeStudioCaller(context, brain, out _) is { } denial) { return denial; }
        var norm = ArtCraftCatalog.NormalizeAppId(studioId);
        if (!ArtCraftCatalog.TryGet(norm, out var descriptor))
        {
            return EndpointErrorResults.Error(StatusCodes.Status404NotFound, $"Unknown ArtCraft studio '{studioId}'.");
        }

        var handshake = context.RequestServices.GetService(typeof(StudioMountHandshake)) as StudioMountHandshake ?? DefaultMountHandshake;
        var status = handshake.TryGetStatus(brain, descriptor.Id) ?? new StudioBridgeReadyResponse(false, brain, descriptor.Id, null, null, null);
        return TypedResults.Json(status, StudioBridgeJsonContext.Default.StudioBridgeReadyResponse);
    }

    private static async Task<IResult> GetStudioStateAsync(string brain, string studioId, HttpContext context, CancellationToken ct)
    {
        if (AuthorizeStudioCaller(context, brain, out _) is { } denial) { return denial; }
        var norm = ArtCraftCatalog.NormalizeAppId(studioId);
        if (!ArtCraftCatalog.TryGet(norm, out var descriptor))
        {
            return EndpointErrorResults.Error(StatusCodes.Status404NotFound, $"Unknown ArtCraft studio '{studioId}'.");
        }

        var engine = context.RequestServices.GetService(typeof(ArtCraftHeadlessWorkspaceEngine)) as ArtCraftHeadlessWorkspaceEngine
            ?? new ArtCraftHeadlessWorkspaceEngine(clock: ArtCraftStudioAssets.ClockOf(context));
        var doc = context.Request.Query["doc"].FirstOrDefault();
        var stateJson = await engine.ReadStateJsonAsync(brain, descriptor.Id, doc, ct).ConfigureAwait(false);
        return Results.Content(stateJson, "application/json; charset=utf-8");
    }

    private static async Task AcceptStudioLoopbackRpcAsync(string brain, string studioId, HttpContext context, CancellationToken ct)
    {
        if (AuthorizeStudioCaller(context, brain, out var statusCode) is not null) { context.Response.StatusCode = statusCode; return; }
        var norm = ArtCraftCatalog.NormalizeAppId(studioId);
        if (!ArtCraftCatalog.TryGet(norm, out var descriptor)) { context.Response.StatusCode = StatusCodes.Status404NotFound; return; }
        if (!context.WebSockets.IsWebSocketRequest) { context.Response.StatusCode = StatusCodes.Status400BadRequest; return; }
        var windowId = context.Request.Query["windowId"].FirstOrDefault() ?? Guid.NewGuid().ToString("N");
        var handshake = context.RequestServices.GetService(typeof(StudioMountHandshake)) as StudioMountHandshake ?? DefaultMountHandshake;
        handshake.MarkBridgeReady(brain, descriptor.Id, windowId, context.Request.Query["doc"].FirstOrDefault(), ArtCraftStudioAssets.ClockOf(context).GetUtcNow());
        using var socket = await context.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
        await StudioLoopbackWebViewRpc.RegisterWebSocketSessionAsync(brain, descriptor.Id, windowId, socket, ct).ConfigureAwait(false);
    }
}
