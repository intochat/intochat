# Contributing to IntoChat

Welcome to **IntoChat**. Before opening an issue or pull request, read:

- **[VISION.md](VISION.md)** — Product thesis, 4 orthogonal invariants, v1.0 rollout, and v2.0 sovereign roadmap
- **[AGENTS.md](AGENTS.md)** — Universal architectural invariants, C#/AOT/Flutter hygiene laws, and verification gates
- **[docs/guides/development-workflow.md](docs/guides/development-workflow.md)** — GitHub Milestones, Epics, Sub-issues, and Antigravity + Stitch Loop workflow
- **[docs/specs/product-spec.md](docs/specs/product-spec.md)** & **[docs/adr/README.md](docs/adr/README.md)** — Normative product/SDK specs and settled Architecture Decision Records
- **[design/DESIGN.md](design/DESIGN.md)** & **[design/EXPORT.md](design/EXPORT.md)** — Canonical V8 `WarmPaper` design system and FigCraft export runbook

---

## Repository Topology (`IntoChat.slnx`)

| Layer | Path | Purpose |
| :--- | :--- | :--- |
| **1. Framework** | `framework/src/` | Frozen, product-agnostic `DigitalBrain` cognitive runtime (`11` files, `307` LOC) + `Engine` + `Runtime.Orleans` + `Testing` |
| **2. SDK** | `sdk/` | Public `ISoftware` SDK (`IntoChat`, `IntoChat.Sdk.*`, `IntoChat.Generators`, `IntoChat.Testing`, `IntoChat.Client`) |
| **3. OS & Sandbox** | `os/` | Native-AOT Ring-0 supervisor (`IntoChat.OS`), composition root (`IntoChat.Kernel`), and out-of-process `.pe` runner (`IntoChat.Sandbox`) |
| **4. Software** | `software/<owner>/<name>/` | Independent owner-namespaced `ISoftware` packages + pure `*.Contracts` + colocated `Specs/` |
| **5. Tools, UI & Design** | `tools/`, `ui/`, `design/`, `tests/` | Aspire projector & release packager, Flutter renderer, canonical FigCraft design system (Git LFS), and architecture/integration/E2E suites |

---

## Submitting Ideas, Bugs & Pull Requests

1. **Open a GitHub Issue first** using the structured forms in `.github/ISSUE_TEMPLATE/` (`Epic`, `Feature`, `Bug`, or `Task`).
2. **Keep PRs focused and linked:** Reference `Closes #<issue-number>` in your PR description using `.github/PULL_REQUEST_TEMPLATE.md`.
3. **Follow the architectural invariants in [AGENTS.md](AGENTS.md):**
   - `TreatWarningsAsErrors=true`, no `global::`, inject `TimeProvider`, no `.ConfigureAwait(false)` inside grains/neurons, zero `IL2xxx`/`IL3xxx` suppressions.
   - CRLF for `.cs`/`.csproj`/`.props`/`.slnx`/`.json`; LF for `.dart`/`.yaml`/`.yml`/`.sh`/`Dockerfile*`.
   - `design/IntoChat.figcraft` is tracked via **Git LFS** (`git lfs install`).

---

## Local Build & Verification

Requires the **.NET 11 SDK** pinned in [global.json](global.json) (and Flutter 3.47+ when touching `ui/`). Register pre-commit hooks once per clone with [Lefthook](https://github.com/evilmartians/lefthook):

```powershell
lefthook install
# Run pre-commit checks manually:
lefthook run pre-commit
```

```powershell
# 1. Static hygiene & full C# formatting gates (matches CI dotnet-lint)
pwsh eng/verify-gates.ps1 -Phase 0 -SkipBuilds
dotnet restore IntoChat.slnx -v quiet -p:RestoreUseStaticGraphEvaluation=true
dotnet format IntoChat.slnx --verify-no-changes --no-restore --verbosity minimal

# 2. Fast inner loop: build only the project you changed
dotnet build <path/to/Project.csproj> -c Release

# 3. Architecture ratchets (mandatory for structural, contract, or dependency changes)
dotnet test --project tests/IntoChat.Architecture.Tests.Unit/IntoChat.Architecture.Tests.Unit.csproj -c Release

# 4. Full Release build
dotnet build IntoChat.slnx -c Release

# 5. Flutter format, analyzer, wire & design token parity (when touching ui/, design/, or sdk/IntoChat.Sdk.UI/)
Set-Location ui
dart format --output=none --set-exit-if-changed lib test
dart analyze --fatal-infos
dart run tool/generate_wire.dart --verify
flutter test --no-pub --exclude-tags golden --concurrency=4
```

---

## Consuming `DigitalBrain` & `IntoChat.Sdk.*` via GitHub Packages

Published `DigitalBrain*` and `IntoChat` / `IntoChat.Sdk.*` NuGet packages are hosted on **GitHub Packages**:

```text
https://nuget.pkg.github.com/intochat/index.json
```

Configure a GitHub token with `read:packages` in your `nuget.config` (or `GITHUB_TOKEN` in GitHub Actions) to restore packages cleanly.
