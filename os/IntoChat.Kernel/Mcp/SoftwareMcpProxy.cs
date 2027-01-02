using System.Net;
using System.Text;
using System.Text.Json;
using IntoChat.Access;
using IntoChat.Kernel.Mcp.Tools;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Tools;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.Kernel.Mcp;

/// <summary>Serves <c>/mcp/{software}</c>: the named software's own tools, in place of the kernel's.</summary>
internal static class SoftwareMcpProxy
{
    internal const string RouteSuffix = "/mcp/{software}";
    private const string RouteValue = "software";
    private static readonly JsonElement AnyObject = ParseSchema("""{"type":"object"}""");

    internal static async ValueTask<object?> RequireSoftwareAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (Requested(http) is not { } server)
        {
            return Results.NotFound();
        }

        return server.RequiresLocalMachine && !IsLocalPage(http)
            ? Results.StatusCode(StatusCodes.Status403Forbidden)
            : await next(context).ConfigureAwait(false);
    }

    internal static Task ConfigureAsync(HttpContext http, McpServerOptions options, CancellationToken ct)
    {
        if (Requested(http) is { } server)
        {
            options.ServerInfo = new Implementation { Name = $"intochat-{server.Name}", Title = server.Title, Version = "1.0.0" };
            options.ToolCollection = null;
            options.Handlers = new McpServerHandlers
            {
                ListToolsHandler = async (_, token) => new ListToolsResult { Tools = await ListAsync(http, server, token).ConfigureAwait(false) },
                CallToolHandler = async (request, token) => await CallAsync(http, server, request.Params, token).ConfigureAwait(false),
            };
        }

        return Task.CompletedTask;
    }

    internal static BrainId Authorize(HttpContext http, McpCaller caller, ISoftwareMcpServer server)
    {
        var use = $"{server.Title} over MCP";
        if (server.RequiresLocalMachine)
        {
            return LocalBrainToolAuth.AuthorizeBrain(caller, new HttpContextAccessor { HttpContext = http }, use);
        }

        var stamped = caller.Stamp(use);
        return GuestSurface.Is(stamped)
            ? throw new UnauthorizedAccessException($"A guest session cannot use {use}.")
            : stamped.Brain;
    }

    private static ISoftwareMcpServer? Requested(HttpContext http)
        => http.Request.RouteValues[RouteValue] is string name
            ? http.RequestServices.GetRequiredService<SoftwareMcpCatalog>().Find(name)
            : null;

    private static async Task<IList<Tool>> ListAsync(HttpContext http, ISoftwareMcpServer server, CancellationToken ct)
    {
        var brain = Authorize(http, http.RequestServices.GetRequiredService<McpCaller>(), server);
        try
        {
            return [.. (await server.ListToolsAsync(brain, ct).ConfigureAwait(false)).Select(Describe)];
        }
        catch (Exception error) when (McpToolResults.Mapped(error))
        {
            throw new McpException($"{server.Title} could not list its tools: {error.Message}", error);
        }
    }

    private static Task<CallToolResult> CallAsync(HttpContext http, ISoftwareMcpServer server, CallToolRequestParams? call, CancellationToken ct)
        => McpToolResults.ExecuteAsync<SoftwareMcpCatalog>(
            async () =>
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(call?.Name);
                var brain = Authorize(http, http.RequestServices.GetRequiredService<McpCaller>(), server);
                return Wire(await server.CallToolAsync(brain, call.Name, ArgumentsOf(call), ct).ConfigureAwait(false));
            },
            http.RequestServices.GetRequiredService<ILogger<SoftwareMcpCatalog>>());

    private static Tool Describe(ToolDescriptor tool) => new()
    {
        Name = tool.Name,
        Title = tool.Title,
        Description = tool.Description,
        InputSchema = ParseSchema(tool.InputSchema),
        Annotations = new ToolAnnotations { ReadOnlyHint = tool.ReadOnly },
    };

    private static JsonElement ParseSchema(string schema)
    {
        try
        {
            using var document = JsonDocument.Parse(schema);
            return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("type", out _)
                ? document.RootElement.Clone()
                : AnyObject;
        }
        catch (JsonException)
        {
            return AnyObject;
        }
    }

    private static string ArgumentsOf(CallToolRequestParams call)
    {
        if (call.Arguments is not { Count: > 0 } arguments)
        {
            return "{}";
        }

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var (name, value) in arguments)
            {
                writer.WritePropertyName(name);
                value.WriteTo(writer);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static CallToolResult Wire(ToolResult result)
    {
        var content = new List<ContentBlock>();
        if (!string.IsNullOrEmpty(result.Text) || result.Blobs is not { Length: > 0 })
        {
            content.Add(new TextContentBlock { Text = result.Text });
        }

        content.AddRange((result.Blobs ?? []).Select(WireBlob));
        return new CallToolResult { IsError = result.IsError, Content = content };
    }

    private static ContentBlock WireBlob(ToolBlob blob)
    {
        ReadOnlyMemory<byte> data = Encoding.UTF8.GetBytes(blob.Data);
        return blob.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                ? new ImageContentBlock { Data = data, MimeType = blob.MediaType }
            : blob.MediaType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase)
                ? new AudioContentBlock { Data = data, MimeType = blob.MediaType }
            : new EmbeddedResourceBlock
            {
                Resource = new BlobResourceContents { Uri = blob.Uri ?? "resource://intochat/result", MimeType = blob.MediaType, Blob = data },
            };
    }

    // A web page reaches loopback with its own Origin, or with its own host name after DNS rebinding.
    private static bool IsLocalPage(HttpContext http)
        => IsLoopbackHost(http.Request.Host.Host)
            && (http.Request.Headers.Origin.ToString() is not { Length: > 0 } origin
                || (Uri.TryCreate(origin, UriKind.Absolute, out var page) && IsLoopbackHost(page.IdnHost)));

    private static bool IsLoopbackHost(string host)
        => string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address));
}
