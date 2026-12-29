# Market, Persona & Founding Routing Validation

- **Related:** [VISION.md](../../VISION.md) · [docs/specs/product-spec.md](../specs/product-spec.md)

---

## 1. Persona Beachhead & Pricing Validation

Simulated Founder Board (`3 × FUND IF`, avg `7.3/10`), 20-buyer consumer panel (`seed=42`), and Van Westendorp pricing study (`$5.10` Too Cheap / `$14.97` Indifference / `$29.96` Expensive) validated **`$0` Local / BYOK** + **`$20/mo` (`$19/mo` annual) IntoChat Cloud Pro**:

| Persona | Panel Buy Rate | Primary Use Cases & Hero Tools | Adoption Requirements |
| :--- | :---: | :--- | :--- |
| **Software Engineer / Technical Builder** | **71% (#1 Beachhead)** | 4+ hour autonomous coding (**Assistant**), `Passenger IDE` MCP, `DevBox` worktrees, local 14B coding under hard guards | Zero-markup BYO `Claude CLI` / `Codex` / `Antigravity` / `Gemini CLI` / `OpenRouter`; strict `IToolExecutionGate` safety |
| **Knowledge Worker / Privacy Consultant** | **67% (#2 Beachhead)** | `Notes & Recorder` (`> 20s` auto-saves to Memory), `GridCraft` / `WordCraft` / `DeckCraft` / `PdfCraft`, offline recall | Explicit per-call recording opt-in; zero Docker/Office setup |
| **Power Multi-Monitor Multitasker** | **67%** | Side-by-side native Chat + studios across monitors (`Alt+Tab` / `Cmd+Tab` / OS Snap) | Native OS windows (`HostOsShellMode`), low idle RAM, zero `⌘Space` hijack |
| **Creative & Media Builder** | **25% (until craft proven)** | `FigCraft`, `PhotoCraft`, `FilmCraft`, `VectorCraft`, `SolidCraft`, `Sculta` | Progressive disclosure (5 Hero Tools), full-bleed native canvas windows |

---

## 2. Founding Empirical Origin: *Jeff vs. Van* Routing & Verbatim Grounding

IntoChat's memory and decision architecture grew out of an empirical macOS meeting assistant indexing **869 meetings / 805 recordings / 13,500 structured items** across **8 semantic types** (`State`, `Fact`, `Commitment`, `Decision`, `HowTo`, `Idea`, `Preference`, `Question`) and **912 Zettelkasten cards**:

1. **Verbatim Quote Gate:** No exact timestamped quote → no stored item; plans are never recorded as facts.
2. **Memory ≠ Distilled Knowledge ≠ Action Routing:** Comparing LLM-only routing (*Jeff*) against fast vector/graph routing (*Van*) proved that episodic records, distilled principles, and sub-millisecond action routing must be separate layers.
3. **Non-Destructive Switching:** Tool/vendor switches inhibit deprecated branches (`-1.0f`) in 1 turn while preserving audit history.
