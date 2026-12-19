using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Modules.Apps.Scripts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Kernel.DevUI;

internal static class RunsPage
{
    internal static void Map(IEndpointRouteBuilder app)
    {
        _ = app.MapGet("/runs.json", async (string? id, int? limit, IServiceProvider services, [FromServices] ILoggerFactory loggerFactory) =>
        {
            var brain = RequireCallerBrainId(services);
            var mounted = await LoadMountedBehaviorsAsync(services, brain, loggerFactory);
            if (id is { Length: > 0 })
            {
                var single = mounted.FirstOrDefault(m => string.Equals(m.ScriptId, id, StringComparison.Ordinal));
                return single is not null ? Results.Json(single, BehaviorHostJsonContext.Default.BehaviorScriptManifest) : Results.NotFound();
            }

            return Results.Json(mounted.Take(limit ?? 100).ToArray(), BehaviorHostJsonContext.Default.BehaviorScriptManifestArray);
        });
        _ = app.MapGet("/runs/", static () => Results.Content(Html, "text/html"));
    }

    private static string RequireCallerBrainId(IServiceProvider services)
        => ((services.GetService(typeof(DigitalBrain.Access.ICallerAmbient)) as DigitalBrain.Access.ICallerAmbient)?.Current
            ?? throw new UnauthorizedAccessException("The request carries no caller.")).Brain.Value;

    private static async Task<BehaviorScriptManifest[]> LoadMountedBehaviorsAsync(
        IServiceProvider services,
        string brainId,
        ILoggerFactory loggerFactory)
    {
        try
        {
            var hostId = new DigitalBrain.NeuronId(new DigitalBrain.BrainId(brainId), "behavior.host", IBehaviorHost.DefaultKey);
            return await SiloNeurons.Get<IBehaviorHost>(services, hostId).ListMounted();
        }
        catch (Exception ex)
        {
            loggerFactory.CreateLogger(typeof(RunsPage)).LogDebug(ex, "IBehaviorHost unavailable on /runs.json.");
            return [];
        }
    }

    private const string Html = """
        <!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
        <title>Mounted Behaviors</title><style>
        :root{color-scheme:light dark;--bg:#fff;--fg:#1b1b1f;--muted:#6b6b76;--line:#e4e4e9;--run:#2563eb;--wait:#b45309;--ok:#15803d;--bad:#b91c1c}
        @media (prefers-color-scheme:dark){:root{--bg:#111114;--fg:#ececf1;--muted:#9a9aa5;--line:#2a2a31;--run:#60a5fa;--wait:#fbbf24;--ok:#4ade80;--bad:#f87171}}
        body{margin:0;padding:16px;background:var(--bg);color:var(--fg);font:14px/1.4 system-ui,sans-serif}
        h1{font-size:18px;margin:0 0 12px}table{border-collapse:collapse;width:100%}th,td{text-align:left;padding:6px 8px;border-bottom:1px solid var(--line);vertical-align:top}
        th{color:var(--muted);font-weight:500}.Mounted,.Running{color:var(--ok)}.Draining{color:var(--wait)}.Faulted{color:var(--bad)}
        code{font-size:12px;color:var(--muted)}td.title{max-width:40ch;overflow-wrap:anywhere}</style></head>
        <body><h1>Mounted Behaviors</h1><table><thead><tr><th>Status</th><th>Script</th><th>Signals</th><th>Error</th><th>Mounted</th></tr></thead>
        <tbody id="rows"></tbody></table><script>
        const esc=s=>String(s??"").replace(/[&<>"]/g,c=>({"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;"}[c]));
        async function load(){try{const r=await fetch("/runs.json");const items=await r.json();
        document.getElementById("rows").innerHTML=items.map(x=>`<tr><td class="${esc(x.status)}">${esc(x.status)}</td><td class="title"><code>${esc(x.scriptId)}</code></td><td>${esc((x.subscribedSignals??[]).join(", "))}</td><td>${esc(x.lastError??"")}</td><td>${x.mountedAt?new Date(x.mountedAt).toLocaleTimeString():""}</td></tr>`).join("")}catch(e){}}
        load();setInterval(load,2000);</script></body></html>
        """;
}
