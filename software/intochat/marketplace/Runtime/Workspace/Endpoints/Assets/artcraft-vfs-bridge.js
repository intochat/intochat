  <script data-artcraft-vfs-bridge="1">
    (function() {
      const appId = __APP_ID__;
      const title = __TITLE__;
      const supportedExtensions = __SUPPORTED_EXTS__;
      const brain = __BRAIN__;
      const params = new URLSearchParams(window.location.search);
      const initialDocParam = params.get('doc');
      let activeDocument = initialDocParam || __DOC__;
      const recentsUrl = brain
        ? '/brains/' + encodeURIComponent(brain) + '/studios/' + encodeURIComponent(appId) + '/recents'
        : null;
      const stateUrl = brain
        ? '/brains/' + encodeURIComponent(brain) + '/studios/' + encodeURIComponent(appId) + '/state'
        : null;
      let liveState = null;
      const mimeTypeFor = (fileName) => {
        const lower = (fileName || '').toLowerCase();
        if (lower.endsWith('.svg')) return 'image/svg+xml';
        if (lower.endsWith('.png')) return 'image/png';
        if (lower.endsWith('.jpg') || lower.endsWith('.jpeg')) return 'image/jpeg';
        if (lower.endsWith('.webp')) return 'image/webp';
        if (lower.endsWith('.json')) return 'application/json';
        return 'application/octet-stream';
      };
      const fileNameOf = (docPath) => {
        const cleaned = (docPath || '').trim().replace(/\\/g, '/').replace(/\/+$/, '');
        const idx = cleaned.lastIndexOf('/');
        return idx >= 0 ? cleaned.slice(idx + 1) : (cleaned || 'document.fig');
      };
      const dispatchSyntheticDrop = (bytes, docPath) => {
        const target = document.getElementById('figcraft_canvas') || document.querySelector('canvas') || window;
        if (!target || typeof DataTransfer !== 'function' || typeof File !== 'function') return false;
        const name = fileNameOf(docPath);
        const file = new File([bytes], name, { type: mimeTypeFor(name) });
        const dt = new DataTransfer();
        dt.items.add(file);
        const dropEvent = new DragEvent('drop', { bubbles: true, cancelable: true, dataTransfer: dt });
        target.dispatchEvent(dropEvent);
        return true;
      };
      const locate = async (path) => {
        if (!brain || typeof path !== 'string' || path.trim().length === 0) return null;
        const res = await fetch('/brains/' + encodeURIComponent(brain) + '/workspace/item?path=' + encodeURIComponent(path.trim()));
        return res.ok ? await res.json() : null;
      };
      const upload = async (found, bytes, planId) => {
        const ticket = await fetch(found.ticket + (planId ? '&planId=' + encodeURIComponent(planId) : ''), { method: 'POST' });
        if (!ticket.ok) return ticket;
        const granted = await ticket.json();
        return fetch(granted.url, { method: 'PUT', headers: { 'X-Upload': '1' }, body: bytes });
      };
      const bridge = {
        appId,
        title,
        supportedExtensions,
        getActiveDocument: () => activeDocument,
        setActiveDocument: (nextDoc) => {
          if (typeof nextDoc === 'string' && nextDoc.trim().length > 0) {
            activeDocument = nextDoc.trim();
            window.dispatchEvent(new CustomEvent('artcraft:document-changed', { detail: { appId, activeDocument } }));
          }
          return activeDocument;
        },
        getState: () => ({ appId, title, activeDocument, wasmReady: Boolean(window.wasmBindings), liveState }),
        fetchLiveState: async () => {
          if (!stateUrl) return null;
          const query = activeDocument ? ('?doc=' + encodeURIComponent(activeDocument)) : '';
          const res = await fetch(stateUrl + query);
          if (!res.ok) return null;
          liveState = await res.json();
          window.dispatchEvent(new CustomEvent('artcraft:state-updated', { detail: { appId, activeDocument, state: liveState } }));
          return liveState;
        },
        listRecents: async () => {
          if (!recentsUrl) return { recents: [], workspaceFiles: [], items: [] };
          const res = await fetch(recentsUrl);
          return res.ok ? await res.json() : { recents: [], workspaceFiles: [], items: [] };
        },
        recordRecent: async (docPath) => {
          if (!recentsUrl || typeof docPath !== 'string' || docPath.trim().length === 0) return null;
          const res = await fetch(recentsUrl, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ path: docPath.trim(), name: fileNameOf(docPath) })
          });
          return res.ok ? await res.json() : null;
        },
        loadArtifactBytes: async (docPath) => {
          const found = await locate(docPath || activeDocument);
          if (!found || !found.content) return null;
          const res = await fetch(found.content);
          if (!res.ok) return null;
          return new Uint8Array(await res.arrayBuffer());
        },
        openDocument: async (docPath) => {
          const targetPath = typeof docPath === 'string' && docPath.trim().length > 0 ? docPath.trim() : activeDocument;
          if (!targetPath) return false;
          bridge.setActiveDocument(targetPath);
          bridge.recordRecent(targetPath).catch(() => {});
          const bytes = await bridge.loadArtifactBytes(targetPath);
          if (!bytes) return false;
          const dropped = dispatchSyntheticDrop(bytes, targetPath);
          window.dispatchEvent(new CustomEvent('artcraft:document-opened', {
            detail: { appId, activeDocument: targetPath, byteLength: bytes.byteLength, dropped }
          }));
          return dropped;
        },
        openWorkspacePicker: async () => {
          if (!brain) return;
          const existing = document.getElementById('artcraft-vfs-picker');
          if (existing) existing.remove();
          const data = await bridge.listRecents();
          const items = Array.isArray(data.items) ? data.items : [];
          const overlay = document.createElement('div');
          overlay.id = 'artcraft-vfs-picker';
          overlay.style.cssText = 'position:fixed;inset:0;z-index:2147483647;background:rgba(11,14,20,0.76);display:grid;place-items:center;font-family:Inter,system-ui,sans-serif;color:#f3f4f6';
          const panel = document.createElement('div');
          panel.style.cssText = 'width:min(480px,92vw);max-height:75vh;overflow:auto;background:#161c2a;border:1px solid #242e42;border-radius:12px;padding:18px;box-shadow:0 20px 50px rgba(0,0,0,0.5)';
          const header = document.createElement('div');
          header.style.cssText = 'display:flex;justify-content:space-between;align-items:center;margin-bottom:12px';
          const heading = document.createElement('strong');
          heading.textContent = title + ' — Workspace & Recents';
          const closeBtn = document.createElement('button');
          closeBtn.type = 'button';
          closeBtn.textContent = 'Close';
          closeBtn.style.cssText = 'background:#242e42;color:#f3f4f6;border:none;border-radius:6px;padding:4px 10px;cursor:pointer';
          closeBtn.onclick = () => overlay.remove();
          header.append(heading, closeBtn);
          panel.append(header);
          if (items.length === 0) {
            const empty = document.createElement('div');
            empty.style.cssText = 'font-size:13px;color:#9aa7bd;padding:12px 0';
            empty.textContent = 'No matching workspace or recent files found.';
            panel.append(empty);
          } else {
            for (const item of items) {
              const row = document.createElement('button');
              row.type = 'button';
              row.style.cssText = 'width:100%;text-align:left;display:flex;justify-content:space-between;align-items:center;gap:8px;padding:10px 12px;margin-bottom:6px;background:#0e131d;color:#f3f4f6;border:1px solid #242e42;border-radius:8px;cursor:pointer';
              const label = document.createElement('span');
              label.textContent = item.name || item.path;
              const badge = document.createElement('span');
              badge.style.cssText = 'font-size:11px;color:#9aa7bd';
              badge.textContent = item.source === 'recent' ? 'Recent' : 'Workspace';
              row.append(label, badge);
              row.onclick = async () => {
                overlay.remove();
                await bridge.openDocument(item.path);
              };
              panel.append(row);
            }
          }
          overlay.onclick = (ev) => { if (ev.target === overlay) overlay.remove(); };
          overlay.append(panel);
          document.body.append(overlay);
        },
        saveArtifactBytes: async (bytes, docPath) => {
          const found = await locate(docPath || activeDocument);
          if (!found) return null;
          let res = await upload(found, bytes, null);
          if (res.status === 409) {
            const parked = await res.json();
            if (!window.confirm('Replace ' + found.name + ' in your workspace?')) return null;
            const answered = await fetch(found.overwrites + encodeURIComponent(parked.planId), {
              method: 'POST',
              headers: { 'Content-Type': 'application/json' },
              body: JSON.stringify({ approve: true })
            });
            if (!answered.ok) return null;
            res = await upload(found, bytes, parked.planId);
          }
          return res.ok ? { path: found.path, name: found.name } : null;
        },
        runCommand: (cmd, cmdParams) => {
          const detail = { appId, cmd, params: cmdParams || {}, activeDocument, result: null };
          if (typeof window.artcraftCommandHandler === 'function') {
            detail.result = window.artcraftCommandHandler(cmd, cmdParams || {}, activeDocument);
          }
          window.dispatchEvent(new CustomEvent('artcraft:command', { detail }));
          return { ok: true, appId, cmd, params: detail.params, activeDocument, result: detail.result };
        }
      };
      const studioWindowId = params.get('windowId') || ('win-' + Math.random().toString(36).slice(2, 10));
      const invokeStudioRpc = async (msg) => {
        const api = window[appId] || bridge;
        const tool = msg && msg.tool ? msg.tool : 'request';
        const target = msg && msg.target ? msg.target : '';
        const p = (msg && msg.params) || {};
        if (tool === 'commands') {
          if (typeof api.request === 'function') return await api.request('engine.commands', p);
          return { appId, commands: typeof api.listCommands === 'function' ? api.listCommands() : ['openDocument', 'saveArtifactBytes', 'runCommand', 'getState'] };
        }
        if (tool === 'execute') {
          if (typeof api.execute === 'function') return await api.execute(target, p);
          return bridge.runCommand(target, p);
        }
        if (typeof api.request === 'function') return await api.request(target, p);
        if (target === 'document.open' || target === 'openDocument') return { ok: await bridge.openDocument(p.path || p.doc || activeDocument), activeDocument };
        return bridge.getState();
      };
      const notifyBridgeReady = () => {
        if (!brain) return;
        fetch('/brains/' + encodeURIComponent(brain) + '/studios/' + encodeURIComponent(appId) + '/bridge-ready', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ windowId: studioWindowId, documentPath: activeDocument })
        }).catch(() => {});
      };
      const connectLoopbackRpc = () => {
        if (!brain || typeof WebSocket !== 'function' || window.location.protocol === 'about:') return;
        try {
          const proto = window.location.protocol === 'https:' ? 'wss:' : 'ws:';
          const wsUrl = proto + '//' + window.location.host + '/brains/' + encodeURIComponent(brain) + '/studios/' + encodeURIComponent(appId) + '/rpc?windowId=' + encodeURIComponent(studioWindowId) + '&doc=' + encodeURIComponent(activeDocument || '');
          const ws = new WebSocket(wsUrl);
          ws.addEventListener('open', notifyBridgeReady);
          ws.addEventListener('message', async (ev) => {
            let req;
            try { req = JSON.parse(ev.data || '{}'); } catch (_) { return; }
            if (!req || !req.requestId) return;
            try {
              const res = await invokeStudioRpc(req);
              ws.send(JSON.stringify({ requestId: req.requestId, ok: true, resultJson: JSON.stringify(res ?? { ok: true }) }));
            } catch (err) {
              ws.send(JSON.stringify({ requestId: req.requestId, ok: false, error: String(err && err.message ? err.message : err) }));
            }
          });
          bridge.rpcSocket = ws;
        } catch (_) {}
      };
      window[appId] = bridge;
      window.artcraftStudio = bridge;
      notifyBridgeReady();
      connectLoopbackRpc();
      bridge.fetchLiveState().catch(() => {});
      window.addEventListener('message', (event) => {
        const data = event && event.data;
        if (!data || typeof data !== 'object') return;
        if (data.type === 'artcraft:open' && typeof data.document === 'string') {
          bridge.openDocument(data.document).catch(() => {});
        } else if (data.type === 'artcraft:open-picker') {
          bridge.openWorkspacePicker().catch(() => {});
        } else if (data.type === 'artcraft:command') {
          bridge.runCommand(data.command, data.params);
        }
      });
      if (brain && initialDocParam && initialDocParam.trim().length > 0) {
        const docToOpen = initialDocParam.trim();
        let booted = false;
        const tryOpenOnCanvas = () => {
          if (booted) return true;
          const canvas = document.getElementById('figcraft_canvas') || document.querySelector('canvas');
          if (!canvas) return false;
          booted = true;
          setTimeout(() => { bridge.openDocument(docToOpen).catch(() => {}); }, 250);
          return true;
        };
        const startCanvasWatch = () => {
          if (tryOpenOnCanvas()) return;
          const observer = new MutationObserver(() => {
            if (tryOpenOnCanvas()) observer.disconnect();
          });
          if (document.body) {
            observer.observe(document.body, { childList: true, subtree: true });
          }
          setTimeout(() => {
            observer.disconnect();
            if (!booted) {
              booted = true;
              bridge.openDocument(docToOpen).catch(() => {});
            }
          }, 10000);
        };
        if (document.readyState === 'loading') {
          document.addEventListener('DOMContentLoaded', startCanvasWatch, { once: true });
        } else {
          startCanvasWatch();
        }
      }
      if (brain && typeof EventSource === 'function') {
        try {
          const sseUrl = '/brains/' + encodeURIComponent(brain) + '/studios/' + encodeURIComponent(appId) + '/events';
          const source = new EventSource(sseUrl);
          source.addEventListener('studio-document-updated', async (ev) => {
            try {
              const payload = JSON.parse(ev.data || '{}');
              const nextDoc = payload.documentPath || activeDocument;
              if (typeof nextDoc === 'string' && nextDoc.trim().length > 0) {
                activeDocument = nextDoc.trim();
              }
              const bytes = await bridge.loadArtifactBytes(activeDocument);
              const dropped = bytes && window.__artcraftHandlesReload !== true ? dispatchSyntheticDrop(bytes, activeDocument) : false;
              const nextState = await bridge.fetchLiveState().catch(() => null);
              window.dispatchEvent(new CustomEvent('artcraft:document-reloaded', {
                detail: { appId, activeDocument, revision: payload.revision, byteLength: bytes ? bytes.byteLength : 0, dropped, state: nextState }
              }));
            } catch (_) {}
          });
          bridge.eventSource = source;
        } catch (_) {}
      }
    })();
  </script>
