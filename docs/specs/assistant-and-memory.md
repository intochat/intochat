# Assistant, Memory & Voice Specification

- **Status:** Active
- **Owner / Area:** `area:software`
- **Related:** [product-spec.md](product-spec.md) · [digitalbrain-spec.md](digitalbrain-spec.md) · [software-sdk-standard.md](software-sdk-standard.md)

---

## 1. Bounded Contexts

The built-in **Assistant** (default user-facing persona: `Ino`, user-customizable) is composed across four independent `ISoftware` packages:
- **`software/intochat/assistant`** — Turn engine, model catalog (`ModelRole`), `ResonanceContextProvider`, `SystemOneFastPathChatClient`, and specialist definitions.
- **`software/intochat/chat`** — Headless chat workspace (`IChatWorkspace`), single-writer `Conversation` grains (`IConversation`), and unified `IThreadDirectory`.
- **`software/intochat/memory`** — Autobiographical memory (`IBrainMemory`), `MemoryScope` lattice, and hybrid vector/graph recall.
- **`software/intochat/calls`** — LiveKit rooms, full-duplex voice mode, and speaker-attributed Assistant authority.

---

## 2. Turn Lifecycle

1. User posts a message through `IConversation.PostUserMessage` or `IConversation.Say`.
2. `/` commands and compute budgets are evaluated first.
3. `Conversation` appends the user entry, emits `UserMessagePosted`, and routes the turn to the Assistant turn engine.
4. The turn engine opens a single-hop turn slice (`IConversation.BeginTurnSlice`), preloads autobiographical memory in one hop (`IBrainMemory.AssembleTurnPack`), and runs `ResonanceContextProvider` + `SystemOneFastPathChatClient`:
   - **System-1 Fast Path:** If a promoted rule fires with high confidence, `SystemOneFastPathChatClient` executes directly over `NeuronSurface` at `0` LLM tokens.
   - **System-2 Assisted Turn:** Otherwise invokes the configured `ModelRole` client with focused tools and `<= 3` woken Zettel-Knots, writing durable compaction checkpoints per conversation when long threads cross threshold.
5. An immutable `GiTurnReceipt` is attached to the turn, `TurnSettled` triggers background memory consolidation and precedent reinforcement, and `ConversationChanged` updates the UI.

---

## 3. Tools, Contexts & Confinement

- **Typed Tools:** Every contract method on the Assistant's granted contracts is exposed as a typed `ContractTool` bound through `NeuronSurface` (identical to `/mcp` and gRPC). `TieredToolContextProvider` keeps Tier-0 core tools compact and widens on demand via `tools_search` / `neurons_search`.
- **Per-Turn Contexts (`IAgentContext`):** `user.profile`, `conversation.summary`, `conversation.inference`, `security.posture` (owner-only Stop/Resume Assistant interrupt), `ui.focus`, `ui.state`, `working.memory`, `session.journal`, and `memory.recall`. Only the brain's owner or platform may raise or clear `security.posture` interrupts.
- **Specialists, Squads & Shared Rooms:** Custom specialists and squad members share the universal baseline and differ only by persona, handle, and memory scope. In cross-brain shared threads (`ThreadTrustPosture.CrossBrainShared`), `SharedRoomAgentPolicy.Confine` strips the Assistant strictly to room-safe tools with zero access to the host's private Memory or Vault.

---

## 4. Autobiographical Memory (`IBrainMemory`) & 3-Rung Recall

| `MemoryScope` | Reads | Isolation Rule |
| :--- | :--- | :--- |
| `Brain` | Own brain scope | Never reads down into agent/squad/app scopes |
| `Agent(appId)` | Own agent overlay + `Brain` | Isolated per specialist |
| `Squad(conversationId)` | Own squad room + `Brain` | Isolated per squad |
| `App(appId)` | Own app scope only | Never reads siblings or `Brain` |

- **3-Rung Deep Recall:** `Search` (hybrid vector + FTS + `RelateDB` with owner-trust floor and 14-day recency half-life) → `Expand` (`{scope}#{id}` linked entities) → `ReadTranscript` (exact turn entries from `FastCDC` CAS).

---

## 5. Voice (`ModelRole.Hear`, `Speak`, `Talk`)

- **Dictation (`POST /ai/transcriptions`):** Routes to `ModelRole.Hear` (local `FoundryLocal` Whisper or cloud).
- **Read-Aloud (`POST /ai/speech`):** Routes to `ModelRole.Speak` (local `SherpaOnnx` Kokoro / Supertonic or cloud).
- **Full-Duplex Voice Mode (`GET /ai/talk`):** Supports cloud realtime speech-to-speech (`ModelRole.Talk`) and 100% offline cascaded voice (`Silero VAD` → `Hear` → Assistant turn → `Speak`) with `< 150 ms` barge-in cancellation (`IConversation.Stop`).
