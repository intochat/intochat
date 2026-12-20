#!/usr/bin/env bash
# Builds the Ring-0 Sovereign IntoChat OS binaries for bare-metal Linux packaging:
#   1. Native AOT IntoChat.OS.Kernel (PID 1) + IntoChat.OS.Sandbox
#   2. C++20 intochat_early_init (initramfs /init) + intochat_drm_shell (Direct DRM/KMS/GBM/EGL)
#   3. Optional Linux 6.12 LTS kernel + nvidia-open signed modules + allowlisted linux-firmware
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
ARCH="${1:-x86_64}"
RID="linux-x64"
if [[ "${ARCH}" == "arm64" || "${ARCH}" == "aarch64" ]]; then
  ARCH="arm64"
  RID="linux-arm64"
fi

OUT_STAGE="${REPO_ROOT}/artifacts/os-image/${ARCH}"
mkdir -p "${OUT_STAGE}"

echo "=== [1/4] Building C++20 Early-Boot Initramfs (/init) ==="
cmake -S "${REPO_ROOT}/eng/os-image/initramfs" -B /tmp/intochat_early_init_build -G Ninja -DCMAKE_BUILD_TYPE=Release
cmake --build /tmp/intochat_early_init_build
ctest --test-dir /tmp/intochat_early_init_build --output-on-failure
cp /tmp/intochat_early_init_build/intochat_early_init "${OUT_STAGE}/intochat_early_init"

echo "=== [2/4] Building C++20 Direct DRM/GBM/EGL Shell ==="
cmake -S "${REPO_ROOT}/ui/drm" -B /tmp/intochat_drm_build -G Ninja -DCMAKE_BUILD_TYPE=Release
cmake --build /tmp/intochat_drm_build
ctest --test-dir /tmp/intochat_drm_build --output-on-failure
cp /tmp/intochat_drm_build/intochat_drm_shell "${OUT_STAGE}/intochat_drm_shell"

echo "=== [3/4] Publishing Native AOT IntoChat.OS.Kernel & IntoChat.OS.Sandbox (${RID}) ==="
dotnet publish "${REPO_ROOT}/src/IntoChat.OS.Kernel/IntoChat.OS.Kernel.csproj" \
  -c Release -r "${RID}" -p:IntoChatOSAot=true -p:CodeGraphRefresh=false \
  -o "${REPO_ROOT}/artifacts/publish/IntoChat.OS.Kernel/release_${RID}"
dotnet publish "${REPO_ROOT}/src/IntoChat.OS.Sandbox/IntoChat.OS.Sandbox.csproj" \
  -c Release -r "${RID}" -p:CodeGraphRefresh=false \
  -o "${REPO_ROOT}/artifacts/publish/IntoChat.OS.Sandbox/release_${RID}"

if [[ "${BUILD_LINUX_KERNEL:-0}" == "1" ]]; then
  echo "=== [4/4] Building Hardened Linux 6.12.23 LTS Kernel (${ARCH}) ==="
  KVER="6.12.23"
  KWORK="/tmp/intochat-linux-${KVER}"
  mkdir -p "${KWORK}"
  if [[ ! -f "${KWORK}/linux-${KVER}.tar.xz" ]]; then
    curl -fsSL "https://cdn.kernel.org/pub/linux/kernel/v6.x/linux-${KVER}.tar.xz" -o "${KWORK}/linux-${KVER}.tar.xz"
  fi
  echo "843fc46ed9ac76eb60c4fb065bdab437a0b608ed0ba9e07f6a7d3be9662bc7d2  ${KWORK}/linux-${KVER}.tar.xz" | sha256sum -c -
  tar -xf "${KWORK}/linux-${KVER}.tar.xz" -C "${KWORK}"
  cp "${REPO_ROOT}/eng/os-image/kernel/linux-6.12-sovereign.x86_64.config" "${KWORK}/linux-${KVER}/.config"
  make -C "${KWORK}/linux-${KVER}" olddefconfig
  make -C "${KWORK}/linux-${KVER}" -j"$(nproc)" bzImage modules
  cp "${KWORK}/linux-${KVER}/arch/x86/boot/bzImage" "${OUT_STAGE}/vmlinuz"
fi

echo "=== Sovereign OS Ring-0 & Native AOT artifacts staged in ${OUT_STAGE} ==="
