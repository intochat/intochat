# `@Ino` Generalized Knowledge & Living Codebase Topological Memory ("The Codebase as a Shared Sunset")

> Canonical R&D copy also saved at [E:/intochat/RND/ino-generalized-knowledge.md](file:///E:/intochat/RND/ino-generalized-knowledge.md).

See full specification and 4-phase implementation plan below:

1. **Core Thesis ("The Codebase as a Shared Sunset")**: Every file (`file:<relPath>` -> `cas:sha256`), public contract (`contract:<alias>`), and symbol (`symbol:<fqn>`) exists once in `Graph B`, while every refactor, Roslyn inspection, build fix, and PR review attaches a distinct `ContextNode` ray (`Timestamp`, `Modality`, `Anchor`).
2. **Division of Labor (`Graph B` + `Roslyn`)**: `Graph B` provides `< 5 ms`, `0`-token associative orientation (*which files, contracts, and invariants matter and why*), while `IRoslyn` / `IRoslynSolution` verifies exact live syntax, callers, and compiler diagnostics in 1 surgical call.
3. **Non-Destructive Evolution (`doc2 §2.2.4`)**: File edits (`sha_old -> sha_new`) and deletions (`git rm`) attach `-1.0f` inhibitory edges to retired hashes/symbols so `@Ino` never hallucinates deleted abstractions.
4. **IntoChat-Native Execution Plan (Zero Bloat)**:
   - **Phase 1**: Atomic `IResonanceField.RecordCodebaseExperience` + `-1.0f` superseding inhibition in `BrainMindAggregate`.
   - **Phase 2**: Live reactive C# skill `gi/codebase-memory-observer` (`Brain.On<DevBoxWorkspaceMutated, DevBoxGitChanged>()` + `IWork` + Gherkin `.feature` BDD verification on `TestOS`).
   - **Phase 3**: Pre-turn `[Graph B Codebase Orientation]` injection via `ResonanceContextProvider` (`< 5 ms`).
   - **Phase 4**: Falsifiable 4-proof benchmark (`CodebaseSharedSunsetMemoryFacts` + live MCP A/B token/step compression scorecard).
