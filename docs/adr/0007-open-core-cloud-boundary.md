# ADR-0007: Open-Core Boundary & GitHub Packages SDK Distribution

- **Status:** Accepted
- **Date:** 2026-12-29
- **Horizon:** v1.0 & v2.0

## Context
IntoChat needs a clean boundary between its MIT open-source OS/framework (`intochat/intochat`) and its proprietary managed cloud control plane (`intochat/cloud`), while allowing `intochat/cloud` and external builders to consume `DigitalBrain*` and `IntoChat.Sdk.*` cleanly.

## Decision
- Keep `intochat/intochat` **public (MIT)** and `intochat/cloud` **private (proprietary)**.
- Publish `DigitalBrain*` and `IntoChat` / `IntoChat.Sdk.*` NuGet packages via **GitHub Packages** (`https://nuget.pkg.github.com/intochat/index.json`) and GitHub Releases (`.github/workflows/_release-packages.yaml`), without publishing to public NuGet.org for now.
- `intochat/cloud` consumes ONLY the Published Language (`DigitalBrain*`, `IntoChat`, `IntoChat.Sdk.*`) as versioned NuGet packages with zero source references to `os/` or `software/`.

## Rejected Alternatives
- **Monorepo mixing private Cloud control plane with public OS:** Rejected to preserve clean MIT open-source licensing.
- **Source `ProjectReference` from `cloud` into `../intochat`:** Rejected because it breaks independent Cloud CI/CD and leaks internal OS types.

## Consequences & Ratchet
- **Positive:** Clean Open-Core monetization boundary and versioned SDK contracts.
- **Ratchet:** `ContractBoundaryFacts` & cross-repo `intochat/cloud` unit test gate.
