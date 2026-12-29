# IntoChat Design System (`DESIGN.md`)

Canonical V8 visual design language for **IntoChat OS**, synced directly from [IntoChat.figcraft](IntoChat.figcraft) into `ui/lib/theme/figcraft_tokens.g.dart` and `sdk/IntoChat.Sdk.UI/Theme/DesignTokens.g.cs`.

> **Separation of Concerns:**
> - **`design/DESIGN.md` (this file):** Visual language — tokens, color modes, V8 typography, density, layout, motion, `Ic*` control anatomy, and UI copy voice.
> - **[design/EXPORT.md](EXPORT.md):** Mechanical FigCraft → Flutter & `.NET` export runbook.
> - **[docs/specs/product-spec.md](../docs/specs/product-spec.md):** Product behavior, windowing, messaging modes, and feature specs.

---

## 1. Core Principles

1. **Function First, Calm Precision:** IntoChat is a daily work OS. Every control communicates what it does before it is clicked — zero decorative clutter, zero uninvited popups.
2. **Warm Paper & Warm Ink:** Warm tactile paper (`#FBFAF7`) and warm ink (`#17140F`) form the flagship default surfaces; dark mode is warm brown-black, never harsh neon or flat grey-on-grey.
3. **High Contrast, Firm Edges:** Visible borders (`borderHairline`, `borderInput`, `borderStrong`), firm secondary buttons, and clear focused window elevation.
4. **One Action Accent & Icon-Backed Status:** Accent color signals action or selection. Status tokens (`done`, `working`, `error`, `needsYou`) are **always** paired with an explicit icon — never a color-only dot.
5. **Keyboard-First & Reduced-Motion Safe:** Every surface, sidebar, CommandPalette, and inline card is 100% reachable and operable via keyboard. All animations route through `UiMotion.effectiveDuration(context, duration)`.
6. **Neuron-First UI Law:** Every UI surface is driven by a C# `Screen<TState>` rendered through `NeuronWindowScreen` → `IcViewHost` → `Ic*` Flutter controls (`ui/lib/controls/` + `sdk/IntoChat.Sdk.UI/`), mapped via [figcraft.connect.json](figcraft.connect.json).

---

## 2. Canonical FigCraft Variable Collections (4 Collections)

All visual tokens come exclusively from the 4 canonical collections exported from `design/IntoChat.figcraft` (verified by `DesignTokenParityFacts` and `dart run tool/generate_wire.dart --verify`):

1. **`IcFoundation`:** Base spacing scale, radii, border widths, and elevation primitives.
2. **`IcDensity`:** 3 density modes — `Compact`, `Comfortable`, `Spacious`.
3. **`IcSemantic`:** 12 curated Light/Dark semantic modes across 7 presets (zero `#000000` placeholders):
   - `WarmPaperLight`, `WarmInkDark` *(flagship defaults)*
   - `NordicSlateLight`, `NordicSlateDark`
   - `ForestMossLight`, `ForestMossDark`
   - `TerracottaLight`, `TerracottaDark`
   - `AmethystLight`, `AmethystDark`
   - `MonochromeLight`, `MonochromeDark`
4. **`IcTypography`:** Type scale and line-height tokens across `Compact` and `Comfortable` typography modes.

---

## 3. V8 Typography (4 Font Voices)

| Voice | Font Family | Usage |
| :--- | :--- | :--- |
| **Editorial** | `Newsreader` | Long-form reading, documents, editorial headings |
| **Display** | `Plus Jakarta Sans` | App headers, section titles, hero metrics |
| **UI Body** | `Inter` | Primary interface labels, chat messages, forms, tables |
| **Code / KeyCap** | `JetBrains Mono` | Code blocks, terminal output, keycaps, tabular numbers |

All numeric readouts (timers, token counts, tables, progress) use **tabular figures**.

---

## 4. UI Voice & Copy Guidelines

- **Plain Human Language on Primary Surfaces:** Use everyday product words (*Chat*, *Console*, *Knowledge Packs*, *Memory*, *Marketplace*, *Settings*, *Secret Vault*, *Notes & Recorder*). Hide internal runtime plumbing (`neuron://`, `Orleans`, `EROFS`, `ComposedViewSpec`) outside developer diagnostics.
- **Actionable Error & Empty States:** Every error message states three things concisely:
  1. *What happened* (plain cause),
  2. *What did not change* (reassure data safety),
  3. *The single next action* (one clear button).
- **Pre-Filled, Never Interrogate:** Inline cards (`Approval`, `Change Preview`, `Choice`, `Draft`) pre-fill values so the user edits in place and confirms rather than filling blank forms.
- **Sovereign & Calm:** Respect local-first custody without nagging users with cloud upsells once configured.
