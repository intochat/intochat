# Ino and memory

Ino is the agent that does work for you. It is the headless Chat workspace, `ChatWorkspaceNeuron` (`chat.workspace/default`) in `src/Modules/Workspace/Chat`. The agent itself, its contexts and its memory come from the AI module in `src/Modules/AI`.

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
4. `AgentTurnEngineNeuron` atomically slices the post-summary history and opens the run in one hop via `IConversation.BeginTurnSlice`, tracks turn execution on `IWork` (`ai.work/main`), loads attachment bytes only for post-summary entries, preloads autobiographical memory in one hop via `IBrainMemory.AssembleTurnPack` (`BrainMemoryNeuron`), queries executable expertise and Tier-0 System-1 reflexes in one hop via `IResonanceField.PrepareTurn` (`ResonanceFieldNeuron`), and executes the turn through `AgentTurnLoop` and `InoAgentRuntime` (`ChatClientAgent`, `TieredToolContextProvider`, `TurnCompactionFactory`, and `CompactionProvider`). When long threads cross the compaction threshold, `TurnCompactionFactory` writes durable `Summarized` checkpoints directly into `ConversationNeuron` via `IConversation.AppendCompactionCheckpoint` so summaries stay strictly per-conversation. Skills and workflows invoke bounded, idempotent agent steps on Plane 1 via `IAgentAsk.AskAgent` (`AgentAskNeuron`, `AgentAskRequest`). Calendar and Plaud `.sqlite` archives are imported in the background over `IAttachments`, `ISqliteImporters`, `IPersonalMemory`, and `IWork`.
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

Ino, a custom specialist and a squad member are the same kind of agent. `UniversalAgentCapabilities` gives every owner-trusted agent the baseline in `AppAgentContractPolicy` (memory, working memory, the session journal, files, tasks, web, repositories, the code graph and MCP connections) and installed components' operations. Agents differ only by persona, memory scope and preferred contracts. Only Ino also acts on your settings and your paired PC.

A specialist's `AllowedContracts` are preferences inside the baseline: they keep their tools in the turn when `AgentToolSet` narrows the set, and a contract outside the baseline is refused. A specialist gets its own copies of the per-turn contexts under `context/bots/{appId}/context/{name}`.

In a cross-brain shared thread, `SharedRoomAgentPolicy.Confine` strips any seated agent to room-safe contracts with no contexts, memory scope or preferences, whatever its baseline.

## Autobiographical Memory vs. Executable Expertise

IntoChat cleanly separates **Autobiographical Archive** (`IBrainMemory`) from **Executable Expertise** (`IResonanceField`):

- **`IBrainMemory` (`BrainMemoryNeuron`, `ai.brain-memory/main`)** stores *who & what happened*: owner preferences, biographical facts, and daily conversation episodes (`daily-{conversationId}-{yyyy-MM-dd}`). Raw sub-stores (`IMemory`, `IPersonalMemory`, `IWorkingMemory`) stay encapsulated behind `IBrainMemory` on universal agent tool surfaces.
- **`IResonanceField` (`ResonanceFieldNeuron`, `ai.resonance/main`)** stores *how to think & act*: constitutional architecture (`IntoChatSelfModelConstitution`), STE-100 Zettel-Knots (`Observe` / `Inhibit` `-1.0f`), `< 5s` two-speed project X-Ray (`StartProjectXRay` + `IWork` deep background distillation), single-tool precedents, verified `< 1 ms` System-1 `RuleExpression` reflexes, and portable `ExperienceBundle` expertise (`ExportExperienceExpertise` / `ImportExperienceExpertise`).

`MemoryScopes` names four scopes (`MemoryScopeKind`) inside `IBrainMemory`:

| Scope | Key | Reads |
| --- | --- | --- |
| Brain system | `memory` | itself |
| Agent overlay | `memory/bots/{appId}` | itself and `memory` |
| Squad shared | `memory/squads/{conversationId}` | itself and `memory` |
| App memory | `memory/apps/{appId}` | itself |

No scope reads a sibling, and `memory` never reads down. Each scope has its own knowledge store under the same key, and the brain-system scope uses the baseline store keyed `memory`. A grant on a scope's `ai.memory` neuron also admits that scope's own store (`GrantRules`), but only for the store calls the memory makes on the caller's behalf: the reads and additive writes that arrive from inside the cluster with the memory itself as the hop, so a caller granted the memory recalls its graph. A direct call to the store, a call relayed by any other neuron or scope, and deleting from the store still need a grant on the store itself. An agent with a memory scope has its `IMemory` tools keyed to that scope, so the model never picks the key.

A scope keeps four kinds of things, with no external database:

- **Episodes**: short summaries of something that happened, in the scope's own state.
- **Notes**: preferences, conventions and corrections, each with a scope such as `owner`, `global` or `repo:<name>`, in the scope's own state with their trust.
- **Facts**: durable facts about you or the brain, as nodes of the scope's knowledge store (`KnowledgeStoreNeuron`).
- **Edges**: links between entities, as relations between entity nodes of the same store.

The knowledge store is the one home of facts and entity links: `MemoryNeuron` writes them there and nowhere else, and `Read` returns them from there. Facts and episodes are content-addressed by SHA-256, so the same item written twice is one item.

A scope stored before the store owned its facts and links kept them in its own state as well. When it activates, those are copied into its store once, adding only what the store does not hold yet (`IKnowledgeStore.AddMissingAsync`), and are left in place; nothing is dropped.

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
