using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Sdk.Data;
using IntoChat.Sdk.Identity.Access;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace RelateDb.Software.Relate.Internal;

internal sealed record RelateQueryRequest(string Cypher, int? MaxRows = null);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(RelateQueryRequest))]
[JsonSerializable(typeof(GraphSnapshot))]
[JsonSerializable(typeof(GraphQueryResult))]
[JsonSerializable(typeof(GraphNodeDto))]
[JsonSerializable(typeof(GraphEdgeDto))]
internal sealed partial class RelateStudioJsonContext : JsonSerializerContext;

internal static class RelateStudioEndpoints
{
    private const string AllowWritesKey = "IntoChatOS:RelateStudio:AllowWrites";

    public static void MapStudio(WebApplication app, string routePrefix = "/relate")
    {
        ArgumentNullException.ThrowIfNull(app);
        var prefix = string.IsNullOrWhiteSpace(routePrefix) ? "/relate" : routePrefix.TrimEnd('/');
        var allowWrites = app.Configuration.GetValue(AllowWritesKey, false);

        var group = app.MapGroup(prefix)
            .ExcludeFromDescription()
            .AddEndpointFilter(static (context, next) =>
                context.HttpContext.RequestServices.GetService<ICallerAmbient>()?.Current is not null
                    ? next(context)
                    : ValueTask.FromResult<object?>(Results.Unauthorized()));

        _ = group.MapGet("/", ServeStudioPage);
        _ = group.MapGet("/api/graph", GetGraphAsync);
        _ = group.MapPost("/api/query", http => PostQueryAsync(http, allowWrites));
    }

    private static Task ServeStudioPage(HttpContext http)
    {
        var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18));
        var headers = http.Response.Headers;
        headers.CacheControl = "no-store";
        headers.XContentTypeOptions = "nosniff";
        headers.ContentSecurityPolicy =
            $"default-src 'none'; script-src 'nonce-{nonce}'; style-src 'nonce-{nonce}'; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
        return Results.Content(StudioHtml.Replace("{{NONCE}}", nonce, StringComparison.Ordinal), "text/html; charset=utf-8").ExecuteAsync(http);
    }

    private static async Task GetGraphAsync(HttpContext http)
    {
        var callers = http.RequestServices.GetRequiredService<ICallerAmbient>();
        var proxies = http.RequestServices.GetRequiredService<INeuronProxies>();
        var brain = callers.Current?.Brain ?? throw new UnauthorizedAccessException("Caller required.");
        var maxNodes = Math.Clamp(int.TryParse(http.Request.Query["maxNodes"], out var n) ? n : 250, 1, 500);
        var maxRels = Math.Clamp(int.TryParse(http.Request.Query["maxRelationships"], out var r) ? r : 500, 1, 1000);
        var graph = proxies.Get<IGraphDatabase>(new NeuronId(brain, IGraphDatabase.TypeName, "default"));
        var snapshot = await graph.SnapshotAsync(maxNodes, maxRels, http.RequestAborted);
        await Results.Json(snapshot, RelateStudioJsonContext.Default.GraphSnapshot).ExecuteAsync(http);
    }

    private static async Task PostQueryAsync(HttpContext http, bool allowWrites)
    {
        var callers = http.RequestServices.GetRequiredService<ICallerAmbient>();
        var proxies = http.RequestServices.GetRequiredService<INeuronProxies>();
        var brain = callers.Current?.Brain ?? throw new UnauthorizedAccessException("Caller required.");
        var req = await http.Request.ReadFromJsonAsync(RelateStudioJsonContext.Default.RelateQueryRequest, http.RequestAborted);
        if (req is null || string.IsNullOrWhiteSpace(req.Cypher))
        {
            await Results.BadRequest("Missing Cypher query.").ExecuteAsync(http);
            return;
        }

        var graph = proxies.Get<IGraphDatabase>(new NeuronId(brain, IGraphDatabase.TypeName, "default"));
        var maxRows = Math.Clamp(req.MaxRows ?? 250, 1, 1000);
        try
        {
            var isReadOnly = IsReadOnlyCypher(req.Cypher);
            var result = allowWrites && !isReadOnly
                ? await graph.MutateAsync(req.Cypher, null, http.RequestAborted)
                : await graph.QueryReadAsync(req.Cypher, null, maxRows, http.RequestAborted);
            await Results.Json(result, RelateStudioJsonContext.Default.GraphQueryResult).ExecuteAsync(http);
        }
        catch (InvalidOperationException ex)
        {
            await Results.BadRequest(ex.Message).ExecuteAsync(http);
        }
    }

    private static bool IsReadOnlyCypher(string cypher)
    {
        try
        {
            CypherReadOnlyGuard.EnsureReadOnly(cypher);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private const string StudioHtml = """
        <!doctype html>
        <html lang="en">
        <head>
          <meta charset="utf-8" />
          <meta name="viewport" content="width=device-width,initial-scale=1" />
          <title>RelateDB Studio · Cypher 25</title>
          <style nonce="{{NONCE}}">
            :root { color-scheme: dark; --bg: #13120F; --card: #1B1915; --border: #2C2823; --ink: #F3F0E9; --muted: #9C9488; --accent: #3B82F6; }
            body { margin: 0; font-family: Inter, system-ui, sans-serif; background: var(--bg); color: var(--ink); padding: 24px; }
            h1 { margin: 0 0 6px; font-size: 20px; }
            p.sub { margin: 0 0 16px; color: var(--muted); font-size: 13px; }
            textarea { width: 100%; min-height: 76px; background: var(--card); color: var(--ink); border: 1px solid var(--border); border-radius: 10px; padding: 10px; font-family: "JetBrains Mono", monospace; font-size: 13px; box-sizing: border-box; }
            button { margin-top: 8px; padding: 8px 14px; background: var(--accent); color: #fff; border: 0; border-radius: 8px; cursor: pointer; font-weight: 600; }
            pre { background: var(--card); border: 1px solid var(--border); border-radius: 10px; padding: 12px; overflow: auto; font-size: 12px; }
          </style>
        </head>
        <body>
          <h1>RelateDB Studio</h1>
          <p class="sub" id="summary">Loading graph snapshot…</p>
          <textarea id="cypher">MATCH (n) RETURN n LIMIT 50</textarea>
          <button id="runBtn">Run Cypher</button>
          <pre id="out"></pre>
          <script nonce="{{NONCE}}">
            async function loadSnapshot() {
              const r = await fetch('/relate/api/graph');
              const data = await r.json();
              document.getElementById('summary').textContent = `${data.nodes.length} nodes · ${data.edges.length} relationships`;
              document.getElementById('out').textContent = JSON.stringify(data, null, 2);
            }
            document.getElementById('runBtn').addEventListener('click', async () => {
              const cypher = document.getElementById('cypher').value;
              const r = await fetch('/relate/api/query', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ cypher }) });
              document.getElementById('out').textContent = await r.text();
            });
            loadSnapshot();
          </script>
        </body>
        </html>
        """;
}
