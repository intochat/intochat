# Ino and memory

Ino is the agent that does work for you. It is the headless Chat workspace, `ChatWorkspaceNeuron` (`chat.workspace/default`) in `src/IntoChat.OS.Core/Contexts/Workspace/Chat`. The agent itself, its contexts and its memory come from the AI module in `src/Modules/AI`.

## The app and the conversation

**Chat** on the dock is driven by `ChatWorkspaceNeuron` (`IChatWorkspace`) and Flutter's native chat surface. Its sidebar shows **Friends & Rooms** with an **Add a friend** button (Settings > Team); a guest brain is asked to save itself first, since friends need a durable brain. It does not call a model and stores no copy of the transcript. Each conversation is a `ConversationNeuron`, addressed through the `IConversation` contract under `conversations/{id}`, with `IThreadDirectory` (`ThreadDirectoryNeuron`) tracking the list of threads and the active conversation.

`ChatAssistantDefinition` builds the `AgentDefinition` that the workspace seats on the conversation (`IConversation.Seat`). It holds three things:

- **Instructions.** The persona, with your display name filled in from settings.
- **Contracts.** The neuron contracts the model may act on, for example `IData`, `IFocus`, `IBrainMemory`, `IResonanceField`, `IScreenDirectory`, `IInstalledApps`, `IApp`, `IWork`, `ITasks` and `ICodeGraph`.
- **Contexts.** The context neurons the agent reads at the start of every turn.

Models are catalogued as `ModelCard` entries in `KnownModels` and routed by `ModelRole` (`Chat`, `Think`, `Fast`, `Hear`, `Speak`, `Talk`, `Embed`, `Image`) through `IModelCatalog` (`List`, `Pick`, `SetRole`, `Roles`, `Availability`), `IModelRoleClients` (`ModelRoleClients`, `DeviceFailoverChatClient`), and `ILLM` (`LlmNeuron`). Choosing a model in the chat thread header's model menu switches that conversation; pinning it or choosing a role in Settings → AI updates the person's role override read by `ModelCatalog.Decide` ahead of the deployment `RoleMap` defaults.

## A turn

1. You send a message through `IConversation.PostUserMessage` or `IConversation.Say`.
2. A message that starts with `/` is handled as a command. If the compute budget is exceeded, the turn stops there.
3. `ConversationNeuron` appends the person's `Said` entry and publishes `UserMessagePosted`, routing the turn via `DirectConversationTurnRouter` (`IConversationTurnRouter`) or a mounted C# Cortex router (`ino-router.cs`) to `AgentTurnEngineNeuron` (`IAgentTurnEngine`).
4. `AgentTurnEngineNeuron` atomically slices the post-summary history and opens the run in one hop via `IConversation.BeginTurnSlice`, tracks turn execution on `IWork` (`ai.work/main`), loads attachment bytes only for post-summary entries, preloads autobiographical memory in one hop via `IBrainMemory.AssembleTurnPack` (`BrainMemoryNeuron`), and executes the turn through `AgentTurnLoop` and `InoAgentRuntime` (`ChatClientAgent`, `ResonanceContextProvider`, `SystemOneFastPathChatClient`, `TieredToolContextProvider`, `TurnCompactionFactory`, and `CompactionProvider`). Inside `ResonanceContextProvider` (`Microsoft.Agents.AI.AIContextProvider`), `ProvideAIContextAsync` runs 0-token `IEntityPerception`, `< 1 ms` `IDecisionGate.EvaluateAsync` Venn head routing, optional `IDocumentationEntity` preflight, and `IResonanceField.PrepareTurn` (`ResonanceFieldNeuron`); `SystemOneFastPathChatClient` short-circuits Tier-0 System-1 reflexes over `NeuronSurface` with zero LLM tokens; and `InvokedCoreAsync` records settled System-2 episodes via `IResonanceField.RecordEpisode` and emits an immutable `GiTurnReceipt`, which `AgentTurnEngineNeuron` attaches via `IConversation.AttachGiReceipt` and `ICodebaseSession.AttachGiReceipt`. When long threads cross the compaction threshold, `TurnCompactionFactory` writes durable `Summarized` checkpoints directly into `ConversationNeuron` via `IConversation.AppendCompactionCheckpoint` so summaries stay strictly per-conversation. Skills and workflows invoke bounded, idempotent agent steps on Plane 1 via `IAgentAsk.AskAgent` (`AgentAskNeuron`, `AgentAskRequest`). Calendar and Plaud `.sqlite` archives are imported in the background over `IAttachments`, `ISqliteImporters`, `IPersonalMemory`, and `IWork`.
5. `ConversationNeuron` publishes `ConversationChanged`, and the shell draws the updated `ConversationView`.

Stopping an active run calls `IConversation.Stop` (`AgentTurnEngineNeuron.CancelTurnAsync`) while preserving partial text; retrying a failed or cancelled bubble calls `IConversation.Regenerate`.

## Tools

Each method on a contract in the agent definition is exposed directly as a typed tool (`ContractTool`, generated from `ToolSchema`) taking named JSON arguments; `AgentToolSet` and `TieredToolContextProvider` pin language-agnostic Tier 0 core tools alongside external MCP `ToolSourceTools`, open-app `OperationTool` actions, and meta discovery/invocation (`neurons_search`, `neurons_list`, `neurons_context`, `neurons_call`, `tools_search` in `AgentTools`). When the model calls `tools_search` or `neurons_search`, matching allowed tools are widened into the turn for the next step. All calls bind through `NeuronSurface`, the same surface MCP and gRPC use. See [architecture](architecture.md).

The tools come only from the contracts in the agent definition. A context entry never adds a tool.

## Context

A context is a neuron with the `IAgentContext` contract. It holds named text entries. Each entry records who wrote it and with what trust.

Ino lists ten contexts, each under the key `context/` plus a name. Besides `working.memory` and `session.journal`, they are:

| Name | What it holds |
| --- | --- |
| `user.profile` | Who you are: name, language, time zone, date format. Written from your settings. |
| `conversation.summary` | A summary of earlier conversation, written by the agent when the transcript is shortened. |
| `conversation.inference` | What has been inferred about the conversation, such as your model and temperature settings. |
| `apps.capabilities` | What the apps in the brain can do. |
| `security.posture` | The brain's security posture. An interrupt entry stops Ino from starting flows; tagged cancel-flows, it also cancels Ino's running flows. Only the brain's owner or the platform may raise, overwrite or clear it; anyone else, including a person who shares a room with you, is refused. **Stop Ino** in Settings, Danger zone, writes it and **Resume Ino** clears it; flows a cancel-flows stop cancelled stay cancelled. |
| `ui.focus`, `ui.state` | What you are looking at. `IFocus` writes the focus when Ino points you at something. |
| `memory.recall` | What memory recalled for this turn. |

Before each turn the agent reads every listed context. A context that is missing or fails is skipped; the turn still runs. Untagged entries reach the model as knowledge.

An entry tagged as an interrupt stops the turn before it starts, but only when the brain's owner or the platform wrote it. In every context, a person who does not own the brain (someone who shares a room with you, or your own account from another brain) is refused when they raise, overwrite or clear one. An interrupt written by an app or by the model is stored and not acted on; in `security.posture` it is refused.

## Specialists and squads

Ino, a custom specialist and a squad member are the same kind of agent. `UniversalAgentCapabilities` gives every owner-trusted agent the one universal baseline (memory, working memory, the session journal, files, tasks, web, repositories, the code graph and MCP connections) and installed components' operations. Agents differ only by persona, handle and memory scope. Only Ino also acts on your settings and your paired PC.

The universal baseline is not manifest state: a specialist no longer declares contract preferences, and tools rank without manifest hints. A specialist's tool sources come from every declared and bound slot on its app plus any explicit `AppAgent.ToolSources` keys, validated same-brain fail-closed. A specialist gets its own copies of the per-turn contexts under `context/bots/{appId}/context/{name}`.

In a cross-brain shared thread, `SharedRoomAgentPolicy.Confine` strips any seated agent to room-safe contracts with no contexts or memory scope, whatever its baseline.

## Autobiographical Memory vs. Executable Expertise

IntoChat cleanly separates **Autobiographical Archive** (`IBrainMemory`) from **Executable Expertise** (`IResonanceField`):

- **`IBrainMemory` (`BrainMemoryNeuron`, `ai.brain-memory/main`)** stores *who & what happened*: owner preferences, biographical facts, and daily conversation episodes (`daily-{conversationId}-{yyyy-MM-dd}`). Raw sub-stores (`IMemory`, `IPersonalMemory`, `IWorkingMemory`) stay encapsulated behind `IBrainMemory` on universal agent tool surfaces.
- **`IResonanceField` (`ResonanceFieldNeuron`, `ai.resonance/main`)** stores *how to think & act*: constitutional architecture (`IntoChatSelfModelConstitution`), STE-100 Zettel-Knots (`Observe` / `Inhibit` `-1.0f`), `< 5s` two-speed project X-Ray (`StartProjectXRay` + `IWork` deep background distillation), single-tool precedents, verified `< 1 ms` System-1 `RuleExpression` reflexes, and portable `SkillBundle` expertise (`ShippedSkillCatalog`, `ISkillPackager`, `ISkillMastery`, and `ExportExperienceExpertise` / `ImportExperienceExpertise`). Closed-loop `+1.0` / `-1.0` `DecisionOutcome` feedback flows through `IDecisionGate.RecordOutcomeWithReceiptAsync` (`DecisionGateNeuron`, triggering automatic Venn head recompilation) and `IResonanceField` across `CodebaseSessionScreen`, `TrainingGymNeuron`, and `TrainingGymTools` (`record_turn_outcome`, `record_decision_feedback`).

`MemoryScope` is a closed union value object — `Brain`, `Agent(appId)`, `Squad(conversationId)` or `App(appId)` — stored as data on each memory entry, never as a grain key. One `MemoryNeuron` (`ai.memory/memory`) holds every scope of a brain in its `MemoryAggregate`; a caller that still addresses an old per-scope key (`memory/bots/{appId}`, `memory/squads/{conversationId}`, `memory/apps/{appId}`) resolves the same class at that key, which holds no state and forwards through `IMemoryScoped` to the baseline neuron.

| Scope | Key | Reads |
| --- | --- | --- |
| Brain | `memory` | itself |
| Agent overlay | `memory/bots/{appId}` | itself and `memory` |
| Squad shared | `memory/squads/{conversationId}` | itself and `memory` |
| App memory | `memory/apps/{appId}` | itself |

No scope reads a sibling, and `memory` never reads down. An agent with a memory scope has its `IMemory` tools keyed to that scope, so the model never picks the key. `MemoryNeuron` owns no mirror writes: the Personal Archive (`IPersonalMemory`) and the RelateDB graph are separate bounded contexts, and `BrainMemoryNeuron` merges their recall results explicitly on the read side and issues each write once to the owning context.

A scope keeps four kinds of things, with no external database:

- **Episodes**: short summaries of something that happened, tagged with the scope's owner.
- **Notes**: preferences, conventions and corrections, each with a method scope such as `owner`, `global` or `repo:<name>`, with their trust.
- **Facts**: durable facts about you or the brain, content-addressed by SHA-256, so the same item written twice is one item.
- **Edges**: links between entities, as relations between entity nodes of the same scope.

Per-scope state stored before the scopes became data (a `MemoryState` record under an old per-scope key) is dual-read into the aggregate on first use of that scope and left in place as the rollback copy; nothing is dropped.

**Writing.** Ino records facts, preferences, and rules through `IBrainMemory.RememberFactOrRule` (`IMemory.RememberPreference` / `IMemory.RememberFact`). A note written through a model's tool call has `Agent` trust. A note you write directly has `Owner` trust, and `PromoteNote` raises a note to `Owner` trust.

**After a turn.** An owner-trusted conversation publishes `TurnSettled` once the reply is committed. `MemoryConsolidationNeuron` records the autobiographical turn via `IBrainMemory.RecordSettledTurn`, while `ResonanceFieldNeuron` reacts to `TurnSettled` under single-writer Orleans grain ownership to reinforce single-tool precedents (`tool:<name>`) in `Graph B` and run background Sleep consolidation when pending delta edges cross threshold.

**Recall before a turn.** `AgentTurnEngineNeuron` calls `IBrainMemory.AssembleTurnPack` in a single hop, combining standing `Owner` rules, `IWorkingMemory` user profile notes, batched RelateDB graph context (`EpisodeMemoryPipeline`), and hybrid episodic hits. If recall fails, the turn runs without it.

**Recall during a turn** has three rungs:

1. `Search` returns short snippets, ranked as above and then by authority (owner-confirmed first) and recency (half weight every 14 days, down to a floor), across the scopes the memory may read.
2. `Expand` opens one hit by its ref (`{scope}#{id}`) with the items linked to it. A ref outside the reader's scopes is refused.
3. `ReadTranscript` returns the exact entries of one turn of an owner-trusted conversation. An agent overlay reads only threads its agent is seated in, a squad scope only its own room, and an app scope none.

**System-1 fast path.** With `SystemOneOptions.FastPath` on, the conversation asks the `tools` Venn neuron before planning. A precedent at or above `FastPathConfidence` names the tool the turn is offered first, with a hint to call it when it fits. It never runs a tool itself or removes one.

Embeddings come from a local Ollama endpoint when one answers in time. Otherwise `HybridMemoryEmbedder` computes a deterministic local embedding, so recall works with no model service.

## Voice

Ino hears, speaks and holds live voice conversations through Microsoft.Extensions.AI's speech and realtime interfaces (`ISpeechToTextClient`, `ITextToSpeechClient` and `IRealtimeClient`), routed by `ModelRole.Hear`, `ModelRole.Speak` and `ModelRole.Talk` via `IModelCatalog` and `VoiceClients`:

- **Dictation (`POST /ai/transcriptions`).** Uploads audio (including OGG/Opus converted through `IAudioConverter`) to the picked `ModelRole.Hear` model — locally through `FoundryLocalRuntime` (`KnownModels.WhisperLargeV3Turbo`) or in the cloud through OpenAI Audio (`KnownModels.Gpt4oTranscribe`).
- **Read-aloud (`POST /ai/speech`).** Synthesizes a reply through `SpeechEndpoint` and the picked `ModelRole.Speak` model — locally through `SherpaOnnxRuntime` (`KnownModels.Kokoro82M`, 24 kHz PCM wrapped as WAV) or in the cloud through OpenAI TTS (`KnownModels.Gpt4oMiniTts`).
- **Voice mode (`GET /ai/talk?conversation={id}`).** Opens a full-duplex WebSocket handled by `TalkEndpoint` carrying 16 kHz PCM16 LE mono input, 24 kHz PCM16 LE mono output and `TalkJson` control frames (`TalkEvent`). On the device, an unbound `ModelRole.Talk` runs `CascadedTalkWebSocketBridge` and `CascadedBrainResponder` (Silero `IVoiceActivityDetector` → Hear → `ConversationChatClient` over `IConversation.Say` and `TextDelta` → `SentenceChunker` → Speak) with barge-in that cancels the active conversation run via `IConversation.Stop`. When `ModelRole.Talk` is bound to a cloud card (`KnownModels.GptRealtime`), `VoiceClients` opens an `OpenAIRealtimeClient` with input transcription enabled, preloaded instructions and `AgentTools` from `VoiceContextAssembler`, and `TalkEndpoint` records each completed exchange once via `IConversation.Voiced` (`EntryIds.Heard` and `EntryIds.Spoken`) plus one consolidated call record on hang-up.

 Voice availability is checked via `IModelCatalog.Availability` for the voice roles (`ModelRole.Hear`, `ModelRole.Speak`, and `ModelRole.Talk`).
