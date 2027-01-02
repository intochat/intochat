using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using IntoChat.Sdk.Identity;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Nvidia.Software.Spark.Internal;

internal static class NvidiaSparkEndpoints
{
    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup(string.Empty)
            .AllowAnonymous()
            .WithMetadata(GuestSurface.Door.Instance);

        group.MapGet("/cluster/health", (HttpContext http, NvidiaSparkClusterService cluster, SparkStatusCache status) =>
        {
            if (!cluster.Options.HostMode) { return Results.NotFound(); }
            if (!IsPrivateOrLoopback(http)) { return Results.Unauthorized(); }
            return Results.Json(status.GetHealth(), NvidiaSparkJsonContext.Default.SparkClusterHealthWire);
        });

        group.MapGet("/cluster/status", (HttpContext http, NvidiaSparkClusterService cluster, SparkStatusCache status) =>
        {
            if (!cluster.Options.HostMode) { return Results.NotFound(); }
            if (!IsPrivateOrLoopback(http)) { return Results.Unauthorized(); }
            return Results.Json(status.GetStatus(), NvidiaSparkJsonContext.Default.SparkClusterStatusWire);
        });

        group.MapGet("/cluster/metrics", (HttpContext http, NvidiaSparkClusterService cluster, NvidiaSparkMetrics metrics, int? limit) =>
        {
            if (!cluster.Options.HostMode) { return Results.NotFound(); }
            if (!IsPrivateOrLoopback(http)) { return Results.Unauthorized(); }
            return Results.Json(metrics.Snapshot(limit ?? 2000), NvidiaSparkJsonContext.Default.SparkMetricsResponseWire);
        });

        group.MapPost("/cluster/metrics/reset", (HttpContext http, NvidiaSparkClusterService cluster, NvidiaSparkMetrics metrics) =>
        {
            if (!cluster.Options.HostMode) { return Results.NotFound(); }
            if (!IsPrivateOrLoopback(http)) { return Results.Unauthorized(); }
            return Results.Json(metrics.Reset(), NvidiaSparkJsonContext.Default.SparkResetResponseWire);
        });

        group.MapGet("/v1/models", (HttpContext http, NvidiaSparkClusterService cluster, SparkStatusCache status) =>
        {
            if (!cluster.Options.HostMode) { return Results.NotFound(); }
            if (!IsPrivateOrLoopback(http)) { return Results.Unauthorized(); }
            return Results.Json(status.GetModels(), NvidiaSparkJsonContext.Default.SparkModelsResponseWire);
        });

        group.MapPost("/v1/chat/completions", ProxyChatCompletionsAsync);
        group.MapPost("/v1/images/generations", GenerateImageAsync);
        group.MapGet("/v1/voice/ws", HandleVoiceWebSocketAsync);
    }

    internal static bool IsPrivateOrLoopback(HttpContext http)
    {
        var ip = http.Connection.RemoteIpAddress;
        if (ip is null || IPAddress.IsLoopback(ip)) { return true; }
        if (ip.IsIPv4MappedToIPv6) { ip = ip.MapToIPv4(); }
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return b[0] == 10
                || b[0] == 127
                || (b[0] == 172 && b[1] is >= 16 and <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 100 && b[1] is >= 64 and <= 127); // Tailscale CGNAT
        }

        return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal;
    }

    private static async Task ProxyChatCompletionsAsync(
        HttpContext http,
        NvidiaSparkClusterService cluster,
        NvidiaSparkMetrics metrics,
        IHttpClientFactory httpFactory,
        CancellationToken ct)
    {
        if (!cluster.Options.HostMode)
        {
            http.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        if (!IsPrivateOrLoopback(http))
        {
            http.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        using var bodyDoc = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: ct).ConfigureAwait(false);
        var root = bodyDoc.RootElement;
        var requested = root.TryGetProperty("model", out var mp) && mp.ValueKind == JsonValueKind.String
            ? mp.GetString() ?? "intochat/auto"
            : "intochat/auto";
        var lower = requested.Trim().ToLowerInvariant();
        var stream = root.TryGetProperty("stream", out var sp) && sp.ValueKind == JsonValueKind.True;
        var useMuse = HasImageContent(root) || lower is "muse-glimmer-1.5-uncensored" or "muse-glimmer-1.5" or "intochat/uncensored" or "intochat/vision";

        Uri upstreamBase;
        string resolvedModel;
        if (useMuse)
        {
            if (!await cluster.EnsureMuseRunningAsync(ct).ConfigureAwait(false))
            {
                http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                await http.Response.WriteAsync("{\"error\":\"Muse Glimmer on-demand startup failed or timed out.\"}", ct).ConfigureAwait(false);
                return;
            }

            upstreamBase = cluster.Options.LlamaEndpoint;
            resolvedModel = "muse-glimmer-1.5-uncensored";
        }
        else
        {
            upstreamBase = cluster.Options.VllmEndpoint;
            resolvedModel = "deepseek-v4-flash";
        }

        var rewrittenBody = RewriteChatPayload(root, resolvedModel, stream, cluster.Options.MaxModelLen);
        var client = httpFactory.CreateClient(NvidiaSparkClusterService.HttpClientName);
        using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(upstreamBase, "/v1/chat/completions"))
        {
            Content = new ByteArrayContent(rewrittenBody),
        };
        req.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");

        double? ttftMs = null;
        var promptToks = 0;
        var compToks = 0;
        var totalToks = 0;
        var toolNames = new SortedDictionary<int, string>();
        var ended = false;
        var sw = Stopwatch.StartNew();
        try
        {
            using var upstreamResp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            http.Response.StatusCode = (int)upstreamResp.StatusCode;

            if (!stream)
            {
                var respBytes = await upstreamResp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                ended = true;
                RecordNonStreamMetrics(metrics, cluster.Clock, requested, resolvedModel, (int)upstreamResp.StatusCode, sw.Elapsed.TotalMilliseconds, respBytes);
                http.Response.ContentType = "application/json";
                await http.Response.Body.WriteAsync(respBytes, ct).ConfigureAwait(false);
                return;
            }

            http.Response.ContentType = "text/event-stream";
            http.Response.Headers.CacheControl = "no-cache";

            await using var upstreamStream = await upstreamResp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var reader = new StreamReader(upstreamStream, Encoding.UTF8);
            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);

                // A caller may hang up as soon as it has the last line.
                ended |= line is null or "data: [DONE]";
                if (line is null) { break; }

                var lineBytes = Encoding.UTF8.GetBytes(line + "\n");
                await http.Response.Body.WriteAsync(lineBytes, ct).ConfigureAwait(false);
                if (line.Length == 0) { await http.Response.Body.FlushAsync(ct).ConfigureAwait(false); }

                if (line.StartsWith("data: ", StringComparison.Ordinal) && line != "data: [DONE]")
                {
                    ParseSseTelemetry(line[6..], sw, ref ttftMs, ref promptToks, ref compToks, ref totalToks, toolNames);
                }
            }
        }
        finally
        {
            // A request that its caller stopped, or that the engine broke off, used the engine too.
            if (stream || !ended)
            {
                var wallMs = Math.Max(sw.Elapsed.TotalMilliseconds, 1.0);
                metrics.Record(new SparkMetricEntryWire(
                    cluster.Clock.GetUtcNow().ToUnixTimeMilliseconds() / 1000.0,
                    "/v1/chat/completions",
                    requested,
                    resolvedModel,
                    stream,
                    ended ? http.Response.StatusCode : BrokenOffStatus(ct),
                    Math.Round(wallMs, 2),
                    ttftMs is { } t ? Math.Round(t, 2) : null,
                    promptToks,
                    compToks,
                    totalToks > 0 ? totalToks : promptToks + compToks,
                    compToks > 0 ? Math.Round(compToks / (wallMs / 1000.0), 2) : null,
                    toolNames.Count,
                    [.. toolNames.Values]));
            }
        }
    }

    private static int BrokenOffStatus(CancellationToken ct)
        => ct.IsCancellationRequested ? StatusCodes.Status499ClientClosedRequest : StatusCodes.Status500InternalServerError;

    private static async Task<IResult> GenerateImageAsync(
        HttpContext http,
        NvidiaSparkClusterService cluster,
        NvidiaSparkMetrics metrics,
        CancellationToken ct)
    {
        if (!cluster.Options.HostMode) { return Results.NotFound(); }
        if (!IsPrivateOrLoopback(http)) { return Results.Unauthorized(); }
        using var doc = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: ct).ConfigureAwait(false);
        var root = doc.RootElement;
        var prompt = root.TryGetProperty("prompt", out var pProp) && pProp.ValueKind == JsonValueKind.String
            ? pProp.GetString()?.Trim()
            : null;
        if (string.IsNullOrWhiteSpace(prompt))
        {
            return Results.BadRequest("prompt is required");
        }

        var width = 512;
        var height = 512;
        if (root.TryGetProperty("size", out var sProp) && sProp.ValueKind == JsonValueKind.String)
        {
            var parts = (sProp.GetString() ?? "512x512").Split('x', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h))
            {
                width = w;
                height = h;
            }
        }

        var steps = root.TryGetProperty("steps", out var stProp) && stProp.TryGetInt32(out var st) ? st : 4;
        var sw = Stopwatch.StartNew();
        try
        {
            var b64 = await cluster.GenerateImageBase64Async(prompt, width, height, steps, ct).ConfigureAwait(false);
            Record(200);
            var payload = new SparkImageResponseWire(cluster.Clock.GetUtcNow().ToUnixTimeSeconds(), [new SparkImageDataWire(b64)]);
            return Results.Json(payload, NvidiaSparkJsonContext.Default.SparkImageResponseWire);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            Record(StatusCodes.Status499ClientClosedRequest);
            throw;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested || ex is not OperationCanceledException)
        {
            Record(StatusCodes.Status500InternalServerError);
            return Results.Problem(ex.Message, statusCode: StatusCodes.Status500InternalServerError);
        }

        void Record(int status) => metrics.Record(new SparkMetricEntryWire(
            cluster.Clock.GetUtcNow().ToUnixTimeMilliseconds() / 1000.0,
            "/v1/images/generations",
            "flux-schnell",
            "flux-schnell",
            false,
            status,
            Math.Round(sw.Elapsed.TotalMilliseconds, 2),
            null,
            0,
            0,
            0,
            null,
            0,
            []));
    }

    private static async Task<IResult> HandleVoiceWebSocketAsync(
        HttpContext http,
        NvidiaSparkClusterService cluster,
        NvidiaSparkPersonaPlexBridge bridge,
        CancellationToken ct)
    {
        if (!cluster.Options.HostMode) { return Results.NotFound(); }
        if (!IsPrivateOrLoopback(http)) { return Results.Unauthorized(); }
        if (!http.WebSockets.IsWebSocketRequest) { return Results.BadRequest("WebSocket required."); }

        var voice = http.Request.Query["voice"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(voice)) { voice = "NATF2.pt"; }
        var prompt = http.Request.Query["prompt"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(prompt)) { prompt = "You are Ino, a helpful personal AI assistant."; }
        var inRate = int.TryParse(http.Request.Query["input_rate"].FirstOrDefault(), out var r1) ? r1 : 24_000;
        var outRate = int.TryParse(http.Request.Query["output_rate"].FirstOrDefault(), out var r2) ? r2 : 24_000;

        using var ws = await http.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
        try
        {
            await bridge.RunAsync(ws, cluster.Options.PersonaPlexWsEndpoint, voice, prompt, inRate, outRate, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or System.Net.WebSockets.WebSocketException or IOException)
        {
        }
        return Results.Empty;
    }

    private static bool HasImageContent(JsonElement root)
    {
        if (!root.TryGetProperty("messages", out var msgs) || msgs.ValueKind != JsonValueKind.Array) { return false; }
        foreach (var msg in msgs.EnumerateArray())
        {
            if (!msg.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) { continue; }
            foreach (var part in content.EnumerateArray())
            {
                if (part.TryGetProperty("type", out var t) && string.Equals(t.GetString(), "image_url", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        return false;
    }

    internal static byte[] RewriteChatPayload(JsonElement root, string resolvedModel, bool stream, int maxModelLen = 12_288)
    {
        var estPromptTokens = EstimatePromptTokens(root);
        var safeMaxTokens = Math.Max(256, maxModelLen - estPromptTokens - 256);

        using var ms = new MemoryStream();
        using var writer = new Utf8JsonWriter(ms);
        writer.WriteStartObject();
        var hasStreamOpts = false;
        foreach (var prop in root.EnumerateObject())
        {
            if (prop.NameEquals("model"))
            {
                writer.WriteString("model", resolvedModel);
            }
            else if ((prop.NameEquals("max_tokens") || prop.NameEquals("max_completion_tokens"))
                && prop.Value.ValueKind == JsonValueKind.Number
                && prop.Value.TryGetInt32(out var requestedMax))
            {
                writer.WriteNumber(prop.Name, Math.Min(requestedMax, safeMaxTokens));
            }
            else
            {
                if (prop.NameEquals("stream_options")) { hasStreamOpts = true; }
                prop.WriteTo(writer);
            }
        }

        if (stream && !hasStreamOpts)
        {
            writer.WritePropertyName("stream_options");
            writer.WriteStartObject();
            writer.WriteBoolean("include_usage", true);
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
        writer.Flush();
        return ms.ToArray();
    }

    private static int EstimatePromptTokens(JsonElement root)
    {
        var chars = 0;
        if (root.TryGetProperty("messages", out var msgs) && msgs.ValueKind == JsonValueKind.Array)
        {
            foreach (var msg in msgs.EnumerateArray())
            {
                chars += 16;
                chars += msg.GetRawText().Length;
            }
        }

        if (root.TryGetProperty("tools", out var tools) && tools.ValueKind == JsonValueKind.Array)
        {
            chars += tools.GetRawText().Length;
        }

        return Math.Max(0, (chars + 2) / 3);
    }

    private static void ParseSseTelemetry(
        string json,
        Stopwatch sw,
        ref double? ttftMs,
        ref int promptToks,
        ref int compToks,
        ref int totalToks,
        SortedDictionary<int, string> toolNames)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
            {
                if (usage.TryGetProperty("prompt_tokens", out var pt) && pt.TryGetInt32(out var p)) { promptToks = p; }
                if (usage.TryGetProperty("completion_tokens", out var ctProp) && ctProp.TryGetInt32(out var c)) { compToks = c; }
                if (usage.TryGetProperty("total_tokens", out var tt) && tt.TryGetInt32(out var tot)) { totalToks = tot; }
            }

            if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array)
            {
                foreach (var ch in choices.EnumerateArray())
                {
                    if (!ch.TryGetProperty("delta", out var delta) || delta.ValueKind != JsonValueKind.Object) { continue; }
                    if (ttftMs is null
                        && ((delta.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String && c.GetString()?.Length > 0)
                            || (delta.TryGetProperty("reasoning", out var r2) && r2.ValueKind == JsonValueKind.String && r2.GetString()?.Length > 0)
                            || (delta.TryGetProperty("reasoning_content", out var r) && r.ValueKind == JsonValueKind.String && r.GetString()?.Length > 0)
                            || delta.TryGetProperty("tool_calls", out _)))
                    {
                        ttftMs = sw.Elapsed.TotalMilliseconds;
                    }

                    if (delta.TryGetProperty("tool_calls", out var tcs) && tcs.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var tc in tcs.EnumerateArray())
                        {
                            var idx = tc.TryGetProperty("index", out var ip) && ip.TryGetInt32(out var iv) ? iv : 0;
                            if (tc.TryGetProperty("function", out var fn)
                                && fn.TryGetProperty("name", out var np)
                                && np.ValueKind == JsonValueKind.String)
                            {
                                var name = np.GetString();
                                if (!string.IsNullOrWhiteSpace(name)) { toolNames[idx] = name; }
                            }
                        }
                    }
                }
            }
        }
        catch (JsonException)
        {
        }
    }

    private static void RecordNonStreamMetrics(
        NvidiaSparkMetrics metrics,
        TimeProvider clock,
        string requested,
        string resolvedModel,
        int status,
        double wallMs,
        byte[] respBytes)
    {
        var promptToks = 0;
        var compToks = 0;
        var totalToks = 0;
        var toolNames = new List<string>();
        if (status < 400 && respBytes.Length > 0)
        {
            try
            {
                using var doc = JsonDocument.Parse(respBytes);
                var root = doc.RootElement;
                if (root.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object)
                {
                    if (u.TryGetProperty("prompt_tokens", out var p) && p.TryGetInt32(out var pv)) { promptToks = pv; }
                    if (u.TryGetProperty("completion_tokens", out var c) && c.TryGetInt32(out var cv)) { compToks = cv; }
                    if (u.TryGetProperty("total_tokens", out var t) && t.TryGetInt32(out var tv)) { totalToks = tv; }
                }

                if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array)
                {
                    foreach (var ch in choices.EnumerateArray())
                    {
                        if (ch.TryGetProperty("message", out var msg)
                            && msg.TryGetProperty("tool_calls", out var tcs)
                            && tcs.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var tc in tcs.EnumerateArray())
                            {
                                if (tc.TryGetProperty("function", out var fn)
                                    && fn.TryGetProperty("name", out var np)
                                    && np.ValueKind == JsonValueKind.String
                                    && np.GetString() is { } n)
                                {
                                    toolNames.Add(n);
                                }
                            }
                        }
                    }
                }
            }
            catch (JsonException)
            {
            }
        }

        var wall = Math.Max(wallMs, 1.0);
        metrics.Record(new SparkMetricEntryWire(
            clock.GetUtcNow().ToUnixTimeMilliseconds() / 1000.0,
            "/v1/chat/completions",
            requested,
            resolvedModel,
            false,
            status,
            Math.Round(wall, 2),
            null,
            promptToks,
            compToks,
            totalToks > 0 ? totalToks : promptToks + compToks,
            compToks > 0 ? Math.Round(compToks / (wall / 1000.0), 2) : null,
            toolNames.Count,
            [.. toolNames]));
    }
}
