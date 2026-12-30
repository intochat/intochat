#!/usr/bin/env bash
set -euo pipefail

RID="${1:?Usage: $0 <linux-x64|linux-arm64|osx-arm64|osx-x64> [output_dir]}"
OUT_DIR="${2:-artifacts/runtime-bin/${RID}/postgres}"
PGRUST_VERSION="${PGRUST_VERSION:-0.4-beta}"

if [ -x "${OUT_DIR}/bin/postgres" ] && [ -x "${OUT_DIR}/bin/initdb" ]; then
  echo "pgrust already cached at ${OUT_DIR}"
  exit 0
fi

case "${RID}" in
  linux-x64)   TARBALL="pgrust-${PGRUST_VERSION}-linux-x86_64.tar.gz" ;;
  linux-arm64) TARBALL="pgrust-${PGRUST_VERSION}-linux-aarch64.tar.gz" ;;
  osx-arm64)   TARBALL="pgrust-${PGRUST_VERSION}-macos-arm64.tar.gz" ;;
  osx-x64)     TARBALL="pgrust-${PGRUST_VERSION}-macos-x86_64.tar.gz" ;;
  *) echo "Unsupported RID for pgrust: ${RID}" >&2; exit 2 ;;
esac

BASE_URL="https://pgrust.com/downloads/v${PGRUST_VERSION}"
TMP_DIR="$(mktemp -d "${TMPDIR:-/tmp}/intochat-pgrust.XXXXXXXXXX")"
trap 'rm -rf "${TMP_DIR}"' EXIT

echo "Downloading ${BASE_URL}/${TARBALL}..."
curl -fsSL "${BASE_URL}/${TARBALL}" -o "${TMP_DIR}/${TARBALL}"
curl -fsSL "${BASE_URL}/${TARBALL}.sha256" -o "${TMP_DIR}/${TARBALL}.sha256"

EXPECTED_SHA="$(awk '{print tolower($1)}' "${TMP_DIR}/${TARBALL}.sha256")"
if command -v sha256sum >/dev/null 2>&1; then
  ACTUAL_SHA="$(sha256sum "${TMP_DIR}/${TARBALL}" | awk '{print tolower($1)}')"
else
  ACTUAL_SHA="$(shasum -a 256 "${TMP_DIR}/${TARBALL}" | awk '{print tolower($1)}')"
fi

if [ "${EXPECTED_SHA}" != "${ACTUAL_SHA}" ]; then
  echo "SHA-256 mismatch for ${TARBALL}: expected ${EXPECTED_SHA}, got ${ACTUAL_SHA}" >&2
  exit 1
fi

mkdir -p "${TMP_DIR}/extracted"
tar -xzf "${TMP_DIR}/${TARBALL}" -C "${TMP_DIR}/extracted"

SRC_ROOT="$(find "${TMP_DIR}/extracted" -type f -name postgres -path '*/bin/postgres' -print -quit | xargs -I{} dirname {} | xargs -I{} dirname {})"
if [ -z "${SRC_ROOT}" ]; then
  echo "Could not locate bin/postgres inside ${TARBALL}" >&2
  exit 1
fi

rm -rf "${OUT_DIR}"
mkdir -p "${OUT_DIR}"
cp -a "${SRC_ROOT}/." "${OUT_DIR}/"
chmod 755 "${OUT_DIR}/bin/postgres" "${OUT_DIR}/bin/initdb" || true
echo "Staged pgrust ${PGRUST_VERSION} (${RID}) into ${OUT_DIR}"
