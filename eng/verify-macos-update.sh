#!/usr/bin/env bash
set -euo pipefail

if [ "$#" -lt 2 ]; then
  echo "Usage: $0 <release_tag_n> <release_tag_n_plus_1>  (e.g. $0 v0.45.0 v0.45.1)" >&2
  exit 2
fi

TAG_N="$1"
TAG_NEXT="$2"
VER_N="${TAG_N#v}"
VER_NEXT="${TAG_NEXT#v}"
REPO="${INTOCHAT_GH_REPO:-intochat/intochat}"
WORK_DIR="$(mktemp -d "${TMPDIR:-/tmp}/intochat-macos-e2e.XXXXXXXXXX")"
trap 'rm -rf "$WORK_DIR"' EXIT

echo "==> 1. Downloading macOS Release ${TAG_N} from GitHub (${REPO})"
PKG_URL="https://github.com/${REPO}/releases/download/${TAG_N}/IntoChat-macos-arm64.pkg"
SUMS_URL="https://github.com/${REPO}/releases/download/${TAG_N}/SHA256SUMS"
curl -fsSL "$PKG_URL" -o "$WORK_DIR/IntoChat-macos-arm64.pkg"
curl -fsSL "$SUMS_URL" -o "$WORK_DIR/SHA256SUMS"

EXPECTED_SHA="$(awk '$2=="IntoChat-macos-arm64.pkg"{print tolower($1)}' "$WORK_DIR/SHA256SUMS")"
ACTUAL_SHA="$(shasum -a 256 "$WORK_DIR/IntoChat-macos-arm64.pkg" | awk '{print tolower($1)}')"
if [ -n "$EXPECTED_SHA" ] && [ "$EXPECTED_SHA" != "$ACTUAL_SHA" ]; then
  echo "SHA-256 mismatch: expected $EXPECTED_SHA, got $ACTUAL_SHA" >&2
  exit 1
fi
echo "    Verified SHA-256: $ACTUAL_SHA"

echo "==> 2. Verifying Release ${TAG_NEXT} macOS Velopack feed on GitHub"
FEED_URL="https://github.com/${REPO}/releases/download/${TAG_NEXT}/releases.osx-arm64.json"
curl -fsSL "$FEED_URL" -o "$WORK_DIR/releases.osx-arm64.json"
grep -q "\"Version\":\"${VER_NEXT}\"" "$WORK_DIR/releases.osx-arm64.json" || grep -q "\"Version\": \"${VER_NEXT}\"" "$WORK_DIR/releases.osx-arm64.json"
echo "    Verified releases.osx-arm64.json advertises ${VER_NEXT}"

echo "==> 3. Install ${TAG_N} package (prompts for admin if installing to /Applications)"
sudo installer -pkg "$WORK_DIR/IntoChat-macos-arm64.pkg" -target /

APP_BIN="/Applications/IntoChat OS.app/Contents/MacOS/IntoChat.OS"
if [ ! -x "$APP_BIN" ]; then
  echo "Expected launcher binary at $APP_BIN" >&2
  exit 1
fi

INSTALLED_VER="$("$APP_BIN" --version)"
echo "    Installed version: $INSTALLED_VER (expected $VER_N)"
[ "$INSTALLED_VER" = "$VER_N" ]

echo "==> 4. Launching ${TAG_N} headlessly to verify live GitHub auto-update to ${VER_NEXT}"
# Releases before the single home key read INTOCHAT_HOME in the supervisor and IntoChatOS__Home in the kernel.
export IntoChatOS__Home="$WORK_DIR/home"
export INTOCHAT_HOME="$WORK_DIR/home"
export INTOCHAT_UPDATE_CHECK_DELAY_MS=1000
VERIFY_USER="verify-updater"
VERIFY_PASS="$(openssl rand -hex 24)"
export IntoChatOS__Auth__Username="$VERIFY_USER"
export IntoChatOS__Auth__Password="$VERIFY_PASS"
"$APP_BIN" --headless --urls=http://127.0.0.1:5399 &
APP_PID=$!

for _ in $(seq 1 60); do
  if curl -fsS -u "${VERIFY_USER}:${VERIFY_PASS}" http://127.0.0.1:5399/api/os/updates/status | grep -q '"phase":"ReadyToApply"'; then
    echo "    Update ${VER_NEXT} downloaded from GitHub and ReadyToApply!"
    break
  fi
  sleep 2
done

curl -fsS -u "${VERIFY_USER}:${VERIFY_PASS}" -X POST -H 'content-type: application/json' -d '{"restart":true}' http://127.0.0.1:5399/api/os/updates/apply
sleep 8

UPDATED_VER="$("$APP_BIN" --version)"
echo "    Post-update version: $UPDATED_VER (expected $VER_NEXT)"
[ "$UPDATED_VER" = "$VER_NEXT" ]
echo "==> PASS: macOS live GitHub Releases E2E auto-update ${VER_N} -> ${VER_NEXT} verified!"
