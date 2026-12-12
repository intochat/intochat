# syntax=docker/dockerfile:1
# Unified ArtCraft MCP Suite container on :8000 (/status + /servers/<studio>/mcp Streamable HTTP).
# Bundles all 15 headless Rust ArtCraft CLI binaries from official storytold GitHub releases, probes each
# binary's supported MCP stdio arguments at build time, and exposes them via mcp-proxy --named-server-config.
FROM python:3.12-slim-bookworm

ARG TARGETARCH=amd64

RUN apt-get update && apt-get install -y --no-install-recommends \
      ca-certificates curl tar libfontconfig1 libasound2 libxkbcommon0 libgl1 \
    && rm -rf /var/lib/apt/lists/* \
    && pip install --no-cache-dir --root-user-action=ignore mcp-proxy==0.12.0 mcp==1.29.1 \
    && mkdir -p /workspaces /etc/artcraft

RUN set -eux; \
    case "${TARGETARCH}" in \
      amd64) ARCH="x86_64" ;; \
      arm64) ARCH="aarch64" ;; \
      *) echo "Unsupported TARGETARCH: ${TARGETARCH}" >&2; exit 1 ;; \
    esac; \
    STUDIOS="photocraft:0.24.6 filmcraft:0.21.1 vectorcraft:0.25.3 lightcraft:0.22.0 effectcraft:0.26.0 designcraft:0.22.0 pdfcraft:0.23.2 wordcraft:0.21.0 soundcraft:0.21.0 deckcraft:0.20.0 cadcraft:0.21.0 gridcraft:0.20.0 figcraft:0.20.0 texturecraft:0.7.3 materialcraft:0.5.0"; \
    for entry in ${STUDIOS}; do \
      APP="${entry%%:*}"; \
      VER="${entry##*:}"; \
      URL="https://github.com/storytold/${APP}/releases/download/v${VER}/${APP}-${VER}-linux-${ARCH}.tar.gz"; \
      TMP="/tmp/${APP}"; \
      mkdir -p "${TMP}"; \
      curl -fsSL --retry 3 "${URL}" | tar -xz -C "${TMP}" --strip-components=1 "${APP}-${VER}-linux-${ARCH}/bin/${APP}-cli"; \
      mv "${TMP}/bin/${APP}-cli" "/usr/local/bin/${APP}-cli"; \
      chmod +x "/usr/local/bin/${APP}-cli"; \
      rm -rf "${TMP}"; \
    done

RUN python - <<'EOF'
import glob, json, os, subprocess

init_msg = json.dumps({
    "jsonrpc": "2.0",
    "id": 1,
    "method": "initialize",
    "params": {
        "protocolVersion": "2024-11-05",
        "capabilities": {},
        "clientInfo": {"name": "build-probe", "version": "1.0"},
    },
}) + "\n"

servers = {}
for b in sorted(glob.glob("/usr/local/bin/*-cli")):
    app = os.path.basename(b)[:-len("-cli")]
    chosen = None
    for args in [
        ["mcp", "--automation-read-root", "/workspaces", "--automation-write-root", "/workspaces"],
        ["mcp"],
    ]:
        try:
            r = subprocess.run([b] + args, input=init_msg, capture_output=True, text=True, timeout=5)
            out = r.stdout or ""
        except subprocess.TimeoutExpired as err:
            out = err.stdout.decode() if isinstance(err.stdout, bytes) else (err.stdout or "")
        if "protocolVersion" in out:
            chosen = args
            break
    assert chosen is not None, f"MCP initialize handshake failed for {b}"
    servers[app] = {"command": b, "args": chosen}

assert len(servers) == 15, f"Expected 15 servers, got {len(servers)}"
with open("/etc/artcraft/servers.json", "w", encoding="utf-8") as f:
    json.dump({"mcpServers": servers}, f, indent=2)
    f.write("\n")
EOF

VOLUME /workspaces
EXPOSE 8000
CMD ["mcp-proxy", "--host", "0.0.0.0", "--port", "8000", "--named-server-config", "/etc/artcraft/servers.json"]
