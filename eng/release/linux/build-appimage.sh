#!/usr/bin/env bash
set -euo pipefail

if [ "$#" -lt 4 ]; then
  echo "Usage: $0 <bundle_dir> <output_dir> <version> <arch: x86_64|aarch64>" >&2
  exit 2
fi

BUNDLE_DIR="$1"
OUTPUT_DIR="$2"
VERSION="$3"
APPIMAGE_ARCH="$4"
REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)"

if [ ! -d "$BUNDLE_DIR" ]; then
  echo "Bundle directory does not exist: $BUNDLE_DIR" >&2
  exit 1
fi

if ! command -v appimagetool >/dev/null 2>&1; then
  echo "appimagetool not found on PATH; skipping standalone AppImage script." >&2
  exit 0
fi

mkdir -p "$OUTPUT_DIR"
STAGE_DIR="$(mktemp -d "${TMPDIR:-/tmp}/intochat-appimage.XXXXXXXXXX")"
trap 'rm -rf "$STAGE_DIR"' EXIT

APPDIR="$STAGE_DIR/IntoChat.AppDir"
mkdir -p "$APPDIR/usr/lib/intochat-os" "$APPDIR/usr/bin"
cp -a "$BUNDLE_DIR/." "$APPDIR/usr/lib/intochat-os/"

cat > "$APPDIR/AppRun" <<'EOF'
#!/bin/sh
HERE="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"
exec "$HERE/usr/lib/intochat-os/intochat" "$@"
EOF
chmod 755 "$APPDIR/AppRun"

cat > "$APPDIR/intochat.desktop" <<'EOF'
[Desktop Entry]
Type=Application
Name=IntoChat OS
Comment=Local-first AI operating system
Exec=intochat
Icon=intochat
Categories=Network;Chat;Utility;Development;
Terminal=false
EOF

ICON_SRC="$REPO_ROOT/ui/web/icons/Icon-512.png"
if [ -f "$ICON_SRC" ]; then
  cp "$ICON_SRC" "$APPDIR/intochat.png"
  cp "$ICON_SRC" "$APPDIR/.DirIcon"
fi

STABLE_IMG="$OUTPUT_DIR/IntoChat-linux-${APPIMAGE_ARCH}.AppImage"
VERSIONED_IMG="$OUTPUT_DIR/IntoChat-${VERSION}-linux-${APPIMAGE_ARCH}.AppImage"
ARCH="$APPIMAGE_ARCH" appimagetool --no-appstream "$APPDIR" "$VERSIONED_IMG"
cp -f "$VERSIONED_IMG" "$STABLE_IMG"
chmod 755 "$VERSIONED_IMG" "$STABLE_IMG"
echo "Built $VERSIONED_IMG and $STABLE_IMG"
