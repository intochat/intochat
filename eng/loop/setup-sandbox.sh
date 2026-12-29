#!/usr/bin/env bash
set -euo pipefail

# Idempotent Linux cloud sandbox bootstrap for Google Stitch Loop / Jules.
# Installs the pinned .NET 11 SDK (from global.json) and Flutter 3.47.6,
# restores NuGet + Dart dependencies, and verifies toolchain versions.

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "${REPO_ROOT}"

DOTNET_INSTALL_DIR="${DOTNET_ROOT:-$HOME/.dotnet}"
FLUTTER_VERSION="3.47.6"
FLUTTER_INSTALL_DIR="${FLUTTER_HOME:-$HOME/flutter}"

echo "==> [1/4] Ensuring .NET SDK from global.json in ${DOTNET_INSTALL_DIR}"
if ! command -v dotnet >/dev/null 2>&1 || ! dotnet --version 2>/dev/null | grep -q '^11\.'; then
  curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
  chmod +x /tmp/dotnet-install.sh
  /tmp/dotnet-install.sh --jsonfile "${REPO_ROOT}/global.json" --install-dir "${DOTNET_INSTALL_DIR}" --no-path
  rm -f /tmp/dotnet-install.sh
fi

export DOTNET_ROOT="${DOTNET_INSTALL_DIR}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
export PATH="${DOTNET_ROOT}:${DOTNET_ROOT}/tools:${PATH}"

echo "==> [2/4] Ensuring Flutter ${FLUTTER_VERSION} in ${FLUTTER_INSTALL_DIR}"
if ! command -v flutter >/dev/null 2>&1 || ! flutter --version 2>/dev/null | grep -q "Flutter ${FLUTTER_VERSION}"; then
  if [ ! -d "${FLUTTER_INSTALL_DIR}/.git" ]; then
    git clone --depth 1 --branch "${FLUTTER_VERSION}" https://github.com/flutter/flutter.git "${FLUTTER_INSTALL_DIR}"
  else
    git -C "${FLUTTER_INSTALL_DIR}" fetch --depth 1 origin tag "${FLUTTER_VERSION}"
    git -C "${FLUTTER_INSTALL_DIR}" checkout --force "${FLUTTER_VERSION}"
  fi
fi

export FLUTTER_HOME="${FLUTTER_INSTALL_DIR}"
export PATH="${FLUTTER_HOME}/bin:${FLUTTER_HOME}/bin/cache/dart-sdk/bin:${PATH}"

# Persist environment for subsequent shell invocations in the sandbox.
BASHRC_MARKER="# intochat-loop-sandbox-env"
if [ -f "$HOME/.bashrc" ] && ! grep -q "${BASHRC_MARKER}" "$HOME/.bashrc"; then
  cat >> "$HOME/.bashrc" <<EOF
${BASHRC_MARKER}
export DOTNET_ROOT="${DOTNET_ROOT}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
export FLUTTER_HOME="${FLUTTER_HOME}"
export PATH="${DOTNET_ROOT}:${DOTNET_ROOT}/tools:${FLUTTER_HOME}/bin:${FLUTTER_HOME}/bin/cache/dart-sdk/bin:\$PATH"
EOF
fi

flutter config --no-analytics >/dev/null 2>&1 || true
flutter precache --web

echo "==> [3/4] Restoring .NET solution and Flutter packages"
dotnet restore IntoChat.slnx -v quiet
(cd "${REPO_ROOT}/ui" && flutter pub get --enforce-lockfile)

echo "==> [4/4] Toolchain ready"
dotnet --version
flutter --version
