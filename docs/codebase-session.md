# Codebase session and the candidate verification loop

The codebase session is the brain's one pointer into a repository: what the person is looking at, the folder tree, the
Roslyn/CodeGraph snapshots, and a read-only projection of `IWork` tasks. Ino, voice and the shell read the same session.

## One owner

- `CodebaseSession` is the aggregate and application service hosted by the `codebase.session` neuron
  (`src/IntoChat.OS.Core/Contexts/Workspace/Session/CodebaseSessionNeuron.cs`). Its persisted record is
  `CodebaseSessionInfo` in `src/Modules/Workspace/Contracts/Catalog/Session/CodebaseSessionContracts.cs`.
- `codebase.view` (`ICodebaseSessionView`) is the read-only contract for Ino tools, MCP and screen tools.
- Crossing the boundary is a signal: `CodebaseSelectionChanged` (`codebase.selection.changed`),
  `CodebaseSessionOpened` and `CodebaseTasksChanged`.
- Tasks are never stored twice: the session reads `IWork.List` and refreshes its projection on `WorkChanged`.
- A selection is a context pointer for the one Mind. The turn engine appends `User is pointing at: <path>:<line> (<symbol>)`
  to the turn instructions and voice (`/ai/talk`) appends the same block; both read `ICodebaseSession.State`.
- Handling a selection also writes the `codebase.selection` entry of `context/ui.state` when an `agent-context`
  neuron is hosted.

## Screen

`CodebaseSessionScreen` (`src/IntoChat.OS.Core/Features/Codebase/Screens/CodebaseSessionScreen.cs`, app id `codebase`) is
drawn only with the existing controls and `View` nodes: `ITreeControl` (`tree`), `IDiffControl` (`diff`), `IKanbanControl`
(`tasks`), `ISearchBoxControl` (`search`). No Dart widget or business logic is added. When no repository is bound yet,
both `CodebaseSessionScreen` (`CodebaseOpen`) and `EngineerScreen` (`EngineerOpenRepo` in
`src/IntoChat.OS.Core/Features/SoftwareEngineering/Screens/EngineerScreen.cs`) provide a one-click **Open Current Workspace**
action (`ResolveDefaultWorkspacePath`) to bind the active checkout. Selection, expanded folders, `GiTurnReceipt` telemetry
(`RecentGiReceipts`, attached via `ICodebaseSession.AttachGiReceipt`), `+1` / `-1` closed-loop feedback (`CodebaseGiFeedback` ->
`ICodebaseSession.RecordTurnOutcome` -> `IDecisionGate.RecordOutcomeWithReceiptAsync` + `IResonanceField`), and tasks flow
through the session; completing or cancelling a task forwards `+1.0` / `-1.0` outcomes into the loop, and a destructive trash
requests a person confirmation and never deletes without it.

## Trashing a file

`ICodebaseSession.RequestTrash` raises a person-only confirmation plan for the relative path and returns at once with the
plan id and reason `pending` (`CodebaseTrashResult`). A second request for the same path while the plan waits returns the
same plan id. The pending plans are kept in the session's persisted `PendingTrash` list (`CodebasePendingTrash`), so the
question survives a grain restart. `CodebaseSessionNeuron` follows `ConfirmationResolved` from the confirmations neuron:
an approved plan removes the file and refreshes the tree, selection and tasks (`LastAction` `trash`); a denied or expired
plan leaves the file and drops the pending entry. A plan the policy skips (for example `ConfirmationPolicy.Never`) removes
the file in the same `RequestTrash` call. Nothing is removed without an approved answer.

## Verify-candidate loop

The AppHost registers an isolated candidate only when asked (`IntoChatOS:Candidate:Enabled=true`):

- brain `candidate` and kernel `kernel-candidate`, `WithExplicitStart()`, its own home, `os-candidate` cluster and
  service id, host port `5082` (`CandidateHosting` in
  `src/IntoChat.OS.AppHost/Hosting/Composition/CandidateHosting.cs`); the stable `kernel` on `:5080` is untouched.
- `aspire do verify-candidate` builds the candidate from the worktree, probes `:5082`, runs the deterministic MCP
  simulation, compares `/ai/gi/scorecard` with the stable baseline and writes
  `artifacts/candidate-verification/report.json` (`CandidateVerificationExtensions` in
  `src/IntoChat.OS.AppHost/Hosting/Pipelines/CandidateVerificationExtensions.cs`).
- Replicas (`WithReplicas`) are only for stateless resources: a stateful kernel/Orleans brain home is never shared across
  replicas.

## Runbook

1. Stable brain: `dotnet run intochat.cs headless`; kernel on `http://localhost:5080`, MCP at `/mcp` and
   `/brains/{brainId}/mcp`.
2. Candidate: set `IntoChatOS:Candidate:Enabled=true`, start `kernel-candidate` from the dashboard, then
   `dotnet tool run aspire -- do verify-candidate --apphost src/IntoChat.OS.AppHost/IntoChat.OS.AppHost.csproj --non-interactive`.
3. Codebase & GI MCP tools: `codebase_view`, `codebase_open`, `codebase_select`, `codebase_search`, `codebase_tasks`,
   `codebase_trash`, `codebase_record_outcome` (`CodebaseTools` in `src/IntoChat.OS.Kernel/Mcp/Tools/CodebaseTools.cs`), and
   `record_turn_outcome`, `record_decision_feedback` (`TrainingGymTools` in
   `src/IntoChat.OS.Kernel/Mcp/Tools/TrainingGymTools.cs`) for `+1.0` / `-1.0` closed-loop Venn head recompilation. A
   `codebase_trash` call returns the pending plan id promptly; the person answers it through
   `POST /brains/{id}/confirmations/{planId}` (presence header or signed-in shell) or, with `IntoChatOS:Edge:TrustLoopbackAgents=true`
   on a local loopback run, through the owner-person MCP tools `confirmations_list` and `confirmations_decide`. Only a
   loopback-proved owner gets that standing; a remote-relayed request stays 401 and an unknown brain id on `/brains/{id}/mcp`
   is refused rather than created.

## Open posture on the edge

In `Auth:Posture=Open` the synthetic owner (`AccountSession.DefaultLogin`) is the single local tenant: `OpenOwnerBrainAccess`
admits it to the brains it reaches, and on non-MCP routes a first touch provisions the brain's state through
`OsBrainRouteInitializer`. The MCP brain route is stricter: `McpHosting.RequireExistingBrainAsync` checks that the brain
neuron (`IBrain`) was already created before `BrainRouteGroups.Brain` admits the request, and answers 404 otherwise, so a
named unknown id is never auto-admitted or auto-created over MCP. The root `/mcp` route acts in the owner's default brain.
Remote-relayed requests (`X-Forwarded-For`/`Forwarded` from a non-loopback hop) fail the loopback proof and stay 401.
