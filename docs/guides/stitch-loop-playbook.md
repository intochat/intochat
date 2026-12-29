# Google Stitch Loop Playbook (`intochat/intochat`)

This playbook is the canonical configuration reference for **Google Stitch Loop** (`https://stitch.google.com/loop/intochat/intochat/loops`) and **Stitch Loop Skills** (`https://stitch.google.com/loop/intochat/intochat/skills`).

> **Related Docs:** [AGENTS.md](../../AGENTS.md) · [Autonomous Development Workflow](development-workflow.md) · [intochat-loop Skill](../../.agents/skills/intochat-loop/SKILL.md)

---

## 1. Environment & Sources Setup

Configure these once in the Stitch Loop repository settings for `intochat/intochat`:

- **Bootstrap command:**
  ```bash
  bash eng/loop/setup-sandbox.sh
  ```
  Installs the pinned `.NET 11` SDK (`global.json`), Flutter `3.47.6` (`--web`), restores `IntoChat.slnx`, and runs `flutter pub get --enforce-lockfile`.
- **Connected Sources:** GitHub Issues, Pull Requests, GitHub Actions, and CodeQL / Dependabot alerts.
- **Branch Policy:** All Loop runs open PRs against `master` (never direct push).

---

## 2. Built-In Loops (3)

Enable all three built-in Loops with these guardrails in their custom instructions:

| Built-In Loop | Target Scope | Guardrails |
| :--- | :--- | :--- |
| **Cybersecurity (CodeMender)** | `os/IntoChat.Kernel/**`, `os/IntoChat.Sandbox/**`, `software/**`, `sdk/**`, `.github/workflows/**` | Follow `.agents/skills/intochat-loop/SKILL.md`. Never touch `framework/src/DigitalBrain/**` or break `sdk/IntoChat.Sdk.Cloud/**` wire contracts. Run `IntoChat.Architecture.Tests.Unit` + affected `*.Tests.Unit`. |
| **Accessibility** | `ui/lib/**` | Add `Semantics`, `tooltip`, focus traversal, keyboard shortcuts, and contrast fixes using `figcraft_tokens.g.dart`. Respect the Neuron-First UI Law (never invent parallel hardcoded feature screens). Run `(cd ui && dart run tool/generate_wire.dart --verify && flutter analyze && flutter test)`. |
| **Latency** | `os/IntoChat.Kernel/**`, `os/IntoChat.Sandbox/**`, `software/**`, `ui/lib/**` | Focus on hot-path allocations, redundant awaits, and serialization overhead without violating Native AOT (`IL2xxx`/`IL3xxx` forbidden) or `.ConfigureAwait(false)` bans in grains/neurons. Include before/after evidence. |

---

## 3. Custom Loops (4)

Copy-paste each prompt directly into **Stitch Loop → New Custom Loop**:

### Custom Loop 1: `M11 Agent-Ready Backlog`
- **Schedule:** Daily (or on-demand)
- **Prompt:**
  > Read `AGENTS.md` and `.agents/skills/intochat-loop/SKILL.md`. Find the highest-priority open GitHub issue in the active Milestone (`M11`) that has labels `agent-ready` AND `agent:loop` and zero open `blocked by` dependencies. Implement the smallest complete fix (`<= 300` net LOC), delete any superseded code, run all relevant verification gates (`dotnet build IntoChat.slnx -c Release`, `IntoChat.Architecture.Tests.Unit`, affected `*.Tests.Unit`, and `flutter analyze`/`flutter test` if touching `ui/`), and open a PR with `Closes #<id>` and verbatim verification output. If no unblocked `agent:loop` issue exists, exit without opening a PR.

### Custom Loop 2: `Code Hygiene & Warning Burn-Down`
- **Schedule:** Twice weekly
- **Prompt:**
  > Read `AGENTS.md` and `.agents/skills/intochat-loop/SKILL.md`. Pick one `<NoWarn>` entry or `#pragma warning disable` in `sdk/` or `os/` (excluding `framework/src/DigitalBrain/**` and `sdk/IntoChat.Sdk.Cloud/**`), fix the underlying analyzer warnings cleanly without introducing reflection or `IL2xxx`/`IL3xxx` suppressions, remove the `<NoWarn>`/`#pragma`, and verify with `dotnet build IntoChat.slnx -c Release` and `IntoChat.Architecture.Tests.Unit`. Keep the PR `<= 300` net LOC.

### Custom Loop 3: `Test Coverage & Native AOT Guard`
- **Schedule:** Twice weekly
- **Prompt:**
  > Read `AGENTS.md` and `.agents/skills/intochat-loop/SKILL.md`. Identify one `software/<owner>/<name>/` package missing unit tests or Reqnroll specs (for example `intochat/engineering`, `flutter/flutter`, `livekit/livekit`, `ollama/ollama`, or `searxng/searxng`), or a critical untested edge case in an existing `*.Tests.Unit` project. Add focused, deterministic `sealed` xUnit v3 tests (injecting `TimeProvider`, never `DateTime.UtcNow`). Verify with `dotnet test --project <test.csproj> -c Release` and `IntoChat.Architecture.Tests.Unit`.

### Custom Loop 4: `Docs, OpenAPI & Design Token Parity`
- **Schedule:** Weekly
- **Prompt:**
  > Read `AGENTS.md` and `.agents/skills/intochat-loop/SKILL.md`. Verify documentation hygiene, relative Markdown links across `docs/` and `README.md`, workflow path accuracy in `.github/workflows/`, and Flutter wire/token parity (`cd ui && dart run tool/generate_wire.dart --verify`). Never edit `design/IntoChat.figcraft` (binary LFS) or create loose files at the root of `docs/` (only `docs/README.md` is allowed). Run `IntoChat.Architecture.Tests.Unit` (`DocHygieneFacts`) before opening a PR.

---

## 4. Stitch Loop Skills (`stitch.google.com/loop/intochat/intochat/skills`)

Register the repo-tracked skill [`.agents/skills/intochat-loop/SKILL.md`](../../.agents/skills/intochat-loop/SKILL.md) in the Stitch Loop Skills tab (either by linking the repository skill path or pasting its contents). Attach `intochat-loop` to **all 3 Built-In Loops** and **all 4 Custom Loops** so every cloud run inherits the same architectural invariants, off-limits boundaries, and verification commands.

---

## 5. PR & Suggestion Review Checklist

Before merging any Stitch Loop PR:
1. **Scope & Boundary:** Diff is `<= 300` net LOC and does not touch `framework/src/DigitalBrain/**`, `design/IntoChat.figcraft`, or `sdk/IntoChat.Sdk.Cloud/**` wire contracts.
2. **Architecture Ratchets:** `IntoChat.Architecture.Tests.Unit` passes `100%` (including `DocHygieneFacts`).
3. **AOT & Orleans Hygiene:** Zero `global::`, zero `DateTime.UtcNow`, zero `.ConfigureAwait(false)` in grains/neurons, zero `IL2xxx`/`IL3xxx` suppressions.
4. **Line Endings:** LF on `.yaml`/`.yml`/`.sh`/`.dart`; CRLF on `.cs`/`.csproj`/`.md`.
5. **Zero-Trash:** No dead shims, unused helpers, or parallel Flutter screens introduced.
