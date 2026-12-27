using System.Text;
using System.Text.Json;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Tools;

namespace IntoChat.Kernel.Hosting;

internal static class AgentDevUiEndpoints
{
    public static void MapAgentDevUiEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/devui", () => Results.Content(DevUiHtml, "text/html; charset=utf-8"));

        endpoints.MapGet("/devui/api/snapshot", (
            HttpContext http,
            IEnumerable<ISoftwareToolContributor> contributors) =>
        {
            using var ms = new MemoryStream();
            using (var writer = new Utf8JsonWriter(ms))
            {
                writer.WriteStartObject();
                writer.WriteString("status", "healthy");
                writer.WriteString("kernelUrl", $"{http.Request.Scheme}://{http.Request.Host}");
                writer.WriteStartArray("tools");
                writer.WriteStartObject();
                writer.WriteString("name", "window_open");
                writer.WriteString("description", "Open a native IntoChat OS application window or file.");
                writer.WriteEndObject();
                foreach (var c in contributors)
                {
                    foreach (var d in c.DescribeTools())
                    {
                        writer.WriteStartObject();
                        writer.WriteString("name", d.Name);
                        writer.WriteString("description", d.Description);
                        writer.WriteBoolean("requiresApproval", d.RequiresApproval);
                        writer.WriteEndObject();
                    }
                }
                writer.WriteEndArray();

                writer.WriteStartArray("screens");
                foreach (var (_, factory) in ScreenPackageRegistry.Registered)
                {
                    var pkg = factory();
                    writer.WriteStartObject();
                    writer.WriteString("id", pkg.Name);
                    writer.WriteString("title", pkg.Manifest.Title);
                    writer.WriteString("category", pkg.Manifest.Category ?? "Workspace");
                    if (pkg.Manifest.Window is { } w)
                    {
                        writer.WriteString("role", w.Role.ToString());
                        writer.WriteNumber("width", w.Width);
                        writer.WriteNumber("height", w.Height);
                    }
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            return Results.Text(Encoding.UTF8.GetString(ms.ToArray()), "application/json; charset=utf-8");
        });
    }

    private const string DevUiHtml = """
        <!doctype html>
        <html lang="en">
        <head>
          <meta charset="utf-8" />
          <meta name="viewport" content="width=device-width,initial-scale=1" />
          <title>IntoChat · Agent DevUI</title>
          <style>
            :root { color-scheme: dark; --bg: #13120F; --card: #1B1915; --border: #2C2823; --ink: #F3F0E9; --muted: #9C9488; --accent: #3B82F6; --ok: #4ADE80; }
            body { margin: 0; font-family: Inter, system-ui, sans-serif; background: var(--bg); color: var(--ink); padding: 24px; }
            h1 { margin: 0 0 6px; font-size: 20px; }
            p.sub { margin: 0 0 20px; color: var(--muted); font-size: 13px; }
            .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(320px, 1fr)); gap: 16px; }
            .card { background: var(--card); border: 1px solid var(--border); border-radius: 14px; padding: 16px; }
            .card h2 { margin: 0 0 12px; font-size: 14px; text-transform: uppercase; letter-spacing: .04em; color: var(--muted); }
            .row { padding: 8px 10px; border: 1px solid var(--border); border-radius: 10px; margin-bottom: 8px; }
            .name { font-family: "JetBrains Mono", monospace; font-size: 12px; font-weight: 600; color: #60A5FA; }
            .desc { font-size: 12px; color: var(--muted); margin-top: 3px; }
            .pill { display: inline-block; padding: 2px 8px; border-radius: 99px; font-size: 11px; background: #052E16; color: var(--ok); }
          </style>
        </head>
        <body>
          <h1>IntoChat · Agent DevUI <span class="pill" id="status">Live</span></h1>
          <p class="sub" id="meta">Loading runtime snapshot…</p>
          <div class="grid">
            <div class="card"><h2>Registered Agent Tools</h2><div id="tools"></div></div>
            <div class="card"><h2>Registered OS Screens</h2><div id="screens"></div></div>
          </div>
          <script>
            fetch('/devui/api/snapshot').then(r => r.json()).then(d => {
              document.getElementById('meta').textContent = `Kernel: ${d.kernelUrl} · ${d.tools.length} tools · ${d.screens.length} screens`;
              document.getElementById('tools').innerHTML = d.tools.map(t =>
                `<div class="row"><div class="name">${t.name}</div><div class="desc">${t.description}</div></div>`).join('');
              document.getElementById('screens').innerHTML = d.screens.map(s =>
                `<div class="row"><div class="name">${s.id}</div><div class="desc">${s.title} · ${s.category}${s.role ? ' · ' + s.role : ''}</div></div>`).join('');
            }).catch(e => { document.getElementById('status').textContent = 'Error'; document.getElementById('meta').textContent = String(e); });
          </script>
        </body>
        </html>
        """;
}
