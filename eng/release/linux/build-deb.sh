#!/usr/bin/env bash
set -euo pipefail

if [ "$#" -lt 4 ]; then
  echo "Usage: $0 <bundle_dir> <output_dir> <version> <arch: amd64|arm64>" >&2
  exit 2
fi

BUNDLE_DIR="$1"
OUTPUT_DIR="$2"
VERSION="$3"
DEB_ARCH="$4"
REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)"

if [ ! -d "$BUNDLE_DIR" ]; then
  echo "Bundle directory does not exist: $BUNDLE_DIR" >&2
  exit 1
fi

mkdir -p "$OUTPUT_DIR"
STAGE_DIR="$(mktemp -d "${TMPDIR:-/tmp}/intochat-deb.XXXXXXXXXX")"
trap 'rm -rf "$STAGE_DIR"' EXIT

PKG_ROOT="$STAGE_DIR/pkg"
mkdir -p \
  "$PKG_ROOT/DEBIAN" \
  "$PKG_ROOT/usr/lib/intochat-os" \
  "$PKG_ROOT/usr/bin" \
  "$PKG_ROOT/usr/share/applications" \
  "$PKG_ROOT/usr/share/icons/hicolor/512x512/apps"

cp -a "$BUNDLE_DIR/." "$PKG_ROOT/usr/lib/intochat-os/"
chmod 755 "$PKG_ROOT/usr/lib/intochat-os/intochat" || true
chmod 755 "$PKG_ROOT/usr/lib/intochat-os/IntoChat.OS" || true
chmod 755 "$PKG_ROOT/usr/lib/intochat-os/intochat_os_flutter" || true
chmod 755 "$PKG_ROOT/usr/lib/intochat-os/os/IntoChat.Kernel" || true
chmod 755 "$PKG_ROOT/usr/lib/intochat-os/unithost/IntoChat.Sandbox" || true

cat > "$PKG_ROOT/DEBIAN/prerm" <<'EOF'
#!/bin/sh
set -e
pkill -TERM -f '/usr/lib/intochat-os/' >/dev/null 2>&1 || true
sleep 1
pkill -KILL -f '/usr/lib/intochat-os/' >/dev/null 2>&1 || true
EOF
chmod 755 "$PKG_ROOT/DEBIAN/prerm"

cat > "$PKG_ROOT/DEBIAN/postinst" <<'EOF'
#!/bin/sh
set -e
gtk-update-icon-cache -q -t -f /usr/share/icons/hicolor >/dev/null 2>&1 || true
update-desktop-database -q /usr/share/applications >/dev/null 2>&1 || true
EOF
chmod 755 "$PKG_ROOT/DEBIAN/postinst"

cat > "$PKG_ROOT/DEBIAN/postrm" <<'EOF'
#!/bin/sh
set -e
gtk-update-icon-cache -q -t -f /usr/share/icons/hicolor >/dev/null 2>&1 || true
update-desktop-database -q /usr/share/applications >/dev/null 2>&1 || true
EOF
chmod 755 "$PKG_ROOT/DEBIAN/postrm"

cat > "$PKG_ROOT/usr/bin/intochat" <<'EOF'
#!/bin/sh
exec /usr/lib/intochat-os/intochat "$@"
EOF
chmod 755 "$PKG_ROOT/usr/bin/intochat"

cat > "$PKG_ROOT/usr/share/applications/intochat.desktop" <<'EOF'
[Desktop Entry]
Type=Application
Name=IntoChat OS
Comment=Local-first AI operating system with Ino and ArtCraft studios
Exec=/usr/bin/intochat
Icon=intochat
Terminal=false
Categories=Network;Chat;Utility;Development;
StartupWMClass=io.intochat.os
EOF
chmod 644 "$PKG_ROOT/usr/share/applications/intochat.desktop"

ICON_SRC="$REPO_ROOT/ui/web/icons/Icon-512.png"
if [ -f "$ICON_SRC" ]; then
  cp "$ICON_SRC" "$PKG_ROOT/usr/share/icons/hicolor/512x512/apps/intochat.png"
  chmod 644 "$PKG_ROOT/usr/share/icons/hicolor/512x512/apps/intochat.png"
fi

INSTALLED_KB="$(du -sk "$PKG_ROOT/usr" | awk '{print $1}')"
cat > "$PKG_ROOT/DEBIAN/control" <<EOF
Package: intochat-os
Version: ${VERSION}
Section: utils
Priority: optional
Architecture: ${DEB_ARCH}
Maintainer: IntoChat <support@intochat.io>
Installed-Size: ${INSTALLED_KB}
Depends: libc6 (>= 2.39), libgtk-3-0t64 | libgtk-3-0, liblzma5, libgstreamer1.0-0, libgstreamer-plugins-base1.0-0, libasound2t64 | libasound2, libepoxy0
Recommends: bubblewrap, fuse3 | fuse
Homepage: https://intochat.io
Description: IntoChat OS Desktop
 Local-first AI operating system with Ino, live C# micro-apps,
 ArtCraft studios, and hardware-confined sandboxes.
EOF

STABLE_DEB="$OUTPUT_DIR/intochat_${DEB_ARCH}.deb"
dpkg-deb --build --root-owner-group "$PKG_ROOT" "$STABLE_DEB"
echo "Built $STABLE_DEB"
