---
name: apple-design
description: Apple minimalism & editorial clarity design rubric sourced from VoltAgent/awesome-design-md (apple/DESIGN.md), reconciled with IntoChat OS WarmPaper/WarmInk FigCraft V8 tokens for grilling and redesigning IntoChat screens across macOS, Windows, Linux, and Web.
---

# Apple Minimalism & Clarity Grill (`apple-design`)

> **Reference Spec:** Read [DESIGN.md](DESIGN.md) (sourced from `VoltAgent/awesome-design-md` `design-md/apple/DESIGN.md`) alongside IntoChat's canonical [design/DESIGN.md](../../../design/DESIGN.md) and [design/EXPORT.md](../../../design/EXPORT.md).

## 1. Reconciling Apple Minimalism with IntoChat OS

IntoChat's canonical visual system (`WarmPaperLight` / `WarmInkDark`, `IcFoundation`, `IcDensity`, `IcSemantic`, `IcTypography`, and Neuron-First `Screen<TState>` -> `IcViewHost` -> `Ic*` controls) stays the **sole token authority**. Do **not** replace WarmPaper with Apple's marketing `#0066cc` or hardcode raw hex/pixels. Instead, apply Apple's structural discipline inside IntoChat's V8 token system:

1. **One Action Accent, Zero Rainbow Noise:** Reserve `accentPrimary` (`IcSemantic.accentPrimary`) for primary actions, active selections, and focus rings. Strip decorative multi-colored status badges, unrequested metadata pills, and static vanity badges (`Editorial · WarmPaper`, `Ask Ino`, `Assistant Ready`, `Checks: N`).
2. **Surface Alternation Over Box-in-Box Chrome:** Let `canvas`, `rail` (`surfaceSunk`), `surface` (`surfaceCard`), and 1px hairlines (`borderHairline`) separate regions cleanly. Ban nested bordered cards inside bordered panels, duplicate modal frames, and double titlebars.
3. **Zero Decorative Shadows or Gradients:** Reserve `elevation.md` strictly for floating popovers, Command Center, Call Dock, and media lightboxes — never on standard settings rows, task cards, or list tiles.
4. **Crisp Typographic Hierarchy & Breathing Room:** Follow the clean ladder (`display` / `title` / `subtitle` / `body` / `caption`) with negative display tracking, 14px–15px comfortable UI body, tabular numbers for every metric/timer/table, and generous padding (`16px`–`24px`). Eliminate sub-12px micro-labels.
5. **Ruthless Plain-English Copy (Cut the Bloat):**
   - Maximum **1 concise sentence (<= 12 words)** per page subtitle or setting description. If the control label is self-explanatory, omit the description completely.
   - **Never leak internal plumbing** into user-facing UI: ban `IModelFabric`, `Orleans`, `Ring-0`, `PIN-Vault`, `HardDenyList`, `FastCDC`, `UI v5`, `56-node`, `ModelContextProtocol.Core`, `GrainVaultTokenCache`, `pgvector 256-D MRL`, `WDA_EXCLUDEFROMCAPTURE`, `OpenMLS Epoch`, `demoted sqlite/sqlite`, `System-1`, `µ-credits`, hardcoded LAN IPs (`192.168.50.38`), and Windows paths (`C:\, D:\, E:\`).
6. **Honest Controls Only:** Every visible button, toggle, tab, search bar, and dropdown must be wired end-to-end to real domain state. Never ship fake/simulated progress, no-op `Save`/`Export`/`Connect` buttons, or Enter-only secret fields without explicit Save actions.
7. **Unified Cross-Platform Craft (macOS · Windows · Linux · Web):**
   - Single unified titlebar posture (no stacked OS chrome + internal header bar).
   - Shortcut hints (`⌘K` vs `Ctrl+K`) match the **client** platform, never the server `OperatingSystem.IsMacOS()`.
   - Every pane degrades cleanly down to its `MinWidth` without horizontal overflow, clipped popovers, or hardcoded column counts.

## 2. Mandatory Redesign Grill Checklist (Before Writing Code)

For any screen or `Ic*` control you redesign, verify all 7 questions:

1. **Purpose & Focus:** What is the **one** primary action on this screen? Can secondary controls move into a popover, drawer, or inspector?
2. **Chrome Audit:** Are there nested borders, duplicate headers, redundant search/filter toolbars, or non-interactive badges we can delete?
3. **Copy Cut:** Can every heading, subtitle, button, and empty state be cut by 40%+ while becoming clearer to a non-engineer?
4. **Control Honesty:** Is every button/tab/toggle backed by a real grain/service call, with real loading, empty, and error states?
5. **macOS & Cross-Platform Parity:** Does it look equally native and clean at `MinWidth`, `1080×720`, and `1440×900` on macOS, Windows, Linux, and Web?
6. **Keyboard & Accessibility:** Are all actions reachable via Tab/Arrow/Enter/Esc, with real font fallbacks (CJK/Cyrillic/emoji) and `UiMotion` reduced-motion support?
7. **FigCraft & Parity Verification:** Did we verify against `design/IntoChat.figcraft` (when online), `dart run tool/generate_wire.dart --verify`, `flutter analyze`, `flutter test`, and `dotnet build IntoChat.slnx -c Release`?
