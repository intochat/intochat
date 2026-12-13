using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Runtime.Http;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;

namespace IntoChat.OS.Kernel.AspireServer;

// RelateDB Studio (/relate/): a local developer tool over the embedded graph store, never a cloud surface.
// - Mapped only where /orleans/ is (the dashboard condition) and only on a local or local+cloud topology: a cloud host answers 404.
// - Every route is the kernel owner's, in person, stood by the identity edge (BrainRouteGroups.Decide/Stood): no member, guest,
//   Day0 visitor, agent, app, delegate, remote person or owner of another brain on the kernel.
// - Read-only by default: the engine plans each statement and a non-read is refused unless AllowWritesKey is set (off by default).
// - Isolation: the store is the host's IRelateGraph, the store of the stamped caller's own brain (OS-71): the kernel owner's graph.
public static class RelateDashboard
{
    public const string Path = "/relate";
    public const string TrailingPath = "/relate/";
    public const string QueryApiPath = "/relate/api/query";
    public const string GraphApiPath = "/relate/api/graph";

    // Off by default: with it unset the studio refuses every statement the engine does not plan as a read.
    public const string AllowWritesKey = "IntoChatOS:RelateStudio:AllowWrites";

    internal static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(5);
    internal const int MaxRows = 1000;
    internal const int MaxRequestBytes = 64 * 1024;
    internal const int MaxCypherLength = 16 * 1024;
    internal const int MaxParameters = 64;
    internal const int MaxResponseBytes = 4 * 1024 * 1024;
    internal const int MaxSnapshotNodes = 500;
    internal const int MaxSnapshotRelationships = 1000;

    // The engine runs a statement synchronously and cannot cancel it once started: past the timeout the caller gets 504 and the
    // statement finishes in the background.
    private const string TimeoutMessage = "The query exceeded the studio's 5 second limit.";

    private static byte[] SerializeSnapshotUtf8(RelateGraphSnapshot snapshot)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WritePropertyName("nodes");
            w.WriteStartArray();
            foreach (var n in snapshot.Nodes)
            {
                w.WriteStartObject();
                w.WriteString("elementId", n.ElementId);
                w.WritePropertyName("labels");
                w.WriteStartArray();
                foreach (var l in n.Labels) { w.WriteStringValue(l); }
                w.WriteEndArray();
                w.WritePropertyName("properties");
                WriteRelateMap(w, n.Properties);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WritePropertyName("relationships");
            w.WriteStartArray();
            foreach (var r in snapshot.Relationships)
            {
                w.WriteStartObject();
                w.WriteString("elementId", r.ElementId);
                w.WriteString("type", r.Type);
                w.WriteString("startNodeElementId", r.StartNodeElementId);
                w.WriteString("endNodeElementId", r.EndNodeElementId);
                w.WritePropertyName("properties");
                WriteRelateMap(w, r.Properties);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WritePropertyName("labelCounts");
            w.WriteStartObject();
            foreach (var (k, v) in snapshot.LabelCounts) { w.WriteNumber(k, v); }
            w.WriteEndObject();
            w.WriteBoolean("isAvailable", snapshot.IsAvailable);
            if (snapshot.UnavailableReason is null) { w.WriteNull("unavailableReason"); }
            else { w.WriteString("unavailableReason", snapshot.UnavailableReason); }
            w.WriteEndObject();
        }
        return ms.ToArray();
    }

    private static byte[] SerializeQueryResultUtf8(RelateQueryResult result)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteBoolean("succeeded", result.Succeeded);
            w.WritePropertyName("columns");
            w.WriteStartArray();
            foreach (var col in result.Columns) { w.WriteStringValue(col); }
            w.WriteEndArray();
            w.WritePropertyName("rows");
            w.WriteStartArray();
            foreach (var row in result.Rows) { WriteRelateMap(w, row); }
            w.WriteEndArray();
            w.WriteBoolean("truncated", result.Truncated);
            w.WriteNumber("elapsedMs", result.ElapsedMs);
            w.WritePropertyName("counters");
            w.WriteStartObject();
            w.WriteNumber("nodesCreated", result.NodesCreated);
            w.WriteNumber("nodesDeleted", result.NodesDeleted);
            w.WriteNumber("relationshipsCreated", result.RelationshipsCreated);
            w.WriteNumber("relationshipsDeleted", result.RelationshipsDeleted);
            w.WriteNumber("propertiesSet", result.PropertiesSet);
            w.WriteEndObject();
            if (result.Error is null) { w.WriteNull("error"); }
            else { w.WriteString("error", result.Error); }
            w.WriteEndObject();
        }
        return ms.ToArray();
    }

    private static void WriteRelateMap(Utf8JsonWriter w, IReadOnlyDictionary<string, object?> map)
    {
        w.WriteStartObject();
        foreach (var (k, v) in map)
        {
            w.WritePropertyName(k);
            WriteRelateValue(w, v);
        }
        w.WriteEndObject();
    }

    private static void WriteRelateValue(Utf8JsonWriter w, object? val)
    {
        switch (val)
        {
            case null:
                w.WriteNullValue();
                break;
            case string s:
                w.WriteStringValue(s);
                break;
            case bool b:
                w.WriteBooleanValue(b);
                break;
            case int i:
                w.WriteNumberValue(i);
                break;
            case long l:
                w.WriteNumberValue(l);
                break;
            case float f:
                if (float.IsFinite(f)) { w.WriteNumberValue(f); } else { w.WriteStringValue(f.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
                break;
            case double d:
                if (double.IsFinite(d)) { w.WriteNumberValue(d); } else { w.WriteStringValue(d.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
                break;
            case decimal m:
                w.WriteNumberValue(m);
                break;
            case JsonElement elem:
                elem.WriteTo(w);
                break;
            case IReadOnlyDictionary<string, object?> roDict:
                WriteRelateMap(w, roDict);
                break;
            case System.Collections.IDictionary dict:
                w.WriteStartObject();
                foreach (System.Collections.DictionaryEntry entry in dict)
                {
                    w.WritePropertyName(Convert.ToString(entry.Key, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);
                    WriteRelateValue(w, entry.Value);
                }
                w.WriteEndObject();
                break;
            case System.Collections.IEnumerable seq:
                w.WriteStartArray();
                foreach (var item in seq) { WriteRelateValue(w, item); }
                w.WriteEndArray();
                break;
            default:
                w.WriteStringValue(Convert.ToString(val, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);
                break;
        }
    }

    public static WebApplication MapRelateDashboard(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (MapsOn(app.Services.GetRequiredService<IntoChatOSServerBuilder>().Dashboard, app.Configuration[IntoChatOSNames.TopologyKey]))
        {
            MapRelateEndpoints(app, app.Configuration.GetValue(AllowWritesKey, false));
        }
        return app;
    }

    // Where the studio exists at all: beside the Orleans dashboard, on a local or local+cloud topology, never on cloud.
    internal static bool MapsOn(bool dashboard, string? topology)
        => dashboard && IntoChatOSNames.UsesLocalModuleDefaults(topology);

    // The brain's owner, a signed-in person in person in their own brain: not a member, a guest or Day0 visitor, an agent, an app,
    // a delegate, a relayed or remote person, and never inside a model conversation.
    // Note: `GuestSurface.Is(caller)` checks both `Actor.App("guest")` and `caller.For.Principal.StartsWith("try-")`, so unpromoted
    // Day-0 visitors are rejected while a promoted owner (`ext-*` / `alice`) whose brain ID kept its `try-*` prefix passes.
    internal static bool IsOwnerInPerson(Caller? caller)
        => caller is not null
            && caller.IsPersonInPerson(caller.Brain)
            && caller.IsOwnerPresent
            && !GuestSurface.Is(caller);

    // The brain the kernel's own owner signs in to (OwnerBootstrap): the synthetic Open owner, presence-proved, and the Basic operator.
    internal static readonly string KernelOwnerBrain = BrainScope.Create(AccountSession.DefaultLogin, AccountSession.DefaultLogin).Id;

    private static IResult OwnerPresenceRequired()
        => Results.Json(new IntoChat.OS.Kernel.Mcp.ApiErrorResponse("owner presence required"), IntoChat.OS.Kernel.Mcp.KernelMcpJsonContext.Default.ApiErrorResponse, statusCode: StatusCodes.Status403Forbidden);

    internal static void MapRelateEndpoints(IEndpointRouteBuilder endpoints, bool allowWrites = false, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var limit = timeout ?? QueryTimeout;

        var group = endpoints.MapGroup(Path)
            .ExcludeFromDescription()
            .AddEndpointFilter(async (context, next) =>
            {
                var http = context.HttpContext;
                var headers = http.Response.Headers;
                headers.CacheControl = "no-store";
                headers.XContentTypeOptions = "nosniff";
                headers["Referrer-Policy"] = "same-origin";
                var caller = http.RequestServices.GetService<ICallerAmbient>()?.Current;
                if (caller is null) { return Results.Unauthorized(); }
                // Standing is never computed here: the identity edge decides membership (Decide) and stands the caller (Stood).
                var brain = caller.Brain.Value;
                if (await BrainRouteGroups.Decide(http, brain).ConfigureAwait(false) is { } denied)
                {
                    return denied is IStatusCodeHttpResult { StatusCode: StatusCodes.Status401Unauthorized } ? denied : OwnerPresenceRequired();
                }
                var stood = BrainRouteGroups.Stood(http, brain);
                if (!IsOwnerInPerson(stood)) { return OwnerPresenceRequired(); }
                // The studio is the kernel owner's tool: only the kernel's own owner brain opens it (and so only that brain's store),
                // never a self-registered owner of another brain on the same kernel.
                if (!string.Equals(brain, KernelOwnerBrain, StringComparison.Ordinal)) { return OwnerPresenceRequired(); }
                using (http.RequestServices.GetRequiredService<EdgeAuthority>().Enter(stood!))
                {
                    return await next(context).ConfigureAwait(false);
                }
            });

        group.MapGet("/", (HttpContext http) =>
        {
            var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18));
            var headers = http.Response.Headers;
            headers.ContentSecurityPolicy =
                $"default-src 'none'; script-src 'nonce-{nonce}'; style-src 'nonce-{nonce}'; connect-src 'self'; img-src 'self' data:; " +
                "base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
            headers.XFrameOptions = "DENY";
            return Results.Content(StudioHtml.Replace("{{NONCE}}", nonce, StringComparison.Ordinal), "text/html; charset=utf-8");
        });

        group.MapGet("/api/graph", async (HttpContext http, IRelateGraphs graphs, ICallerAmbient callers) =>
        {
            var graph = graphs.For(callers.Current?.Brain
                ?? throw new UnauthorizedAccessException("RelateDB answers only a stamped caller, from that caller's own brain."));
            var maxNodes = Math.Clamp(int.TryParse(http.Request.Query["maxNodes"], out var n) ? n : 250, 1, MaxSnapshotNodes);
            var maxRels = Math.Clamp(int.TryParse(http.Request.Query["maxRelationships"], out var r) ? r : 500, 1, MaxSnapshotRelationships);
            try
            {
                var snapshot = await graph.SnapshotAsync(maxNodes, maxRels, http.RequestAborted)
                    .WaitAsync(limit, http.RequestAborted).ConfigureAwait(false);
                return Results.Bytes(SerializeSnapshotUtf8(snapshot), "application/json; charset=utf-8");
            }
            catch (TimeoutException)
            {
                return Results.Json(new IntoChat.OS.Kernel.Mcp.ApiErrorResponse(TimeoutMessage), IntoChat.OS.Kernel.Mcp.KernelMcpJsonContext.Default.ApiErrorResponse, statusCode: StatusCodes.Status504GatewayTimeout);
            }
        });

        group.MapPost("/api/query", async (HttpContext http, IRelateGraphs graphs, ICallerAmbient callers) =>
        {
            var graph = graphs.For(callers.Current?.Brain
                ?? throw new UnauthorizedAccessException("RelateDB answers only a stamped caller, from that caller's own brain."));
            if (!IsJson(http.Request))
            {
                return Results.Json(new IntoChat.OS.Kernel.Mcp.ApiErrorResponse("Content-Type must be application/json."), IntoChat.OS.Kernel.Mcp.KernelMcpJsonContext.Default.ApiErrorResponse, statusCode: StatusCodes.Status415UnsupportedMediaType);
            }
            if (!IsSameOrigin(http.Request))
            {
                return Results.Json(new IntoChat.OS.Kernel.Mcp.ApiErrorResponse("Cross-origin requests are refused."), IntoChat.OS.Kernel.Mcp.KernelMcpJsonContext.Default.ApiErrorResponse, statusCode: StatusCodes.Status403Forbidden);
            }

            var bytes = await ReadBoundedAsync(http.Request, http.RequestAborted).ConfigureAwait(false);
            if (bytes is null)
            {
                return Results.Json(new IntoChat.OS.Kernel.Mcp.ApiErrorResponse("Request body is too large."), IntoChat.OS.Kernel.Mcp.KernelMcpJsonContext.Default.ApiErrorResponse, statusCode: StatusCodes.Status413PayloadTooLarge);
            }

            IntoChat.OS.Kernel.Mcp.RelateQueryWireRequest? body;
            try
            {
                body = JsonSerializer.Deserialize(bytes, IntoChat.OS.Kernel.Mcp.KernelMcpJsonContext.Default.RelateQueryWireRequest);
            }
            catch (JsonException)
            {
                return Results.BadRequest(new IntoChat.OS.Kernel.Mcp.ApiErrorResponse("Invalid JSON payload."));
            }

            if (body is null || string.IsNullOrWhiteSpace(body.Cypher))
            {
                return Results.BadRequest(new IntoChat.OS.Kernel.Mcp.ApiErrorResponse("Request body must contain a non-empty 'cypher' query."));
            }
            if (body.Cypher.Length > MaxCypherLength || body.Parameters is { Count: > MaxParameters })
            {
                return Results.Json(new IntoChat.OS.Kernel.Mcp.ApiErrorResponse("The query or its parameters exceed the studio's limits."), IntoChat.OS.Kernel.Mcp.KernelMcpJsonContext.Default.ApiErrorResponse, statusCode: StatusCodes.Status413PayloadTooLarge);
            }

            var parameters = body.Parameters?.ToDictionary(static kv => kv.Key, static kv => (object?)kv.Value, StringComparer.Ordinal);
            var clock = http.RequestServices.GetKeyedService<TimeProvider>(typeof(RelateDashboard)) ?? TimeProvider.System;
            RelateQueryResult result;
            try
            {
                result = await graph.QueryBoundedAsync(body.Cypher, parameters, new RelateQueryBounds(MaxRows, allowWrites), http.RequestAborted)
                    .WaitAsync(limit, clock, http.RequestAborted).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                return Results.Json(new IntoChat.OS.Kernel.Mcp.ApiErrorResponse(TimeoutMessage), IntoChat.OS.Kernel.Mcp.KernelMcpJsonContext.Default.ApiErrorResponse, statusCode: StatusCodes.Status504GatewayTimeout);
            }

            var payload = SerializeQueryResultUtf8(result);
            if (payload.Length > MaxResponseBytes)
            {
                return Results.Json(new IntoChat.OS.Kernel.Mcp.ApiErrorResponse("The result is too large; narrow the query or add a LIMIT."), IntoChat.OS.Kernel.Mcp.KernelMcpJsonContext.Default.ApiErrorResponse, statusCode: StatusCodes.Status413PayloadTooLarge);
            }
            return Results.Bytes(payload, "application/json; charset=utf-8");
        });
    }

    private static bool IsJson(HttpRequest request)
        => MediaTypeHeaderValue.TryParse(request.ContentType, out var type)
            && string.Equals(type.MediaType.Value, "application/json", StringComparison.OrdinalIgnoreCase);

    // A browser always sends Origin on a POST; a request with neither Origin nor Referer is refused.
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

    private const string StudioHtml = """
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width, initial-scale=1" />
<title>RelateDB Studio — IntoChat OS</title>
<style nonce="{{NONCE}}">
  :root {
    --bg: #0f172a; --surface: #1e293b; --border: #334155;
    --ink: #f1f5f9; --muted: #94a3b8; --accent: #38bdf8;
    --ok: #34d399; --bad: #f87171; --mono: ui-monospace, SFMono-Regular, Consolas, monospace;
  }
  * { box-sizing: border-box; }
  body { margin: 0; font-family: system-ui, -apple-system, sans-serif; background: var(--bg); color: var(--ink); display: flex; flex-direction: column; height: 100vh; }
  header { display: flex; align-items: center; justify-content: space-between; padding: 10px 18px; border-bottom: 1px solid var(--border); background: var(--surface); gap: 12px; flex-wrap: wrap; }
  header h1 { margin: 0; font-size: 16px; font-weight: 700; display: flex; align-items: center; gap: 8px; }
  .pill { font-size: 12px; padding: 2px 9px; border-radius: 999px; border: 1px solid var(--border); background: var(--bg); color: var(--muted); }
  .pill.accent { border-color: var(--accent); color: var(--accent); }
  .pill.preset { cursor: pointer; transition: border-color .15s, color .15s; }
  .pill.preset:hover { border-color: var(--accent); color: var(--ink); }
  .stats { display: flex; gap: 6px; align-items: center; flex-wrap: wrap; }
  .editor-bar { padding: 10px 18px; border-bottom: 1px solid var(--border); display: flex; flex-direction: column; gap: 8px; }
  textarea { width: 100%; min-height: 70px; resize: vertical; background: #020617; color: var(--ink); border: 1px solid var(--border); border-radius: 8px; padding: 10px; font-family: var(--mono); font-size: 13px; }
  .controls { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
  button { background: var(--accent); color: #082f49; border: none; border-radius: 6px; padding: 6px 13px; font-weight: 600; cursor: pointer; font-size: 13px; }
  button.secondary { background: var(--surface); color: var(--ink); border: 1px solid var(--border); }
  main { flex: 1; display: grid; grid-template-columns: 1.25fr 1fr; min-height: 0; }
  .pane { display: flex; flex-direction: column; min-height: 0; border-right: 1px solid var(--border); }
  .pane:last-child { border-right: none; }
  .pane-title { padding: 8px 14px; font-size: 12px; text-transform: uppercase; letter-spacing: .06em; color: var(--muted); border-bottom: 1px solid var(--border); background: var(--surface); display: flex; justify-content: space-between; align-items: center; }
  #graph-wrap { flex: 1; position: relative; overflow: hidden; background: radial-gradient(circle at center, #0b1329 0%, #020617 100%); cursor: grab; }
  #graph-wrap:active { cursor: grabbing; }
  svg { width: 100%; height: 100%; display: block; user-select: none; }
  #table-wrap { flex: 1; overflow: auto; padding: 10px 14px; }
  table { width: 100%; border-collapse: collapse; font-size: 12.5px; font-family: var(--mono); }
  th, td { text-align: left; padding: 6px 8px; border-bottom: 1px solid var(--border); vertical-align: top; word-break: break-word; }
  th { color: var(--accent); font-weight: 600; position: sticky; top: 0; background: var(--bg); }
  #inspector { border-top: 1px solid var(--border); padding: 8px 14px; font-family: var(--mono); font-size: 12px; color: var(--muted); max-height: 130px; overflow: auto; background: var(--surface); white-space: pre-wrap; }
  .error { color: var(--bad); font-family: var(--mono); font-size: 13px; white-space: pre-wrap; }
  @media (max-width: 860px) { main { grid-template-columns: 1fr; grid-template-rows: 1fr 1fr; } }
</style>
</head>
<body>
<header>
  <h1>RelateDB Studio <span class="pill accent">Cypher 25</span></h1>
  <div class="stats" id="stats">
    <span class="pill" id="node-count">Nodes: 0</span>
    <span class="pill" id="rel-count">Relationships: 0</span>
    <span id="label-pills" class="stats"></span>
  </div>
</header>
<section class="editor-bar">
  <textarea id="cypher" spellcheck="false">MATCH (a)-[r]->(b) RETURN a, r, b LIMIT 80</textarea>
  <div class="controls">
    <button id="run-btn">Run Cypher (Ctrl+Enter)</button>
    <button class="secondary" id="refresh-btn">Full Snapshot</button>
    <button class="secondary" id="fit-btn">Reset Zoom</button>
    <span class="pill" id="status">Ready</span>
    <span class="stats" id="presets"></span>
  </div>
</section>
<main>
  <section class="pane">
    <div class="pane-title"><span>Live Force-Directed Graph (scroll to zoom, drag nodes/canvas)</span><span id="graph-meta"></span></div>
    <div id="graph-wrap"><svg id="graph-svg" viewBox="0 0 900 620"></svg></div>
    <div id="inspector">Click any node or edge to inspect its labels and properties.</div>
  </section>
  <section class="pane">
    <div class="pane-title"><span>Query Results</span><span id="result-meta"></span></div>
    <div id="table-wrap"><div class="pill">Run a Cypher 25 query to inspect rows &amp; visualize subgraphs.</div></div>
  </section>
</main>
<script nonce="{{NONCE}}">
const $ = id => document.getElementById(id);
const palette = {
  Person: '#38bdf8', Organization: '#fbbf24', Meeting: '#a78bfa', MeetingSeries: '#818cf8',
  Recording: '#f472b6', Episode: '#34d399', Topic: '#2dd4bf', ActionItem: '#fb7185',
  Decision: '#f59e0b', Rule: '#22c55e', Preference: '#10b981', Fact: '#60a5fa'
};
const fallbackPalette = ['#38bdf8', '#34d399', '#a78bfa', '#fbbf24', '#f472b6', '#fb7185', '#2dd4bf'];
const colorFor = lbl => palette[lbl] || fallbackPalette[Math.abs([...(lbl || 'Node')].reduce((a, c) => ((a << 5) - a + c.charCodeAt(0)) | 0, 0)) % fallbackPalette.length];

const presets = [
  ['Connected Graph', 'MATCH (a)-[r]->(b) RETURN a, r, b LIMIT 100'],
  ['Collaborators & Orgs', 'MATCH (p:Person)-[r]->(target) WHERE target:Organization OR target:Meeting OR target:Episode RETURN p, r, target LIMIT 100'],
  ['Recordings ↔ Meetings', 'MATCH (rec:Recording)-[r]->(x) RETURN rec, r, x LIMIT 100'],
  ['Open Commitments', 'MATCH (src)-[r1:PRODUCED_ACTION]->(a:ActionItem) OPTIONAL MATCH (a)-[r2:ASSIGNED_TO]->(p:Person) RETURN src, r1, a, r2, p LIMIT 80'],
  ['Chats & Calls', 'MATCH (p:Person)-[r:PARTICIPATED_IN]->(e:Episode) RETURN p, r, e ORDER BY e.occurredAt DESC LIMIT 80'],
  ['Rules & Supersedes', 'MATCH (n) WHERE n:Rule OR n:Preference OR n:Fact OPTIONAL MATCH (n)-[r]->(t) RETURN n, r, t LIMIT 80']
];

const presetWrap = $('presets');
for (const [label, q] of presets) {
  const b = document.createElement('span');
  b.className = 'pill preset';
  b.textContent = label;
  b.addEventListener('click', () => { $('cypher').value = q; runQuery(); });
  presetWrap.appendChild(b);
}

let simFrame = 0;
let zoom = 1, panX = 0, panY = 0;
let viewportGroup = null;

function resetZoom() {
  zoom = 1; panX = 0; panY = 0;
  applyViewport();
}
function applyViewport() {
  if (viewportGroup) {
    viewportGroup.setAttribute('transform', `translate(${panX.toFixed(1)},${panY.toFixed(1)}) scale(${zoom.toFixed(3)})`);
  }
}

async function refreshGraph() {
  try {
    const res = await fetch('/relate/api/graph?maxNodes=220&maxRelationships=450');
    if (!res.ok) { $('status').textContent = 'HTTP ' + res.status; return; }
    const data = await res.json();
    updatePills(data.nodes || [], data.relationships || [], data.labelCounts || {});
    $('graph-meta').textContent = data.isAvailable ? 'In-process engine online' : ('Unavailable: ' + (data.unavailableReason || ''));
    renderForceGraph(data.nodes || [], data.relationships || []);
  } catch (e) {
    $('status').textContent = 'Graph load error: ' + e;
  }
}

function updatePills(nodes, rels, labelCounts) {
  $('node-count').textContent = 'Shown Nodes: ' + nodes.length;
  $('rel-count').textContent = 'Shown Edges: ' + rels.length;
  const pills = $('label-pills');
  pills.innerHTML = '';
  const counts = Object.keys(labelCounts).length ? labelCounts : nodes.reduce((acc, n) => {
    const l = n.labels?.[0] || 'Node'; acc[l] = (acc[l] || 0) + 1; return acc;
  }, {});
  for (const [label, count] of Object.entries(counts)) {
    const span = document.createElement('span');
    span.className = 'pill preset';
    span.textContent = label + ' (' + count + ')';
    span.style.borderColor = colorFor(label);
    span.addEventListener('click', () => {
      $('cypher').value = `MATCH (n:${label}) OPTIONAL MATCH (n)-[r]-(m) RETURN n, r, m LIMIT 80`;
      runQuery();
    });
    pills.appendChild(span);
  }
}

function extractSubgraphFromRows(rows) {
  const nodesMap = new Map();
  const relsMap = new Map();
  function scan(val) {
    if (!val || typeof val !== 'object') return;
    if (Array.isArray(val)) { val.forEach(scan); return; }
    if (typeof val.elementId === 'string' && Array.isArray(val.labels)) {
      nodesMap.set(val.elementId, val);
      return;
    }
    if (typeof val.elementId === 'string' && typeof val.type === 'string' && val.startNodeElementId && val.endNodeElementId) {
      relsMap.set(val.elementId, val);
      return;
    }
    if (Array.isArray(val.nodes) && Array.isArray(val.relationships)) {
      val.nodes.forEach(scan);
      val.relationships.forEach(scan);
    }
  }
  for (const r of rows) {
    for (const v of Object.values(r)) scan(v);
  }
  return { nodes: [...nodesMap.values()], rels: [...relsMap.values()] };
}

function captionOf(n) {
  const p = n.properties || {};
  return String(p.name || p.title || p.subject || p.email || p.text || p.eventId || p.fileId || p.id || n.labels?.[0] || n.elementId).slice(0, 26);
}

function renderForceGraph(nodes, rels) {
  cancelAnimationFrame(simFrame);
  const svg = $('graph-svg');
  svg.innerHTML = '';
  const W = 900, H = 620;
  if (!nodes.length) {
    const t = document.createElementNS('http://www.w3.org/2000/svg', 'text');
    t.setAttribute('x', W / 2); t.setAttribute('y', H / 2);
    t.setAttribute('text-anchor', 'middle'); t.setAttribute('fill', '#64748b');
    t.textContent = 'No graph nodes matched.';
    svg.appendChild(t);
    return;
  }

  const defs = document.createElementNS('http://www.w3.org/2000/svg', 'defs');
  defs.innerHTML = '<marker id="arrow" viewBox="0 0 10 10" refX="20" refY="5" markerWidth="6" markerHeight="6" orient="auto-start-reverse"><path d="M 0 1 L 10 5 L 0 9 z" fill="#475569"/></marker>';
  svg.appendChild(defs);

  viewportGroup = document.createElementNS('http://www.w3.org/2000/svg', 'g');
  svg.appendChild(viewportGroup);
  applyViewport();

  const degree = new Map();
  for (const r of rels) {
    degree.set(r.startNodeElementId, (degree.get(r.startNodeElementId) || 0) + 1);
    degree.set(r.endNodeElementId, (degree.get(r.endNodeElementId) || 0) + 1);
  }

  const simNodes = nodes.map((n, i) => {
    const angle = i * 2.399963;
    const rad = 28 * Math.sqrt(i + 1);
    const deg = degree.get(n.elementId) || 0;
    return {
      id: n.elementId,
      node: n,
      deg,
      radius: Math.min(24, 11 + Math.sqrt(deg) * 2.5),
      x: W / 2 + rad * Math.cos(angle),
      y: H / 2 + rad * Math.sin(angle),
      vx: 0, vy: 0, pinned: false
    };
  });
  const byId = new Map(simNodes.map(s => [s.id, s]));
  const simEdges = rels.map(r => ({ rel: r, a: byId.get(r.startNodeElementId), b: byId.get(r.endNodeElementId) })).filter(e => e.a && e.b);

  const edgeGroup = document.createElementNS('http://www.w3.org/2000/svg', 'g');
  const nodeGroup = document.createElementNS('http://www.w3.org/2000/svg', 'g');
  viewportGroup.appendChild(edgeGroup);
  viewportGroup.appendChild(nodeGroup);

  for (const e of simEdges) {
    const line = document.createElementNS('http://www.w3.org/2000/svg', 'line');
    line.setAttribute('stroke', '#475569');
    line.setAttribute('stroke-width', '1.4');
    line.setAttribute('stroke-opacity', '0.75');
    line.setAttribute('marker-end', 'url(#arrow)');
    edgeGroup.appendChild(line);
    e.lineEl = line;
    if (simEdges.length <= 120) {
      const lbl = document.createElementNS('http://www.w3.org/2000/svg', 'text');
      lbl.setAttribute('text-anchor', 'middle');
      lbl.setAttribute('fill', '#64748b');
      lbl.setAttribute('font-size', '9');
      lbl.textContent = e.rel.type;
      edgeGroup.appendChild(lbl);
      e.lblEl = lbl;
    }
  }

  let dragTarget = null;
  for (const s of simNodes) {
    const g = document.createElementNS('http://www.w3.org/2000/svg', 'g');
    g.style.cursor = 'pointer';
    const c = document.createElementNS('http://www.w3.org/2000/svg', 'circle');
    c.setAttribute('r', s.radius.toFixed(1));
    c.setAttribute('fill', colorFor(s.node.labels?.[0]));
    c.setAttribute('stroke', '#0f172a');
    c.setAttribute('stroke-width', '2');
    const txt = document.createElementNS('http://www.w3.org/2000/svg', 'text');
    txt.setAttribute('y', (s.radius + 12).toFixed(1));
    txt.setAttribute('text-anchor', 'middle');
    txt.setAttribute('fill', '#e2e8f0');
    txt.setAttribute('font-size', '10.5');
    txt.textContent = captionOf(s.node);
    g.appendChild(c);
    g.appendChild(txt);
    g.addEventListener('click', ev => {
      ev.stopPropagation();
      $('inspector').textContent = JSON.stringify({ elementId: s.node.elementId, labels: s.node.labels, properties: s.node.properties }, null, 2);
    });
    g.addEventListener('pointerdown', ev => {
      ev.stopPropagation();
      dragTarget = s;
      s.pinned = true;
      alpha = Math.max(alpha, 0.35);
      kick();
    });
    nodeGroup.appendChild(g);
    s.el = g;
  }

  let alpha = 1.0;
  let running = false;
  function step() {
    const N = simNodes.length;
    const repulsion = N > 150 ? 1100 : 1800;
    for (let i = 0; i < N; i++) {
      const a = simNodes[i];
      for (let j = i + 1; j < N; j++) {
        const b = simNodes[j];
        let dx = b.x - a.x, dy = b.y - a.y;
        let d2 = dx * dx + dy * dy;
        if (d2 < 4) { dx = (Math.random() - 0.5) * 2; dy = (Math.random() - 0.5) * 2; d2 = 4; }
        if (d2 > 90000) continue;
        const f = (repulsion * alpha) / d2;
        const fx = dx * f, fy = dy * f;
        if (!a.pinned) { a.vx -= fx; a.vy -= fy; }
        if (!b.pinned) { b.vx += fx; b.vy += fy; }
      }
    }
    for (const e of simEdges) {
      const dx = e.b.x - e.a.x, dy = e.b.y - e.a.y;
      const dist = Math.sqrt(dx * dx + dy * dy) || 1;
      const targetLen = 95 + Math.min(60, (e.a.deg + e.b.deg) * 2.2);
      const k = 0.045 * alpha * ((dist - targetLen) / dist);
      const fx = dx * k, fy = dy * k;
      if (!e.a.pinned) { e.a.vx += fx; e.a.vy += fy; }
      if (!e.b.pinned) { e.b.vx -= fx; e.b.vy -= fy; }
    }
    for (const s of simNodes) {
      if (s.pinned) continue;
      s.vx += (W / 2 - s.x) * 0.008 * alpha;
      s.vy += (H / 2 - s.y) * 0.008 * alpha;
      s.vx *= 0.62;
      s.vy *= 0.62;
      s.x += Math.max(-28, Math.min(28, s.vx));
      s.y += Math.max(-28, Math.min(28, s.vy));
    }
    for (const s of simNodes) {
      s.el.setAttribute('transform', `translate(${s.x.toFixed(1)},${s.y.toFixed(1)})`);
    }
    for (const e of simEdges) {
      e.lineEl.setAttribute('x1', e.a.x.toFixed(1));
      e.lineEl.setAttribute('y1', e.a.y.toFixed(1));
      e.lineEl.setAttribute('x2', e.b.x.toFixed(1));
      e.lineEl.setAttribute('y2', e.b.y.toFixed(1));
      if (e.lblEl) {
        e.lblEl.setAttribute('x', ((e.a.x + e.b.x) / 2).toFixed(1));
        e.lblEl.setAttribute('y', ((e.a.y + e.b.y) / 2 - 4).toFixed(1));
      }
    }
    alpha *= 0.965;
    if (alpha > 0.015 || dragTarget) {
      simFrame = requestAnimationFrame(step);
    } else {
      running = false;
    }
  }
  function kick() {
    if (!running) { running = true; simFrame = requestAnimationFrame(step); }
  }
  for (let pre = 0; pre < 45; pre++) {
    alpha = Math.max(0.25, alpha * 0.98);
    const N = simNodes.length;
    for (let i = 0; i < N; i++) {
      for (let j = i + 1; j < N; j++) {
        let dx = simNodes[j].x - simNodes[i].x, dy = simNodes[j].y - simNodes[i].y;
        let d2 = dx * dx + dy * dy + 16;
        const f = 900 / d2;
        simNodes[i].vx -= dx * f; simNodes[i].vy -= dy * f;
        simNodes[j].vx += dx * f; simNodes[j].vy += dy * f;
      }
    }
    for (const e of simEdges) {
      const dx = e.b.x - e.a.x, dy = e.b.y - e.a.y;
      const dist = Math.sqrt(dx * dx + dy * dy) || 1;
      const k = 0.05 * ((dist - 100) / dist);
      e.a.vx += dx * k; e.a.vy += dy * k;
      e.b.vx -= dx * k; e.b.vy -= dy * k;
    }
    for (const s of simNodes) {
      s.vx = (s.vx + (W / 2 - s.x) * 0.01) * 0.55;
      s.vy = (s.vy + (H / 2 - s.y) * 0.01) * 0.55;
      s.x += Math.max(-30, Math.min(30, s.vx));
      s.y += Math.max(-30, Math.min(30, s.vy));
    }
  }
  kick();

  svg.onpointermove = ev => {
    if (dragTarget) {
      const pt = svgPoint(svg, ev.clientX, ev.clientY);
      dragTarget.x = (pt.x - panX) / zoom;
      dragTarget.y = (pt.y - panY) / zoom;
      alpha = Math.max(alpha, 0.2);
      kick();
    } else if (isPanning) {
      const pt = svgPoint(svg, ev.clientX, ev.clientY);
      panX += pt.x - panStart.x;
      panY += pt.y - panStart.y;
      panStart = pt;
      applyViewport();
    }
  };
  window.onpointerup = () => {
    if (dragTarget) { dragTarget.pinned = false; dragTarget = null; }
    isPanning = false;
  };
}

let isPanning = false, panStart = { x: 0, y: 0 };
function svgPoint(svg, clientX, clientY) {
  const rect = svg.getBoundingClientRect();
  return { x: ((clientX - rect.left) / rect.width) * 900, y: ((clientY - rect.top) / rect.height) * 620 };
}
$('graph-svg').addEventListener('pointerdown', ev => {
  isPanning = true;
  panStart = svgPoint($('graph-svg'), ev.clientX, ev.clientY);
});
$('graph-wrap').addEventListener('wheel', ev => {
  ev.preventDefault();
  const factor = ev.deltaY < 0 ? 1.12 : 0.89;
  const pt = svgPoint($('graph-svg'), ev.clientX, ev.clientY);
  const nextZoom = Math.max(0.25, Math.min(4.0, zoom * factor));
  panX = pt.x - ((pt.x - panX) * (nextZoom / zoom));
  panY = pt.y - ((pt.y - panY) * (nextZoom / zoom));
  zoom = nextZoom;
  applyViewport();
}, { passive: false });

async function runQuery() {
  const cypher = $('cypher').value.trim();
  if (!cypher) return;
  $('status').textContent = 'Running...';
  const res = await fetch('/relate/api/query', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ cypher })
  });
  const data = await res.json();
  const wrap = $('table-wrap');
  if (!res.ok || data.error) {
    $('status').textContent = 'Error';
    wrap.innerHTML = '';
    const err = document.createElement('div');
    err.className = 'error';
    err.textContent = data.error || ('HTTP ' + res.status);
    wrap.appendChild(err);
    return;
  }
  const c = data.counters || {};
  $('status').textContent = `OK (${Number(data.elapsedMs || 0).toFixed(2)} ms)`;
  $('result-meta').textContent = `${data.rows.length}${data.truncated ? '+' : ''} row(s) · +${c.nodesCreated || 0}N +${c.relationshipsCreated || 0}R`;
  if (!data.columns.length) {
    wrap.innerHTML = '<div class="pill">Statement executed (no columns returned).</div>';
  } else {
    const table = document.createElement('table');
    const thead = document.createElement('thead');
    const trH = document.createElement('tr');
    for (const col of data.columns) { const th = document.createElement('th'); th.textContent = col; trH.appendChild(th); }
    thead.appendChild(trH); table.appendChild(thead);
    const tbody = document.createElement('tbody');
    for (const row of data.rows) {
      const tr = document.createElement('tr');
      for (const col of data.columns) {
        const td = document.createElement('td');
        const val = row[col];
        td.textContent = typeof val === 'object' && val !== null ? JSON.stringify(val) : String(val ?? '');
        tr.appendChild(td);
      }
      tbody.appendChild(tr);
    }
    table.appendChild(tbody);
    wrap.innerHTML = '';
    wrap.appendChild(table);
  }

  const sub = extractSubgraphFromRows(data.rows || []);
  if (sub.nodes.length > 0) {
    updatePills(sub.nodes, sub.rels, {});
    renderForceGraph(sub.nodes, sub.rels);
  } else if ((c.nodesCreated || 0) + (c.nodesDeleted || 0) + (c.relationshipsCreated || 0) + (c.relationshipsDeleted || 0) > 0) {
    await refreshGraph();
  }
}

$('run-btn').addEventListener('click', runQuery);
$('refresh-btn').addEventListener('click', refreshGraph);
$('fit-btn').addEventListener('click', resetZoom);
$('cypher').addEventListener('keydown', e => { if ((e.ctrlKey || e.metaKey) && e.key === 'Enter') { e.preventDefault(); runQuery(); } });
refreshGraph();
</script>
</body>
</html>
""";
}
