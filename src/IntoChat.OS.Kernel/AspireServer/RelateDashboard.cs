using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Runtime.Http;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Kernel.Mcp;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;

namespace IntoChat.OS.Kernel.AspireServer;

public static class RelateDashboard
{
    public const string Path = "/relate";
    public const string TrailingPath = "/relate/";
    public const string QueryApiPath = "/relate/api/query";
    public const string GraphApiPath = "/relate/api/graph";
    public const string AllowWritesKey = "IntoChatOS:RelateStudio:AllowWrites";

    internal static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(5);
    internal const int MaxRows = 1000;
    internal const int MaxRequestBytes = 64 * 1024;
    internal const int MaxCypherLength = 16 * 1024;
    internal const int MaxParameters = 64;
    internal const int MaxResponseBytes = 4 * 1024 * 1024;
    internal const int MaxSnapshotNodes = 500;
    internal const int MaxSnapshotRelationships = 1000;

    private const string TimeoutMessage = "The query exceeded the studio's 5 second limit.";
    private const string StudioResourceName = "IntoChat.OS.Kernel.AspireServer.RelateStudio.html";
    private static readonly Lazy<string> StudioTemplate = new(LoadStudioHtml);

    internal static readonly string KernelOwnerBrain = BrainScope.Create(AccountSession.DefaultLogin, AccountSession.DefaultLogin).Id;

    public static WebApplication MapRelateDashboard(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (MapsOn(app.Services.GetRequiredService<IntoChatOSServerBuilder>().Dashboard, app.Configuration[IntoChatOSNames.TopologyKey]))
        {
            MapRelateEndpoints(app, app.Configuration.GetValue(AllowWritesKey, false));
        }

        return app;
    }

    internal static bool MapsOn(bool dashboard, string? topology)
        => dashboard && IntoChatOSNames.UsesLocalModuleDefaults(topology);

    internal static bool IsOwnerInPerson(Caller? caller)
        => caller is not null
            && caller.IsPersonInPerson(caller.Brain)
            && caller.IsOwnerPresent
            && !GuestSurface.Is(caller);

    internal static void MapRelateEndpoints(IEndpointRouteBuilder endpoints, bool allowWrites = false, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var limit = timeout ?? QueryTimeout;
        var group = endpoints.MapGroup(Path)
            .ExcludeFromDescription()
            .AddEndpointFilter(FilterOwnerAsync);

        _ = group.MapGet("/", ServeStudioPage);
        _ = group.MapGet("/api/graph", (HttpContext http, IRelateGraphs graphs, ICallerAmbient callers) => GetGraphAsync(http, graphs, callers, limit));
        _ = group.MapPost("/api/query", (HttpContext http, IRelateGraphs graphs, ICallerAmbient callers) => PostQueryAsync(http, graphs, callers, allowWrites, limit));
    }

    private static async ValueTask<object?> FilterOwnerAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var headers = http.Response.Headers;
        headers.CacheControl = "no-store";
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "same-origin";
        var caller = http.RequestServices.GetService<ICallerAmbient>()?.Current;
        if (caller is null) { return Results.Unauthorized(); }
        var brain = caller.Brain.Value;
        if (await BrainRouteGroups.Decide(http, brain).ConfigureAwait(false) is { } denied)
        {
            return denied is IStatusCodeHttpResult { StatusCode: StatusCodes.Status401Unauthorized } ? denied : OwnerPresenceRequired();
        }

        var stood = BrainRouteGroups.Stood(http, brain);
        if (!IsOwnerInPerson(stood) || !string.Equals(brain, KernelOwnerBrain, StringComparison.Ordinal))
        {
            return OwnerPresenceRequired();
        }

        using (http.RequestServices.GetRequiredService<EdgeAuthority>().Enter(stood!))
        {
            return await next(context).ConfigureAwait(false);
        }
    }

    private static IResult ServeStudioPage(HttpContext http)
    {
        var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18));
        var headers = http.Response.Headers;
        headers.ContentSecurityPolicy =
            $"default-src 'none'; script-src 'nonce-{nonce}'; style-src 'nonce-{nonce}'; connect-src 'self'; img-src 'self' data:; " +
            "base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
        headers.XFrameOptions = "DENY";
        return Results.Content(StudioTemplate.Value.Replace("{{NONCE}}", nonce, StringComparison.Ordinal), "text/html; charset=utf-8");
    }

    private static async Task<IResult> GetGraphAsync(HttpContext http, IRelateGraphs graphs, ICallerAmbient callers, TimeSpan limit)
    {
        var graph = graphs.For(callers.Current?.Brain
            ?? throw new UnauthorizedAccessException("RelateDB answers only a stamped caller, from that caller's own brain."));
        var maxNodes = Math.Clamp(int.TryParse(http.Request.Query["maxNodes"], out var n) ? n : 250, 1, MaxSnapshotNodes);
        var maxRels = Math.Clamp(int.TryParse(http.Request.Query["maxRelationships"], out var r) ? r : 500, 1, MaxSnapshotRelationships);
        try
        {
            var snapshot = await graph.SnapshotAsync(maxNodes, maxRels, http.RequestAborted).WaitAsync(limit, http.RequestAborted).ConfigureAwait(false);
            return Results.Json(ToWireSnapshot(snapshot), KernelAotJsonContext.Default.RelateGraphSnapshotWire);
        }
        catch (TimeoutException)
        {
            return ErrorJson(TimeoutMessage, StatusCodes.Status504GatewayTimeout);
        }
    }

    private static async Task<IResult> PostQueryAsync(HttpContext http, IRelateGraphs graphs, ICallerAmbient callers, bool allowWrites, TimeSpan limit)
    {
        var graph = graphs.For(callers.Current?.Brain
            ?? throw new UnauthorizedAccessException("RelateDB answers only a stamped caller, from that caller's own brain."));
        if (ValidateQueryRequest(http) is { } validationError) { return validationError; }
        var (body, bodyError) = await ReadQueryBodyAsync(http.Request, http.RequestAborted).ConfigureAwait(false);
        if (bodyError is not null || body is null) { return bodyError!; }
        return await ExecuteQueryAsync(http, graph, body, allowWrites, limit).ConfigureAwait(false);
    }

    private static IResult? ValidateQueryRequest(HttpContext http)
    {
        if (!IsJson(http.Request)) { return ErrorJson("Content-Type must be application/json.", StatusCodes.Status415UnsupportedMediaType); }
        if (!IsSameOrigin(http.Request)) { return ErrorJson("Cross-origin requests are refused.", StatusCodes.Status403Forbidden); }
        return null;
    }

    private static async Task<(RelateQueryWireRequest? Body, IResult? Error)> ReadQueryBodyAsync(HttpRequest request, CancellationToken ct)
    {
        var bytes = await ReadBoundedAsync(request, ct).ConfigureAwait(false);
        if (bytes is null) { return (null, ErrorJson("Request body is too large.", StatusCodes.Status413PayloadTooLarge)); }
        try
        {
            var body = JsonSerializer.Deserialize(bytes, KernelMcpJsonContext.Default.RelateQueryWireRequest);
            if (body is null || string.IsNullOrWhiteSpace(body.Cypher))
            {
                return (null, Results.BadRequest(new ApiErrorResponse("Request body must contain a non-empty 'cypher' query.")));
            }
            if (body.Cypher.Length > MaxCypherLength || body.Parameters is { Count: > MaxParameters })
            {
                return (null, ErrorJson("The query or its parameters exceed the studio's limits.", StatusCodes.Status413PayloadTooLarge));
            }
            return (body, null);
        }
        catch (JsonException)
        {
            return (null, Results.BadRequest(new ApiErrorResponse("Invalid JSON payload.")));
        }
    }

    private static async Task<IResult> ExecuteQueryAsync(HttpContext http, IRelateGraphStore graph, RelateQueryWireRequest body, bool allowWrites, TimeSpan limit)
    {
        var parameters = body.Parameters?.ToDictionary(static kv => kv.Key, static kv => (object?)kv.Value, StringComparer.Ordinal);
        var clock = http.RequestServices.GetKeyedService<TimeProvider>(typeof(RelateDashboard)) ?? TimeProvider.System;
        try
        {
            var result = await graph.QueryBoundedAsync(body.Cypher!, parameters, new RelateQueryBounds(MaxRows, allowWrites), http.RequestAborted)
                .WaitAsync(limit, clock, http.RequestAborted).ConfigureAwait(false);
            var payload = JsonSerializer.SerializeToUtf8Bytes(ToWireResult(result), KernelAotJsonContext.Default.RelateQueryResultWire);
            return payload.Length > MaxResponseBytes
                ? ErrorJson("The result is too large; narrow the query or add a LIMIT.", StatusCodes.Status413PayloadTooLarge)
                : Results.Bytes(payload, "application/json; charset=utf-8");
        }
        catch (TimeoutException)
        {
            return ErrorJson(TimeoutMessage, StatusCodes.Status504GatewayTimeout);
        }
    }

    private static RelateGraphSnapshotWire ToWireSnapshot(RelateGraphSnapshot s) => new(
        [.. s.Nodes.Select(static n => new RelateGraphNodeWire(n.ElementId, n.Labels, KernelAotJsonContext.ToJsonObject(n.Properties)))],
        [.. s.Relationships.Select(static r => new RelateGraphRelationshipWire(r.ElementId, r.Type, r.StartNodeElementId, r.EndNodeElementId, KernelAotJsonContext.ToJsonObject(r.Properties)))],
        s.LabelCounts, s.IsAvailable, s.UnavailableReason);

    private static RelateQueryResultWire ToWireResult(RelateQueryResult r) => new(
        r.Succeeded, r.Columns, [.. r.Rows.Select(KernelAotJsonContext.ToJsonObject)], r.Truncated, r.ElapsedMs,
        new RelateQueryCountersWire((int)r.NodesCreated, (int)r.NodesDeleted, (int)r.RelationshipsCreated, (int)r.RelationshipsDeleted, (int)r.PropertiesSet), r.Error);

    private static IResult OwnerPresenceRequired() => ErrorJson("owner presence required", StatusCodes.Status403Forbidden);

    private static IResult ErrorJson(string message, int statusCode)
        => Results.Json(new ApiErrorResponse(message), KernelMcpJsonContext.Default.ApiErrorResponse, statusCode: statusCode);

    private static bool IsJson(HttpRequest request)
        => MediaTypeHeaderValue.TryParse(request.ContentType, out var type)
            && string.Equals(type.MediaType.Value, "application/json", StringComparison.OrdinalIgnoreCase);

    internal static bool IsSameOrigin(HttpRequest request)
    {
        var claimed = request.Headers.Origin.ToString();
        if (string.IsNullOrEmpty(claimed) || string.Equals(claimed, "null", StringComparison.Ordinal))
        {
            claimed = request.Headers.Referer.ToString();
        }
        if (!Uri.TryCreate(claimed, UriKind.Absolute, out var origin) || !request.Host.HasValue) { return false; }
        if (!Uri.TryCreate($"{request.Scheme}://{request.Host.Value}", UriKind.Absolute, out var self)) { return false; }
        return string.Equals(origin.Scheme, self.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(origin.Host, self.Host, StringComparison.OrdinalIgnoreCase)
            && origin.Port == self.Port;
    }

    private static async Task<byte[]?> ReadBoundedAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.ContentLength > MaxRequestBytes) { return null; }
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaxRequestBytes) { return null; }
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private static string LoadStudioHtml()
    {
        using var stream = typeof(RelateDashboard).Assembly.GetManifestResourceStream(StudioResourceName)
            ?? throw new InvalidOperationException($"Missing embedded resource '{StudioResourceName}'.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
