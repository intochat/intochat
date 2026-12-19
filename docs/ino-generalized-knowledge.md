# `@Ino` Generalized Knowledge & Living Codebase Topological Memory ("The Codebase as a Shared Sunset")

## Core Architecture

1. **Core Thesis ("The Codebase as a Shared Sunset")**: Every file (`file:<relPath>` -> `cas:sha256`), public contract (`contract:<alias>`), and symbol (`symbol:<fqn>`) exists once in `Graph B` (`IResonanceField` / `ResonanceFieldNeuron`), while every refactor, Roslyn inspection, build fix, and PR review attaches a distinct `ContextKnot` ray (`Timestamp`, `Modality`, `Anchor`).
2. **Division of Labor (`Graph B` + `Roslyn`)**: `Graph B` provides `< 5 ms`, `0`-token associative orientation (*which files, contracts, and invariants matter and why*), while `IRoslyn` / `IRoslynSolution` verifies exact live syntax, callers, and compiler diagnostics in one surgical call.
3. **Non-Destructive Evolution**: File edits (`sha_old -> sha_new`), deletions, and failed paths attach `-1.0f` inhibitory edges via `IResonanceField.Inhibit` (`KnotInhibition`) so `@Ino` never hallucinates retired abstractions.
4. **Constitutional & Structural Graph**:
   - **Self-Model & Observations**: `IntoChatSelfModelConstitution` (`src/IntoChat.OS.Core/Contexts/AI/Resonance/Domain/IntoChatSelfModelConstitution.cs`) seeds `12` constitutional architecture Zettel-Knots on `BrainMindAggregate` hydration; `IResonanceField.Observe` (`KnotObservation`) and `IResonanceField.Inhibit` (`KnotInhibition`) evolve `Graph B` non-destructively.
   - **Two-Speed `< 5 s` Project X-Ray**: `IResonanceField.StartProjectXRay` runs synchronous 0-token structural skeleton indexing alongside non-blocking `IWork`-tracked deep STE-100 Zettel distillation, paired with reactive C# skills (`ISkill` via `Brain.On<TSignal>()` and `.feature` BDD verification on `TestOS`).
   - **Portable `SkillBundle` Expertise**: Signed `.intochatskill` `SkillBundle` packages (`src/Modules/Workspace/Contracts/Catalog/Marketplace/SkillBundleContracts.cs`) combine compiled Venn decision heads (`CompiledHeadBlobRef` / `SkillWeightBlob`), portable `GiExportedExpertisePack` (`IResonanceField.ExportExperienceExpertise` / `ImportExperienceExpertise`, stripped of private transcripts and local paths), reactive scripts, and `.feature` specs—verified by `ISkillPackager`, `ISkillMastery` (`SkillMasteryNeuron`), `SelfHostingExpertiseAndScreenAccessFacts` (`tests/IntoChat.OS.Tests.Unit/Modules/AI/SelfHostingExpertiseAndScreenAccessFacts.cs`), and `LocalQwenCompoundingIntelligenceFacts` (`tests/IntoChat.OS.Tests.E2E/CognitiveGym/LocalQwenCompoundingIntelligenceFacts.cs`).

## Two-Phase `AIContextProvider` Lifecycle (`ResonanceContextProvider`)

Every Ino turn in `InoAgentRuntime` (`src/IntoChat.OS.Core/Contexts/AI/Agents/InoAgentRuntime.cs`) and `AgentTurnEngineNeuron` (`src/IntoChat.OS.Core/Contexts/AI/Agents/AgentTurnEngineNeuron.cs`) runs on `Microsoft.Agents.AI`'s `ChatClientAgent` with `ResonanceContextProvider` (`src/IntoChat.OS.Core/Contexts/AI/Resonance/Application/ResonanceTurnPipeline.cs`), an official `Microsoft.Agents.AI.AIContextProvider`:

1. **Pre-Turn Context & Routing (`ProvideAIContextAsync`)**:
   - Computes 0-token `IEntityPerception` features (`InspectCodeTaskAsync` -> `code-stack-768` or `InspectImageAsync` -> `image-spectral-64`).
   - Evaluates `< 1 ms` `IDecisionGate.EvaluateAsync` (`DecisionGateNeuron`) across mounted `CompiledDecisionHeadDto` heads (including `intochat/codebase-guardian` domains `csharp.idiom-and-pattern-selector` and `csharp.review-and-antipattern-gate`, plus `swe.architecture-gate` and `photocraft.remove-bg.strategy`).
   - Runs optional `IDocumentationEntity.SearchOfficialDocsAsync` preflight when SDKs or active Venn heads match, hashes turn attachments into CAS seeds, and calls `IResonanceField.PrepareTurn` (`ResonanceFieldNeuron`) to either stage a Tier-0 System-1 reflex or wake `Graph B` Zettels and `[Ref Previews]`.
   - Promotes `PreferredTools` into the active `AIFunction` tool surface and injects `[Venn Decision Gate: ...]`, `[ArchitecturePlanGate: ...]`, and resonant topology instructions into `AIContext`.
2. **Deterministic System-1 Interception (`SystemOneFastPathChatClient`)**:
   - `SystemOneFastPathChatClient` (`DelegatingChatClient` inside `InoAgentRuntime`) checks `ConsumePendingFastPath()` before calling the inner LLM.
   - When a promoted Tier-0 System-1 rule fires, `ResonanceTurnPipeline.TryExecuteReflexCallsCoreAsync` executes `PlannedCalls` directly over `NeuronSurface`, calls `MarkSystemOneExecuted`, and returns the response with `ModelId = gi-system1:{winningRuleId}` and `0` LLM tokens—keeping `ProvideAIContextAsync` and `InvokedCoreAsync` identical across System-1 and System-2 turns.
3. **Post-Turn Episode Recording & Receipt (`InvokedCoreAsync`)**:
   - Extracts tool call traces (`FunctionCallContent` / `FunctionResultContent`) and reply text.
   - If the turn faulted (`context.InvokeException` is non-null), forwards a `-1.0` `DecisionOutcome` to `IDecisionGate.RecordOutcomeWithReceiptAsync`.
   - On System-2 completion, records the settled episode via `IResonanceField.RecordEpisode` and refreshes compiled head metadata via `IDecisionGate.ReadHeadsAsync`.
   - Constructs an immutable `GiTurnReceipt` (`src/Modules/AI/Contracts/Resonance/GiTurnReceipt.cs`), which `AgentTurnEngineNeuron` attaches to both `IConversation.AttachGiReceipt` (`ConversationNeuron`) and `ICodebaseSession.AttachGiReceipt` (`CodebaseSessionNeuron`).

## `GiTurnReceipt` Telemetry & Visible Surfaces

Each turn emits a `GiTurnReceipt` carrying:

- **Routing & latency**: `TurnId`, `TimestampUtc`, `UsedSystemOneFastPath`, `ExecutionPath` (`system-1-fast-path` or `system-2-assisted`), `DecisionGateMode` (`VennCompiled`, `OutcomeStore`, `HeuristicFallback`, or `Abstain`), `ActiveVennHeadId`, `SelectedRoute`, `Confidence`, and `GateLatencyMs`.
- **Memory & offload**: `WokenZettelCount`, `WokenZettelIds`, `StoredEntityIds`, `EstimatedTokensOffloaded`, and `ActiveSkillIds`.
- **Closed-loop compilation**: `OutcomeStatus` (`Pending`, `Positive`, `Negative`, or `Neutral`), `TriggeredRecompile`, and `AutoCompileVersion`.

Three surfaces render `GiTurnReceipt` telemetry live:

1. **Flutter Chat**: `GiTurnReceiptDto` (`ui/lib/workspace/chat/chat_workspace_client.dart`) maps onto `UiGiTurnReceipt` inside `ChatThreadView` (`ui/lib/workspace/chat/chat_thread_view.dart`) and renders as an expandable GI receipt chip on `UiAssistantMessage` (`ui/lib/src/design/patterns/conversation_patterns.dart`).
2. **Codebase (`app.codebase`)**: `CodebaseSessionScreen` (`src/IntoChat.OS.Core/Features/Codebase/Screens/CodebaseSessionScreen.cs`) displays the latest receipt from `CodebaseScreenState.RecentGiReceipts` with `+1` / `-1` `CodebaseGiFeedback` buttons (`codebase.gi-feedback`).
3. **Aspire (`app.aspire`)**: `AspireApp` (`src/IntoChat.OS.Core/Components/Aspire/Screens/AspireApp.cs`) surfaces the Brain / GI Observatory (`CompiledVennHeadCount`, `AutoRecompileCount`, `LatestAutoCompileVersion`, and `RecentGiReceipts` aggregated across `IDecisionGate`, `ICodebaseSession`, and `IConversation`).

## Closed-Loop `+1.0` / `-1.0` Feedback & Venn Head Recompilation

Every `+1.0` or `-1.0` verdict closes the loop between `IDecisionGate` (`src/Modules/AI/Contracts/Decisions/IDecisionGate.cs` / `DecisionGateNeuron` in `src/IntoChat.OS.Core/Contexts/AI/Decisions/DecisionGateNeuron.cs`) and `IResonanceField`:

- `IDecisionGate.RecordOutcomeWithReceiptAsync(DecisionOutcome)` appends the scored `DecisionOutcome` (`VectorTag`-checked), automatically runs `CompileHeadAsync` once a domain reaches cold-start threshold (`3` outcomes without a personal head) or every `8` outcomes thereafter, and returns `DecisionOutcomeResult` (`TriggeredRecompile`, `CompiledHeadId`, `AutoCompileVersion`).
- Positive feedback (`+1.0`) also records a `KnotObservation` via `IResonanceField.Observe`, while negative feedback (`-1.0`) records a `-1.0f` `KnotInhibition` via `IResonanceField.Inhibit`.
- The loop is wired across three entry points:
  - **Codebase**: `CodebaseSessionScreen` (`+1` / `-1` buttons -> `CodebaseGiFeedback`), `CodebaseSessionNeuron.RecordTurnOutcome` (`src/IntoChat.OS.Core/Contexts/Workspace/Session/CodebaseSessionNeuron.cs`), task completion/cancellation forwarding (`CompleteTask` -> `+1.0`, `CancelTask` -> `-1.0`), and the `codebase_record_outcome` MCP tool in `CodebaseTools` (`src/IntoChat.OS.Kernel/Mcp/Tools/CodebaseTools.cs`).
  - **Training Gym**: `TrainingGymNeuron` (`ai.training-gym`, `src/IntoChat.OS.Core/Contexts/AI/Resonance/Application/TrainingGymNeuron.cs`) executing `ITrainingGym` curriculum epochs (`RunEpoch`, `RecordVerdict`, `EvaluateHeldOut`, `ReadScorecards`).
  - **MCP Tools**: `record_turn_outcome` and `record_decision_feedback` (plus `gym_run_epoch`, `gym_record_verdict`, `gym_eval_heldout`, `gym_read_scorecards`) in `TrainingGymTools` (`src/IntoChat.OS.Kernel/Mcp/Tools/TrainingGymTools.cs`).

## Owner Guide: Live GI & Closed-Loop Training on `E:\intochat\intochat`

1. **Boot the kernel and inspect baseline GI readiness**:
   - Desktop shell + kernel: `dotnet run intochat.cs local` (or headless kernel + `/mcp` on `http://localhost:5080`: `dotnet run intochat.cs headless`).
   - Check the baseline scorecard from CLI or HTTP (`src/IntoChat.OS.Core/Contexts/AI/AIModule.cs`):
     - `dotnet run intochat.cs gi-scorecard` (or `dotnet run intochat.cs gi-scorecard --url http://127.0.0.1:5080`, backed by `GET /ai/gi/scorecard`).
2. **Bind `E:\intochat\intochat` and verify/master `intochat/codebase-guardian`**:
   - Open **Codebase** (`app.codebase` / `CodebaseSessionScreen`) and click **Open Current Workspace** (`CodebaseOpen`), or call MCP `codebase_open` with `repository: "E:\\intochat\\intochat"`.
   - Index the repository skeleton into `Graph B` with `IResonanceField.StartProjectXRay` (or `IResonanceField.IngestSource`), and install `intochat/codebase-guardian` (`CodebaseGuardianSkill`) from **Marketplace** (`app.marketplace` -> `ISkillMastery.MasterAsync`) or pack/verify/publish the `.intochatskill` bundle via `SkillCliBootstrap`:
     - `dotnet run intochat.cs skill pack codebase-guardian`
     - `dotnet run intochat.cs skill verify codebase-guardian-1.0.0.intochatskill`
     - `dotnet run intochat.cs skill publish codebase-guardian-1.0.0.intochatskill --url http://127.0.0.1:5080`
3. **Observe GI firing live**:
   - Ask Ino in Chat (`ChatThreadView`) a C# / Orleans / AOT question (for example, reviewing a diff for `ConfigureAwait(false)` DB0050 or choosing `Span<float>` + `TensorPrimitives`).
   - Inspect the live `GiTurnReceipt` badge directly under the reply (`UiAssistantMessage`), in the `CodebaseSessionScreen` GI receipt strip, and in `AspireApp` (`app.aspire` Brain / GI Observatory) to see `ActiveVennHeadId` (`intochat/codebase-guardian`), `SelectedRoute`, `WokenZettelCount`, `GateLatencyMs`, and `EstimatedTokensOffloaded`.
4. **Train `intochat/codebase-guardian` closed-loop**:
   - From UI: click `+1` or `-1` on the `CodebaseSessionScreen` GI receipt strip (`CodebaseGiFeedback`).
   - From MCP (`/mcp`, authenticated local owner session): call `record_turn_outcome` or `record_decision_feedback` (`TrainingGymTools`) or `codebase_record_outcome` (`CodebaseTools`) with `domain: "intochat/codebase-guardian"`, the prompt/diff `contextText`, chosen `action`, and `outcomeScore: 1.0` (or `-1.0`).
   - After `3` cold-start outcomes (or every `8` subsequent outcomes), `DecisionOutcomeResult.TriggeredRecompile` turns `true`, `AutoCompileVersion` increments, and subsequent `GiTurnReceipt`s + `dotnet run intochat.cs gi-scorecard` reflect the newly compiled personal Venn head and `Graph B` Zettel reinforcements.
