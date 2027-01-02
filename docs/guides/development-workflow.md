# Autonomous Agent Development Workflow (Antigravity + Stitch Loop)

This guide defines the canonical end-to-end engineering workflow for **human contributors**, **Antigravity (local IDE agent)**, and **Google Stitch Loop (24/7 cloud agent)**.

---

## 1. Single Universal Entry Point: GitHub Issues

Every new idea, bug, or refactor enters through **GitHub Issues** in `intochat/intochat` (or `intochat/cloud` for proprietary Cloud work) using `.github/ISSUE_TEMPLATE/`:

```mermaid
flowchart LR
    A["New Idea / Bug"] --> B["GitHub Issue Form<br/>(Epic / Feature / Bug / Task)"]
    B --> C["Triage & Grill<br/>(Antigravity + Passenger/Dart MCP)"]
    C --> D["Active Milestone -> Epic -> Sub-Issues<br/>+ Native 'blocked by' Graph"]
    D --> E{"Unblocked Leaf Task<br/>+ label 'agent-ready'"}
    E -->|agent:antigravity| F["Antigravity (Local Windows)<br/>Passenger MCP · Dart MCP · FigCraft MCP"]
    E -->|agent:loop| G["Stitch Loop (Cloud Linux)<br/>Security · Latency · A11y · Small Fixes"]
    F --> H["PR -> CI + Arch Ratchets -> Human Review & Merge"]
    G --> H
    H --> I["Closes Sub-Issue -> Auto-Unblocks Dependent Issues"]
```

### Native GitHub Graph Rules
1. **Milestones:** Only active milestones stay open (`M11: GoLive Developer Preview`, `M12: AfterGoLive & Cloud Pro`, `M13: v2.0 Sovereign Ecosystem Foundations`). Autonomous agents pull work strictly from the current active milestone.
2. **Hierarchy (Sub-Issues):** Break every Epic into native GitHub Sub-Issues (`Milestone → Epic → Feature → Task/Bug`) rather than Markdown checkboxes.
3. **Sequencing (`blocked by`):** Link prerequisites with native GitHub Issue Dependencies. Agents only claim leaf tasks where `state == open`, `blocked_by == 0`, and `agent-ready` is applied.
4. **Label Taxonomy:**
   - **Lifecycle:** `triage`, `needs-grill`, `agent-ready`, `blocked`
   - **Executor:** `agent:antigravity`, `agent:loop`, `human-only`
   - **Area:** `area:framework`, `area:sdk`, `area:os`, `area:software`, `area:ui`, `area:design`, `area:cloud`, `area:docs`

---

## 2. Dual-Agent Division of Labor

| Capability | Antigravity (`agent:antigravity`) | Stitch Loop (`agent:loop`) |
| :--- | :--- | :--- |
| **Environment** | Local Windows workstation | Headless Linux cloud sandbox (Jules) |
| **IDE / Semantic Tools** | Passenger IDE MCP, Dart MCP, Live Widget Inspector, Aspire | GitHub repo clone, Linux CLI (`dotnet`, `flutter`, Playwright) |
| **FigCraft Design System** | Live `figcraft` MCP (`/mcp/figcraft` on the running kernel) editing `design/IntoChat.figcraft` + exporting tokens | Reads committed design contract (`design/DESIGN.md`, `docs/specs/product-spec.md`, `design/figcraft.connect.json`, `sdk/IntoChat.Sdk.UI/Theme/figcraft_variables.json`) |
| **Best-Fit Work** | Multi-software refactors, Orleans/DigitalBrain changes, Windows desktop UI & screenshot parity, live FigCraft token exports, Cloud cross-repo parity | Security (CodeMender), Latency, Accessibility, Linux-testable bugs, test coverage, docs hygiene, small self-contained `agent:loop` tasks |

### Stitch Loop Linux Sandbox Bootstrap
Run `bash eng/loop/setup-sandbox.sh` (mirroring [.devcontainer/Dockerfile](../../.devcontainer/Dockerfile)) in Stitch Loop's environment setup to install:
- **.NET 11 SDK** (`11.0.100`, pinned in `global.json`)
- **Flutter `3.47.6`** (`flutter precache --web`)

See [Google Stitch Loop Playbook](stitch-loop-playbook.md) for the complete Built-In Loop, Custom Loop, and Stitch Loop Skills configuration.

---

## 3. Design-to-Code Sync (`design/`)

1. Edit `design/IntoChat.figcraft` (Git LFS tracked) via local `figcraft` MCP.
2. Export `IcFoundation`, `IcDensity`, `IcSemantic`, `IcTypography` into `ui/lib/theme/figcraft_tokens.g.dart` and `sdk/IntoChat.Sdk.UI/Theme/figcraft_variables.json`.
3. Run `dart run tool/sync_tokens.dart` and `dart run tool/generate_wire.dart --verify` inside `ui/`.
4. See [design/EXPORT.md](../../design/EXPORT.md) for the complete command reference.

---

## 4. Open-Core Boundary & GitHub Packages SDK Publishing

- **`intochat/intochat` (Public, MIT):** Publishes `DigitalBrain*` and `IntoChat` / `IntoChat.Sdk.*` NuGet packages exclusively to **GitHub Packages** (`https://nuget.pkg.github.com/intochat/index.json`) and attaches `.nupkg` artifacts to GitHub Releases via `.github/workflows/_release-packages.yaml`.
- **`intochat/cloud` (Private, Proprietary):** Consumes `DigitalBrain*`, `IntoChat`, and `IntoChat.Sdk.*` strictly as versioned NuGet packages (Published Language) with zero source references to `os/` or `software/`.
