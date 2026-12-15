using System.Net;
using System.Text.Json;
using IntoChat.OS.Modules.ArtCraft;

namespace IntoChat.OS.Modules.Apps;

// The studio page of a catalog studio that has no published web release (SolidCraft today): a working 3D scene surface instead of
// a download button that can only fail. It opens the active workspace document through the VFS bridge (Wavefront OBJ, or glTF
// JSON with embedded buffers), shows it as a wireframe the person orbits and zooms, subdivides it, and saves it back as OBJ.
// Without a document it starts from a cube. Everything runs in the page; nothing is fetched but the person's own file.
internal static class ArtCraftSceneStudio
{
    public static string Render(ArtCraftAppDescriptor d, string? activeDocument, string bridgeScript)
    {
        ArgumentNullException.ThrowIfNull(d);
        var title = WebUtility.HtmlEncode(d.Title);
        var subtitle = WebUtility.HtmlEncode(d.Subtitle);
        var accent = WebUtility.HtmlEncode(d.AccentHex);
        var doc = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(activeDocument) ? d.DefaultDocument : activeDocument);
        var extensions = WebUtility.HtmlEncode(string.Join(" ", d.SupportedExtensions));
        var accentJson = JsonSerializer.Serialize(d.AccentHex, IntoChat.OS.Modules.Apps.WorkspacePascalJsonContext.Default.String);
        var cli = WebUtility.HtmlEncode(d.CliBinary);

        return $$"""
<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1" />
  <title>{{title}} — ArtCraft Studio</title>
{{bridgeScript}}
  <style>
    html, body { margin: 0; height: 100%; background: #0b0e14; color: #e6ecf5; font: 13px Inter, system-ui, sans-serif; }
    body { display: grid; grid-template-rows: auto 1fr; }
    header { display: flex; flex-wrap: wrap; gap: 10px; align-items: center; padding: 10px 14px; border-bottom: 1px solid #242e42; }
    header strong { border-left: 3px solid {{accent}}; padding-left: 10px; font-size: 15px; }
    header .doc { font-family: Inter, system-ui, sans-serif; font-variant-numeric: tabular-nums; color: #9ca3af; }
    button { background: #161c2a; color: #e6ecf5; border: 1px solid #242e42; border-radius: 7px; padding: 6px 12px; cursor: pointer; }
    button.primary { background: {{accent}}; color: #0b0e14; border: none; font-weight: 700; }
    #stats { margin-left: auto; color: #9aa7bd; font-family: Inter, system-ui, sans-serif; font-variant-numeric: tabular-nums; }
    canvas { width: 100%; height: 100%; display: block; cursor: grab; touch-action: none; }
  </style>
</head>
<body>
  <header data-artcraft-app="{{d.Id}}">
    <strong>{{title}}</strong><span style="color:#9aa7bd">{{subtitle}}</span>
    <span class="doc" id="active-doc">{{doc}}</span>
    <button id="open">Open</button>
    <button id="subdivide">Subdivide</button>
    <button id="reset">Reset view</button>
    <button id="save" class="primary">Save OBJ</button>
    <span id="stats" role="status"></span>
    <span style="color:#6f7d95;font-variant-numeric:tabular-nums" title="Headless runs of this studio">{{cli}}</span>
  </header>
  <canvas id="viewport" aria-label="{{title}} scene viewport" title="Drag to orbit, wheel to zoom ({{extensions}})"></canvas>
  <script>
    (function() {
      const accent = {{accentJson}};
      const studio = window.artcraftStudio;
      const canvas = document.getElementById('viewport');
      const stats = document.getElementById('stats');
      const ctx = canvas.getContext('2d');
      let mesh = cube(), yaw = 0.7, pitch = 0.45, zoom = 1, dragging = null;

      function cube() {
        const v = [];
        for (const x of [-1, 1]) for (const y of [-1, 1]) for (const z of [-1, 1]) v.push([x, y, z]);
        return { vertices: v, faces: [[0,1,3,2],[4,6,7,5],[0,4,5,1],[2,3,7,6],[0,2,6,4],[1,5,7,3]] };
      }
      function parseObj(text) {
        const vertices = [], faces = [];
        for (const line of text.split(/\r?\n/)) {
          const parts = line.trim().split(/\s+/);
          if (parts[0] === 'v') vertices.push(parts.slice(1, 4).map(Number));
          else if (parts[0] === 'f') faces.push(parts.slice(1).map(p => {
            const i = parseInt(p.split('/')[0], 10);
            return i < 0 ? vertices.length + i : i - 1;
          }));
        }
        return { vertices, faces };
      }
      function parseGltf(text) {
        const gltf = JSON.parse(text), vertices = [], faces = [];
        const buffers = (gltf.buffers || []).map(b => {
          const m = /^data:.*?;base64,(.*)$/.exec(b.uri || '');
          return m ? Uint8Array.from(atob(m[1]), c => c.charCodeAt(0)).buffer : null;
        });
        const read = (index, size) => {
          const acc = gltf.accessors[index], view = gltf.bufferViews[acc.bufferView], buffer = buffers[view.buffer];
          if (!buffer) return [];
          const offset = (view.byteOffset || 0) + (acc.byteOffset || 0);
          const Type = acc.componentType === 5126 ? Float32Array : acc.componentType === 5125 ? Uint32Array : Uint16Array;
          return Array.from(new Type(buffer, offset, acc.count * size));
        };
        for (const m of gltf.meshes || []) for (const p of m.primitives || []) {
          const base = vertices.length, pos = read(p.attributes.POSITION, 3);
          for (let i = 0; i < pos.length; i += 3) vertices.push([pos[i], pos[i + 1], pos[i + 2]]);
          const idx = p.indices === undefined ? [...Array(pos.length / 3).keys()] : read(p.indices, 1);
          for (let i = 0; i + 2 < idx.length; i += 3) faces.push([base + idx[i], base + idx[i + 1], base + idx[i + 2]]);
        }
        return { vertices, faces };
      }
      function subdivide(m) {
        const vertices = m.vertices.slice(), faces = [], mids = new Map();
        const mid = (a, b) => {
          const key = a < b ? a + ':' + b : b + ':' + a;
          if (!mids.has(key)) { mids.set(key, vertices.length); vertices.push(m.vertices[a].map((c, i) => (c + m.vertices[b][i]) / 2)); }
          return mids.get(key);
        };
        for (const f of m.faces) {
          const center = vertices.length;
          vertices.push([0, 1, 2].map(i => f.reduce((s, v) => s + m.vertices[v][i], 0) / f.length));
          for (let i = 0; i < f.length; i++) faces.push([f[i], mid(f[i], f[(i + 1) % f.length]), center, mid(f[(i + f.length - 1) % f.length], f[i])]);
        }
        return { vertices, faces };
      }
      function toObj(m) {
        return '# ' + document.title + '\n' + m.vertices.map(v => 'v ' + v.join(' ')).join('\n') + '\n' +
          m.faces.map(f => 'f ' + f.map(i => i + 1).join(' ')).join('\n') + '\n';
      }
      function draw() {
        const w = canvas.clientWidth, h = canvas.clientHeight, dpr = window.devicePixelRatio || 1;
        canvas.width = w * dpr; canvas.height = h * dpr; ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
        ctx.clearRect(0, 0, w, h);
        if (mesh.vertices.length === 0) { stats.textContent = 'empty scene'; return; }
        const lo = [0, 1, 2].map(i => Math.min(...mesh.vertices.map(v => v[i])));
        const hi = [0, 1, 2].map(i => Math.max(...mesh.vertices.map(v => v[i])));
        const center = lo.map((l, i) => (l + hi[i]) / 2), extent = Math.max(...hi.map((x, i) => x - lo[i])) || 1;
        const scale = Math.min(w, h) * 0.38 * zoom / (extent / 2);
        const cy = Math.cos(yaw), sy = Math.sin(yaw), cp = Math.cos(pitch), sp = Math.sin(pitch);
        const projected = mesh.vertices.map(v => {
          const x = v[0] - center[0], y = v[1] - center[1], z = v[2] - center[2];
          const x1 = x * cy - z * sy, z1 = x * sy + z * cy, y1 = y * cp - z1 * sp;
          return [w / 2 + x1 * scale, h / 2 - y1 * scale];
        });
        ctx.strokeStyle = accent; ctx.globalAlpha = 0.85; ctx.lineWidth = 1;
        ctx.beginPath();
        for (const f of mesh.faces) {
          const first = projected[f[0]]; if (!first) continue;
          ctx.moveTo(first[0], first[1]);
          for (let i = 1; i <= f.length; i++) { const p = projected[f[i % f.length]]; if (p) ctx.lineTo(p[0], p[1]); }
        }
        ctx.stroke();
        stats.textContent = mesh.vertices.length + ' vertices · ' + mesh.faces.length + ' faces';
      }
      async function open() {
        if (!studio) return;
        const path = studio.getActiveDocument();
        document.getElementById('active-doc').textContent = path;
        const bytes = await studio.loadArtifactBytes(path);
        if (!bytes) { stats.textContent = 'Could not open ' + path + ' (sign in, or pick a file in your workspace).'; draw(); return; }
        const text = new TextDecoder().decode(bytes);
        try { mesh = /\.gltf$/i.test(path) ? parseGltf(text) : parseObj(text); }
        catch (error) { stats.textContent = 'Not a readable OBJ or glTF file: ' + error; return; }
        draw();
      }
      canvas.addEventListener('pointerdown', e => { dragging = [e.clientX, e.clientY]; canvas.setPointerCapture(e.pointerId); });
      canvas.addEventListener('pointerup', () => { dragging = null; });
      canvas.addEventListener('pointermove', e => {
        if (!dragging) return;
        yaw += (e.clientX - dragging[0]) * 0.01; pitch = Math.max(-1.5, Math.min(1.5, pitch + (e.clientY - dragging[1]) * 0.01));
        dragging = [e.clientX, e.clientY]; draw();
      });
      canvas.addEventListener('wheel', e => { e.preventDefault(); zoom = Math.max(0.2, Math.min(8, zoom * (e.deltaY < 0 ? 1.1 : 0.9))); draw(); }, { passive: false });
      document.getElementById('open').addEventListener('click', open);
      document.getElementById('subdivide').addEventListener('click', () => { if (mesh.faces.length < 200000) { mesh = subdivide(mesh); draw(); } });
      document.getElementById('reset').addEventListener('click', () => { yaw = 0.7; pitch = 0.45; zoom = 1; draw(); });
      document.getElementById('save').addEventListener('click', async () => {
        if (!studio) return;
        const target = studio.getActiveDocument().replace(/\.[^./]+$/, '') + '.obj';
        const saved = await studio.saveArtifactBytes(new TextEncoder().encode(toObj(mesh)), target);
        stats.textContent = saved ? 'Saved ' + saved.path : 'Not saved (sign in to save into your workspace).';
      });
      window.addEventListener('artcraft:document-changed', open);
      window.addEventListener('resize', draw);
      draw();
      if (/\.(obj|gltf)$/i.test(studio ? studio.getActiveDocument() : '')) open();
    })();
  </script>
</body>
</html>
""";
    }
}
