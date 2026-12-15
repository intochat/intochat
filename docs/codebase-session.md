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
(`tasks`), `ISearchBoxControl` (`search`). No Dart widget or business logic is added. Selection, expanded folders and tasks
flow through the session; a destructive trash requests a person confirmation and never deletes without it.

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
3. Codebase MCP tools: `codebase_view`, `codebase_open`, `codebase_select`, `codebase_search`, `codebase_tasks`,
   `codebase_trash`.
