using System.Text.Json;
using DigitalBrain.Access;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Kernel.AspireServer;

/// <summary>
/// Co-hosted RelateDB Studio (<c>/relate/</c>) on the Kernel HTTP pipeline, secured via the exact same
/// <see cref="ICallerAmbient"/> / <see cref="Auth.WebViewTicketEndpoints"/> session auth as <c>/orleans/</c>.
/// </summary>
public static class RelateDashboard
{
    public const string Path = "/relate";
    public const string TrailingPath = "/relate/";
    public const string QueryApiPath = "/relate/api/query";
    public const string GraphApiPath = "/relate/api/graph";

    private sealed record QueryRequest(string? Cypher, Dictionary<string, object?>? Parameters);

    public static WebApplication MapRelateDashboard(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        MapRelateEndpoints(app);
        return app;
    }

    internal static void MapRelateEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup(Path)
            .ExcludeFromDescription()
            .AddEndpointFilter(async (context, next) =>
            {
                var isAuthenticated = context.HttpContext.RequestServices.GetService<ICallerAmbient>()?.Current is not null;
                if (!isAuthenticated) { return Results.Unauthorized(); }
                return await next(context).ConfigureAwait(false);
            });

        group.MapGet("/", () => Results.Content(StudioHtml, "text/html; charset=utf-8"));

        group.MapGet("/api/graph", async (HttpContext http, IRelateGraph graph) =>
        {
            var maxNodes = int.TryParse(http.Request.Query["maxNodes"], out var n) ? n : 250;
            var maxRels = int.TryParse(http.Request.Query["maxRelationships"], out var r) ? r : 500;
            var snapshot = await graph.SnapshotAsync(maxNodes, maxRels, http.RequestAborted).ConfigureAwait(false);
            return Results.Ok(snapshot);
        });

        group.MapPost("/api/query", async (HttpContext http, IRelateGraph graph) =>
        {
            QueryRequest? body;
            try
            {
                body = await JsonSerializer.DeserializeAsync<QueryRequest>(
                    http.Request.Body,
                    JsonSerializerOptions.Web,
                    http.RequestAborted).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return Results.BadRequest(new { error = "Invalid JSON payload." });
            }

            if (body is null || string.IsNullOrWhiteSpace(body.Cypher))
            {
                return Results.BadRequest(new { error = "Request body must contain a non-empty 'cypher' query." });
            }

            var result = await graph.QueryAsync(body.Cypher, body.Parameters, http.RequestAborted).ConfigureAwait(false);
            return Results.Ok(new
            {
                succeeded = result.Succeeded,
                columns = result.Columns,
                rows = result.Rows,
                elapsedMs = result.ElapsedMs,
                counters = new
                {
                    nodesCreated = result.NodesCreated,
                    nodesDeleted = result.NodesDeleted,
                    relationshipsCreated = result.RelationshipsCreated,
                    relationshipsDeleted = result.RelationshipsDeleted,
                    propertiesSet = result.PropertiesSet,
                },
                error = result.Error,
            });
        });
    }

    private const string StudioHtml = """
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width, initial-scale=1" />
<title>RelateDB Studio — IntoChat OS</title>
<style>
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
  .stats { display: flex; gap: 8px; align-items: center; flex-wrap: wrap; }
  .editor-bar { padding: 12px 18px; border-bottom: 1px solid var(--border); display: flex; flex-direction: column; gap: 8px; }
  textarea { width: 100%; min-height: 76px; resize: vertical; background: #020617; color: var(--ink); border: 1px solid var(--border); border-radius: 8px; padding: 10px; font-family: var(--mono); font-size: 13px; }
  .controls { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
  button { background: var(--accent); color: #082f49; border: none; border-radius: 6px; padding: 7px 14px; font-weight: 600; cursor: pointer; font-size: 13px; }
  button.secondary { background: var(--surface); color: var(--ink); border: 1px solid var(--border); }
  main { flex: 1; display: grid; grid-template-columns: 1.15fr 1fr; min-height: 0; }
  .pane { display: flex; flex-direction: column; min-height: 0; border-right: 1px solid var(--border); }
  .pane:last-child { border-right: none; }
  .pane-title { padding: 8px 14px; font-size: 12px; text-transform: uppercase; letter-spacing: .06em; color: var(--muted); border-bottom: 1px solid var(--border); background: var(--surface); display: flex; justify-content: space-between; }
  #graph-wrap { flex: 1; position: relative; overflow: hidden; background: #020617; }
  svg { width: 100%; height: 100%; display: block; }
  #table-wrap { flex: 1; overflow: auto; padding: 10px 14px; }
  table { width: 100%; border-collapse: collapse; font-size: 13px; font-family: var(--mono); }
  th, td { text-align: left; padding: 6px 8px; border-bottom: 1px solid var(--border); vertical-align: top; }
  th { color: var(--accent); font-weight: 600; position: sticky; top: 0; background: var(--bg); }
  #inspector { border-top: 1px solid var(--border); padding: 8px 14px; font-family: var(--mono); font-size: 12px; color: var(--muted); max-height: 120px; overflow: auto; background: var(--surface); }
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
  <textarea id="cypher" spellcheck="false">MATCH (n) RETURN labels(n) AS labels, properties(n) AS props LIMIT 25</textarea>
  <div class="controls">
    <button id="run-btn">Run Cypher (Ctrl+Enter)</button>
    <button class="secondary" id="refresh-btn">Refresh Graph</button>
    <button class="secondary" id="sample-btn">Seed Sample</button>
    <span class="pill" id="status">Ready</span>
  </div>
</section>
<main>
  <section class="pane">
    <div class="pane-title"><span>Live 2D Graph</span><span id="graph-meta"></span></div>
    <div id="graph-wrap"><svg id="graph-svg" viewBox="0 0 640 420"></svg></div>
    <div id="inspector">Click a node to inspect its labels and properties.</div>
  </section>
  <section class="pane">
    <div class="pane-title"><span>Query Results</span><span id="result-meta"></span></div>
    <div id="table-wrap"><div class="pill">Run a Cypher 25 query to inspect rows.</div></div>
  </section>
</main>
<script>
const $ = id => document.getElementById(id);
const palette = ['#38bdf8', '#34d399', '#a78bfa', '#fbbf24', '#f472b6', '#fb7185', '#2dd4bf'];
const colorFor = lbl => palette[Math.abs([...(lbl || 'Node')].reduce((a, c) => ((a << 5) - a + c.charCodeAt(0)) | 0, 0)) % palette.length];

async function refreshGraph() {
  try {
    const res = await fetch('/relate/api/graph');
    if (!res.ok) { $('status').textContent = 'HTTP ' + res.status; return; }
    const data = await res.json();
    $('node-count').textContent = 'Nodes: ' + (data.nodes?.length || 0);
    $('rel-count').textContent = 'Relationships: ' + (data.relationships?.length || 0);
    const pills = $('label-pills');
    pills.innerHTML = '';
    for (const [label, count] of Object.entries(data.labelCounts || {})) {
      const span = document.createElement('span');
      span.className = 'pill';
      span.textContent = label + ' (' + count + ')';
      span.style.borderColor = colorFor(label);
      pills.appendChild(span);
    }
    $('graph-meta').textContent = data.isAvailable ? 'In-process engine online' : ('Unavailable: ' + (data.unavailableReason || ''));
    renderGraph(data.nodes || [], data.relationships || []);
  } catch (e) {
    $('status').textContent = 'Graph load error: ' + e;
  }
}

function renderGraph(nodes, rels) {
  const svg = $('graph-svg');
  svg.innerHTML = '';
  if (!nodes.length) {
    const t = document.createElementNS('http://www.w3.org/2000/svg', 'text');
    t.setAttribute('x', '320'); t.setAttribute('y', '210');
    t.setAttribute('text-anchor', 'middle'); t.setAttribute('fill', '#64748b');
    t.textContent = 'Graph is empty — run a CREATE/MERGE query or click Seed Sample.';
    svg.appendChild(t);
    return;
  }
  const cx = 320, cy = 210, r = Math.min(160, 60 + nodes.length * 10);
  const pos = new Map();
  nodes.forEach((n, i) => {
    const a = (2 * Math.PI * i) / nodes.length - Math.PI / 2;
    pos.set(n.elementId, { x: cx + r * Math.cos(a), y: cy + r * Math.sin(a), node: n });
  });
  for (const rel of rels) {
    const a = pos.get(rel.startNodeElementId), b = pos.get(rel.endNodeElementId);
    if (!a || !b) continue;
    const line = document.createElementNS('http://www.w3.org/2000/svg', 'line');
    line.setAttribute('x1', a.x); line.setAttribute('y1', a.y);
    line.setAttribute('x2', b.x); line.setAttribute('y2', b.y);
    line.setAttribute('stroke', '#475569'); line.setAttribute('stroke-width', '1.6');
    svg.appendChild(line);
    const lbl = document.createElementNS('http://www.w3.org/2000/svg', 'text');
    lbl.setAttribute('x', (a.x + b.x) / 2); lbl.setAttribute('y', (a.y + b.y) / 2 - 4);
    lbl.setAttribute('text-anchor', 'middle'); lbl.setAttribute('fill', '#94a3b8'); lbl.setAttribute('font-size', '10');
    lbl.textContent = rel.type;
    svg.appendChild(lbl);
  }
  for (const [id, p] of pos.entries()) {
    const g = document.createElementNS('http://www.w3.org/2000/svg', 'g');
    g.style.cursor = 'pointer';
    const c = document.createElementNS('http://www.w3.org/2000/svg', 'circle');
    c.setAttribute('cx', p.x); c.setAttribute('cy', p.y); c.setAttribute('r', '18');
    c.setAttribute('fill', colorFor(p.node.labels?.[0])); c.setAttribute('stroke', '#0f172a'); c.setAttribute('stroke-width', '2');
    const txt = document.createElementNS('http://www.w3.org/2000/svg', 'text');
    txt.setAttribute('x', p.x); txt.setAttribute('y', p.y + 30);
    txt.setAttribute('text-anchor', 'middle'); txt.setAttribute('fill', '#e2e8f0'); txt.setAttribute('font-size', '11');
    const caption = p.node.properties?.name || p.node.properties?.title || p.node.properties?.id || p.node.labels?.[0] || id;
    txt.textContent = String(caption).slice(0, 22);
    g.appendChild(c); g.appendChild(txt);
    g.addEventListener('click', () => {
      $('inspector').textContent = JSON.stringify({ elementId: p.node.elementId, labels: p.node.labels, properties: p.node.properties }, null, 2);
    });
    svg.appendChild(g);
  }
}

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
  $('result-meta').textContent = `${data.rows.length} row(s) · +${c.nodesCreated || 0}N +${c.relationshipsCreated || 0}R`;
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
  await refreshGraph();
}

$('run-btn').addEventListener('click', runQuery);
$('refresh-btn').addEventListener('click', refreshGraph);
$('sample-btn').addEventListener('click', () => {
  $('cypher').value = "MERGE (b:Brain {name: 'IntoChat'}) MERGE (s:Script {name: 'scrum-master'}) MERGE (s)-[:OBSERVES]->(b) RETURN b, s";
  runQuery();
});
$('cypher').addEventListener('keydown', e => { if ((e.ctrlKey || e.metaKey) && e.key === 'Enter') { e.preventDefault(); runQuery(); } });
refreshGraph();
</script>
</body>
</html>
""";
}
