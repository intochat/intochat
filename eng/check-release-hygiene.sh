#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
install_sh="$repo_root/eng/install/install.sh"
install_ps1="$repo_root/eng/install/install.ps1"
winget_yaml="$repo_root/eng/release/winget/IntoChat.yaml"
brew_cask="$repo_root/eng/release/homebrew/intochat.rb"
info_plist="$repo_root/ui/macos/Runner/Info.plist"

fail() {
  echo "::error::$1" >&2
  exit 1
}

# 1. Shell installer syntax & zero legacy desktop references
bash -n "$install_sh" || fail "eng/install/install.sh has shell syntax errors"
if grep -Fq "IntoChat.Desktop" "$install_sh"; then
  fail "eng/install/install.sh must not reference legacy IntoChat.Desktop"
fi

# 2. PowerShell installer guards
if grep -Fiq "IntoChat.Desktop" "$install_ps1"; then
  fail "eng/install/install.ps1 must not reference legacy IntoChat.Desktop"
fi
grep -Fq "intochat_os_flutter.exe" "$install_ps1" || fail "eng/install/install.ps1 must reference intochat_os_flutter.exe"
grep -Fq "IntoChat.Kernel.exe" "$install_ps1" || fail "eng/install/install.ps1 must reference IntoChat.Kernel.exe"

# 3. Winget manifest guards
if grep -Fiq "IntoChat.Desktop" "$winget_yaml"; then
  fail "eng/release/winget/IntoChat.yaml must not reference legacy IntoChat.Desktop"
fi
grep -Fq "intochat_os_flutter.exe" "$winget_yaml" || fail "eng/release/winget/IntoChat.yaml must reference intochat_os_flutter.exe"

# 4. Homebrew cask guards
if grep -Fiq "IntoChat.Desktop" "$brew_cask"; then
  fail "eng/release/homebrew/intochat.rb must not reference legacy IntoChat.Desktop"
fi
grep -Fq "IntoChat OS.app" "$brew_cask" || fail "eng/release/homebrew/intochat.rb must bundle IntoChat OS.app"

# 5. macOS Info.plist semantic validation via plistlib
python3 - "$info_plist" <<'PY'
import plistlib
import sys

with open(sys.argv[1], "rb") as f:
    plist = plistlib.load(f)

url_types = plist.get("CFBundleURLTypes") or []
schemes = [
    scheme
    for entry in url_types
    if isinstance(entry, dict)
    for scheme in (entry.get("CFBundleURLSchemes") or [])
]
if "intochat" not in schemes:
    raise SystemExit("ui/macos/Runner/Info.plist must register the 'intochat' URL scheme in CFBundleURLTypes")

min_os = plist.get("LSMinimumSystemVersion")
if min_os != "14.0":
    raise SystemExit(f"ui/macos/Runner/Info.plist LSMinimumSystemVersion must be '14.0', found {min_os!r}")
PY

echo "Release hygiene checks passed."
