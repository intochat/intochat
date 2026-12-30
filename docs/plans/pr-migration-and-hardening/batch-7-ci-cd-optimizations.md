# Batch 7 — CI/CD Optimizations, Bottleneck Elimination & Dead Trash Cleanup

> **Execution Placement:** Execute **AFTER Batch 5 and BEFORE Batch 6** (`Batch 1 -> 2 -> 3 -> 4 -> 5 -> Batch 7 -> Batch 6`) so that our PR CI run and the `v0.47.0` release immediately benefit from fixed `ghcr.io` container publishing, parallel `aot-kernel`, colocated `test-software` coverage, fast Windows Flutter caching, and parallel `gh release upload`.
>
> **Approved Stage 7 Decisions:**
> 1. **Execution Order:** Run Batch 7 before Batch 6 so `release.yaml` for `v0.47.0` runs 100% green across containers, packages, and desktop clients.
> 2. **Software `Specs/` CI Coverage:** Add a parallel `test-software` job (`IntoChatOSOnlyTier=Software`, +0s critical path) to `.github/workflows/_ci-dotnet.yaml`.
> 3. **Dead Trash & CodeQL Cleanup:** Drop `ruby` from `codeql.yaml`, remove unused PR `packages` upload, delete dead `run-mesh-vms` / `sovereign-os-nightly` / duplicate `nightly-e2e` `changes` job, keep `compression-level: 0` on already-compressed release bundles, and parallelize `gh release upload` (`xargs -P 4`).

---

## 1. Measured Baselines vs Projected Gains

| Pipeline / Job | Measured Baseline (`CI 52638583562`, PR runs, `REL 52643926274` `v0.46.1`) | Projected Post-Optimization | Delta |
|---|---|---|---|
| **CI Critical Path** (`build` 4m 50s -> `aot-kernel` 10m 45s) | **15m 35s** (PRs: **20–21m**) | **~7–9m** (`aot-kernel` at `t=0`, no DWARF) | **-6 to -8 min** |
| **CI `package-dry-run`** (5x sequential Aspire dry-runs) | **3m 29s** (`177s` step) | **~1m** (5x parallel) | **-2.5 min** |
| **CI Software `Specs/` coverage** | **0 tests** (skipped via `-p:IntoChatOSProductionOnly=true`) | **100% specs** (parallel `test-software` at `t=0`) | **+0s critical path** |
| **Release `release-containers`** (`image-os`, `sandbox`, `devbox`) | **0/3 FAILED** on `v0.45.1`, `v0.46.0`, `v0.46.1` | **3/3 GREEN** (`ghcr.io` default fallback) | **Fixes broken releases** |
| **Release `package-win-x64`** (`Post Run setup-toolchain` = **462s**) | **26m 59s** | **~19–20m** (skip 50k-file Flutter SDK zip on Windows) | **-6 to -7 min** |
| **Release `publish-desktop-assets`** (sequential `gh release upload` = **375s**) | **7m 57s** | **~2.5–3m** (`xargs -P 4` parallel uploads) | **-4 to -5 min** |

---

## 2. File-by-File Implementation Spec (14 Files — Strictly LF Line Endings on `.yaml`/`.yml`)

### 2.1 `.github/workflows/_release-containers.yaml` — Fix Broken `acrintochattest` Fallback
- In `Resolve container registry`, remove the hardcoded `acr_name="acrintochattest"` fallback.
- When neither `AZURE_CONTAINER_REGISTRY` nor `AZURE_ACR_NAME` is configured, default to `server="ghcr.io/${GITHUB_REPOSITORY_OWNER}"` (already authenticated via `docker/login-action@v4` right above).
- Keep `azure/login@v3` and `az acr login` gated on `steps.registry.outputs.acr_name != '' && env.AZURE_CLIENT_ID != ''`.

```yaml
      - name: Resolve container registry
        id: registry
        env:
          AZURE_ACR_NAME: ${{ vars.AZURE_ACR_NAME }}
          AZURE_CONTAINER_REGISTRY: ${{ vars.AZURE_CONTAINER_REGISTRY }}
        run: |
          acr_name="${AZURE_ACR_NAME}"
          server="${AZURE_CONTAINER_REGISTRY}"
          if [ -z "${server}" ] && [ -n "${acr_name}" ]; then
            server="${acr_name}.azurecr.io"
          fi
          if [ -z "${server}" ]; then
            server="ghcr.io/${GITHUB_REPOSITORY_OWNER}"
          fi
          echo "server=${server}" >> "$GITHUB_OUTPUT"
          echo "acr_name=${acr_name}" >> "$GITHUB_OUTPUT"
```

### 2.2 `.github/workflows/artcraft-images.yaml` — Remove Hardcoded `acrintochattest` Fallback
- Gate `azure/login@v3` and `az acr login` on `env.AZURE_CLIENT_ID != '' && env.ACR_NAME != ''` (no `|| 'acrintochattest'` fallback).
- Only add `-t "${ACR_IMAGE}:${TAG}" -t "${ACR_IMAGE}:latest"` and push to ACR when `AZURE_CLIENT_ID` and `AZURE_CONTAINER_REGISTRY` (or `AZURE_ACR_NAME`) are non-empty.

### 2.3 `.github/workflows/release.yaml` — Guard Tagless `workflow_dispatch`
- On `deploy-cloud` (`trigger-cloud-release`), add `if: needs.gate.outputs.tag != ''` so tagless `workflow_dispatch` dry-runs never call `gh release create ""`.

### 2.4 `.github/workflows/_release-clients.yaml` — Fix Linux Runner Match & Parallelize Uploads
- Line 26 (`package-desktop` `runs-on`): replace `matrix.os == 'ubuntu-latest'` with `startsWith(matrix.os, 'ubuntu-')` so `ubuntu-24.04` matches self-hosted runners when enabled.
- Keep `compression-level: 0` on already-compressed release bundles (`.exe`, `.zip`, `.nupkg`, `.tar.gz`, `.AppImage`, `.dmg`).
- In `publish-desktop`, parallelize `gh release upload` with `xargs -P 4`:
  ```yaml
      - name: Upload desktop release assets and Velopack feeds
        if: steps.prepare.outputs.has_assets == 'true'
        shell: bash
        env:
          GH_TOKEN: ${{ github.token }}
          RELEASE_TAG: ${{ inputs.tag }}
        run: |
          set -euo pipefail
          xargs -a release-assets.list -P 4 -I{} \
            gh release upload "$RELEASE_TAG" "{}" --repo "$GITHUB_REPOSITORY" --clobber
  ```

### 2.5 `.github/actions/setup-toolchain/action.yaml` — Eliminate 462s Windows Flutter SDK Cache Post-Run
- Add input `flutter-cache` (`default: 'auto'`).
- On `subosito/flutter-action@v2`, set:
  ```yaml
        cache: ${{ inputs.flutter-cache == 'true' || (inputs.flutter-cache == 'auto' && runner.os != 'Windows') }}
  ```

### 2.6 `.github/workflows/_ci-dotnet.yaml` — Parallel `aot-kernel`, New `test-software`, Parallel `package-dry-run`, Postgres 18 & Dead Trash Removal
1. **`aot-kernel`:**
   - Remove `needs: [build]` so it starts at `t=0` in parallel with `build`.
   - Pass `-p:DebugType=none -p:DebugSymbols=false` to skip DWARF generation during ILC/lld while preserving 100% of `IL2xxx`/`IL3xxx` checks and ELF binary verification.
   - Remove the redundant `actions/download-artifact@v8` and duplicate `BootFacts.TheKernelIsReadyUnderTheBudget` run (already covered by `e2e-os`). Keep `test -x artifacts/publish/IntoChat.Kernel/release_linux-x64/IntoChat.Kernel && ls -lh ...`.
2. **`test-software` (New Parallel Job at `t=0`):**
   ```yaml
  test-software:
    name: test-software
    runs-on: ${{ fromJSON((inputs.self-hosted || vars.INTOCHAT_SELF_HOSTED_CI == 'true') && '["self-hosted", "Linux", "X64", "big"]' || '"ubuntu-latest"') }}
    timeout-minutes: 15
    steps:
      - uses: actions/checkout@v7
      - uses: ./.github/actions/setup-toolchain
      - name: Test (Software Specs Tier — MTP)
        run: |
          dotnet test --solution IntoChat.slnx -c Release \
            -p:DebugType=none -p:IntoChatOSNightly=false -p:IntoChatOSOnlyTier=Software
   ```
3. **`package-dry-run`:** Run all 5 platforms (`win-x64`, `linux-x64`, `osx-arm64`, `android`, `ios`) concurrently in background subshells, collecting PIDs and exiting non-zero if any platform fails.
4. **Postgres 18 Alignment:** Update `services.postgres.image` from `postgres:16-alpine` to `postgres:18-alpine` in both `test-integration-os` and `e2e-os`. Pass `free-disk: 'true'` only on `e2e-os`.
5. **Cargo Cache:** Cache `~/.cargo/registry` and `~/.cargo/git` alongside `native/intochat_net/target`.
6. **Remove Dead `packages` Artifact Upload:** In `build`, keep `dotnet pack` verification only when `inputs.packaging == 'true'` or `refs/heads/master`, and remove the unconsumed `actions/upload-artifact@v7` (`name: packages`).

### 2.7 `.github/workflows/_ci-flutter.yaml` — Cargo Registry Cache
- Add `~/.cargo/registry` and `~/.cargo/git` to the `Cache native intochat_net Rust build` paths.

### 2.8 `.github/workflows/ci.yaml` — Tighten & Complete Path Filters
- **`flutter`:** Add `sdk/IntoChat.Sdk.UI/Node.cs`, `sdk/IntoChat.Sdk.UI/Theme/**`, `os/IntoChat.OS/Bus/Edge/neurons.proto`, `.github/workflows/_ci-flutter.yaml`.
- **`packaging`:** Add `.github/workflows/_release-*.yaml`, `tools/IntoChat.Release/**`.
- **`sovereign_os`:** Tighten to `ui/drm/**`, `ui/halium/**`, `eng/os-image/initramfs/**`, `.github/workflows/{ci,_ci-sovereign-os}.yaml`.

### 2.9 `.github/workflows/_ci-sovereign-os.yaml` — Remove Dead Input
- Delete unused `run-mesh-vms` input.

### 2.10 `.github/workflows/nightly-e2e.yaml` — Remove Duplicate `changes` & Dead `sovereign-os-nightly`
- Delete the redundant `changes` job (already filtered by `on.pull_request.paths`).
- Remove `needs: [changes]` and the `needs.changes.outputs.browser` condition from `item-350-browser-e2e`.
- Delete the dead `sovereign-os-nightly` job.

### 2.11 `.github/workflows/codeql.yaml` & `.github/codeql/codeql-config.yaml`
- In `codeql.yaml`, remove `ruby` from `matrix.language` (`[actions, c-cpp, csharp, javascript-typescript]`).
- In `codeql-config.yaml`, replace the legacy pre-layer `wwwroot/widgetbook` ignore path under `src/` with `- os/IntoChat.Kernel/wwwroot/widgetbook`.

### 2.12 `.github/actions/run-mtp-tests/action.yaml` & `.github/actions/release-gate/action.yaml`
- In `run-mtp-tests/action.yaml`, add `free-disk` input (`default: 'false'`) and guard `uses: ./.github/actions/free-disk` with `if: inputs.free-disk == 'true'`.
- In `release-gate/action.yaml`, rename step `"Resolve version from tag and verify CI check-run"` -> `"Resolve version and commit from release tag"`.

---

## 3. Verification Gate

1. Ensure every modified `.yaml`/`.yml` file uses strictly **LF** line endings.
2. Run `actionlint` (or verify syntax via `pwsh` / WSL2 `actionlint`) with **0 errors**.
3. Run `pwsh -NoProfile -File eng/verify-gates.ps1 -Phase 0 -SkipBuilds` (0 failures).
4. Run `dotnet test --solution IntoChat.slnx -c Release -p:IntoChatOSNightly=false -p:IntoChatOSOnlyTier=Software` locally to prove the new `test-software` CI job passes.
5. Commit cleanly on `feat/pgrust-default-and-dynamic-ports` before starting Batch 6.
