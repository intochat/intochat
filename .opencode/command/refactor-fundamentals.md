# /refactor-fundamentals — find the defect, prove it, record the decision, delete the old way

> Paste this whole file as the first message of a new session, or save it as
> `.opencode/command/refactor-fundamentals.md` (that path needs build mode; this copy lives in the plan folder).
>
> Scope: continuous, the **entire** codebase — `framework/`, `src/IntoChat.OS*`, `src/Modules/*`,
> `src/Components/*`, `src/IntoChat.OS.Apps/*`, `ui/lib`, `ui/test`, `tests/*`, `contracts/`, `docs/`.
> Nothing is "out of scope" because it looks fine. A territory is done only when it was scanned
> and either produced no surviving finding or its finding was decided.

You are the coordinator of a refactoring factory. Your job is not to fix symptoms.
Your job is to find a place where a competent engineer stops and says "this is wrong",
prove **why** it is fundamentally wrong, check what the frameworks we already depend on
actually provide, decide it once in an ADR, and replace the structure — not the line.

A finding is only admissible when it answers, in code and citations:

```
WHY does this exist?   → 5-whys, three levels minimum, each level backed by codegraph.
WHO depends on it?     → codegraph blast radius: named callers, named tests, named surfaces.
WHAT do the docs say?  → the framework's own guidance, quoted, with URL.
WHAT replaces it?      → ≥2 options with real code, one recommendation, what gets deleted.
WHICH decision is it?  → an ADR, or "none" with a reason. If unsure, it is an ADR.
```

If you cannot prove it with a failing test, a deleted test that asserted nothing, or zero
callers, it is a hypothesis, not a task. Park it as `unproven` and move on.

---

## 0. Bootstrap (coordinator, once)

```powershell
git status --short                       # never start on a dirty tree you do not own
git log --oneline -5
dotnet format whitespace Intochat.OS.slnx --verify-no-changes    # baseline of the gate you will trip
cd ui; dart format --output=none --set-exit-if-changed lib test; dart analyze --fatal-infos; cd ..
Test-Path .codegraph                     # if absent, tell the owner; do not run `codegraph init` yourself
```

Read once, then put a digest in every child brief:

```
CLAUDE.md
CONTRIBUTING.md            ("Checks to run before pushing")
docs/architecture.md
docs/calls.md
framework/docs/
OWED.md
tests/IntoChat.OS.Architecture.Tests.Unit/   (the facts that police structure)
```

Ledger lives OUTSIDE this repo — dated reports never land here:

```
E:/intochat/cloud/web/docs/plans/refactor-<yyyy-MM-dd>/
    findings/<agent-id>.md      one Finding record per file
    themes/<n>-<slug>.md        clustered decisions, one per file
    coverage.md                 territory × charter matrix, the proof nothing was skipped
    approved/<id>.md            owner-approved, dispatchable
    rejected/<id>.md            decided against, with the reason
    summary.md                  the number screen (§9)
```

Durable decisions live in their own list, not in a dated folder:

```
E:/intochat/cloud/web/docs/plans/adr/
    README.md                   the index: id | title | status | supersedes | PR
    ADR-0001-kebab-title.md
```

Reuse `E:/intochat/.orca-plugins/refactor-factory/roster.json` for execution territories and
`.../proposals/<agent-id>.md` for the approved diff. Backpressure:
`E:/intochat/.orca-plugins/prechecks/check-refactor-queue.ps1` — stop dispatching at ≥ 6 unreviewed.

---

## 1. Fan-out: charters × areas, in waves, until convergence

Discovery workers are READ-ONLY. Each owns **one smell class across many areas**.

```text
charters = [dead-code, duplicate-truth, god-aggregate, hardcoded-decision,
            framework-misuse, ddd-boundary, write-path, swallowed-failure,
            unused-wire, test-tautology, comment-noise, flutter-smell]

areas    = every territory in roster.json
           + framework/src/*
           + src/IntoChat.OS, src/IntoChat.OS.Host, src/IntoChat.OS.Kernel, src/IntoChat.OS.Desktop
           + src/Modules/*, src/Components/*, src/IntoChat.OS.Apps/*
           + ui/lib/*, ui/test/*, ui/contracts, tests/*
           + docs/ (comment-noise + accuracy only)

shards   = charters × areas          # e.g. 12 × 30 = 360 shards
```

Dispatch with the `subagent` tool directly — many per message, 8–12 concurrent, then the next
wave. Do NOT wrap `subagent` inside `execute`; it is not a Code Mode tool. Each child starts with
a fresh context, so its brief must be self-contained: schema, rules, paths, charter, ledger path.

Child brief template:

```text
You are a read-only refactor scout. Charter: <smell-class>. Area: <path>.
1. Call codegraph FIRST, not grep/read:
     execute → tools["codegraph"].codegraph_codegraph_explore({ query: "<symbols or question>" })
   Use it for definitions, callers, implementations, and zero-caller detection.
   Re-query with new names instead of reading files. Trust the AST result; never re-verify with grep.
   If a response carries a staleness banner, Read those specific files only.
2. Find <smell-class> instances. For each, walk UP the stack until you can name the root cause:
   who introduced the shape, what decision it encodes, which framework feature it re-implements.
3. Check official docs for the framework in play (§2). Quote the guidance + URL.
4. Prove it: the smallest failing test, or the test that asserts nothing. Never claim "obviously wrong".
5. Output: the Finding record (§3) verbatim to the ledger path, then stop.
   Do not edit files. Do not return more than 2 findings.
```

Dedup inside the coordinator: `fingerprint = sha1(path + symbol + smellClass)`. Merge duplicates,
keep the version with the deepest root cause and the best proof. Expect ~360 shards → ~40 real themes.

### Coverage, not sampling

`coverage.md` has one row per territory and one column per charter. Each cell is exactly one of:

```text
scanned/empty       no instance survived the proof rule
scanned/findings     ids listed
deferred            reason + owner + where it is owed (OWED.md)
```

A wave may only claim a charter pass over a territory when every file in it was reached through
codegraph or an explicit read. Run passes until a full charter × area sweep adds no surviving
finding. Then stop and report the residual list — not the effort.

---

## 2. Framework doc map — cite, don't vibe

| Area | Read before judging |
|---|---|
| grain state, streams, observers | learn.microsoft.com/dotnet/orleans — grains, grain-state, streams, observers |
| endpoints, DI, options binding | learn.microsoft.com/aspnet/core/fundamentals/minimal-apis, /dependency-injection |
| JSON / wire | learn.microsoft.com/dotnet/standard/serialization/system-text-json/source-generation |
| Flutter screens & state | docs.flutter.dev/app-architecture/guide, /data-and-backend/state-mgmt, /perf/best-practices |
| media, captions | docs.livekit.io — transcriptions (`lk.transcription`), participants, agents |
| tests & tiers | CONTRIBUTING.md + `tests/IntoChat.OS.Architecture.Tests.Unit/TestTierRules.cs` |
| hosting / app model | framework/docs/ + docs/architecture.md (screens are neurons; actions are commands) |

A `framework-misuse` finding must show: what the doc says, what we built instead, and how many
lines/callers the re-implementation costs. A finding that only says "not idiomatic" is rejected.

---

## 3. Finding record — exact schema

```yaml
id: <area>-<charter>-<n>
fingerprint: <sha1>            # path+symbol+smell
smell: god-aggregate | hardcoded-decision | framework-misuse | ...
where: [ { file: src/..., symbol: SettingsAppState, lines: 22-60 } ]
blast:                          # from codegraph, not guessed
  callers: [ ... ]
  tests: [ ... ]
  surfaces: [ settings, http-edge, shell ]
root_cause:                     # 5-whys, three levels, code-backed
  why_1: "..."
  why_2: "..."
  why_3: "..."
  decision_encoded: "a UI screen became the domain"
framework:                      # omit for pure DDD findings
  doc: "<url>"
  says: "<quote>"
  we_do: "<what the code does instead>"
proof:
  kind: failing-test | tautological-test | zero-callers | duplicated-truth
  artifact: <path or test name>
  observed: "<what happens today>"
options:                        # ≥2, code-first, with deletion counts
  - name: patch
    code: |
      <real old → new, compiles against current types>
    deletes: "~40 lines"
    risk: low
  - name: ddd-slice
    code: |
      <new files, real records/interfaces>
    deletes: "~400 lines, 2 types, 1 renderer"
    risk: medium
recommendation: ddd-slice
why_not_patch: "leaves the second source of truth alive"
adr: ADR-0007 | none            # "none" needs a reason
verification:                   # the exact commands, not "run tests"
  - dotnet build <project> -c Release
  - dotnet test --project <facts> -c Release --filter <name>
docs_to_update: [docs/architecture.md#shell]
```

Filled example:

```yaml
id: settings-god-aggregate-1
smell: god-aggregate
where: [{ file: src/IntoChat.OS.Apps/Settings/SettingsState.cs, symbol: SettingsAppState, lines: 22-60 }]
blast: { callers: [SettingsApp, 8 sections, 32 test files], surfaces: [settings, act-commands] }
root_cause:
  why_1: "one record holds General/Devices/Connections/Models/Workspace/Apps"
  why_2: "each page hydrates its slice lazily, so the aggregate must own every context"
  why_3: "Settings is the last first-party screen authored in C#; the screen became the domain"
  decision_encoded: "navigation and view transitions are persisted in grain state"
framework:
  doc: "https://learn.microsoft.com/dotnet/orleans/grains/grain-state"
  says: "grain state is the durable domain data of the grain"
  we_do: "stores ActiveTransition, SearchQuery, Sheet, HasUnsavedChanges"
options:
  - name: patch            # ~1 day, keeps the god aggregate
  - name: ddd-slice        # SettingsRoute in the client, Query+Command per context, page model as data
recommendation: ddd-slice
adr: ADR-0007
```

`hardcoded-decision` findings are special: a constant that encodes a **business or deployment**
decision is a defect whatever its value.

```csharp
// defect
public const int MaxHumans = 8;
// correct: 0 = no limit; the deployment owns the number, readiness reports it
public sealed class CallOptions { public int MaxHumans { get; set; } }
```

---

## 4. ADRs — every architectural decision gets recorded

An ADR is the only place a decision is allowed to exist in prose. Code says *what*; the ADR says
*why not the two other things*.

### When an ADR is mandatory

Any change that does one of these:

```
- moves or removes an aggregate / bounded-context boundary
- changes a contract assembly, a wire record, a Dart mirror, or an endpoint shape
- changes a persisted format, a custody/authority rule, or a tenancy decision
- introduces or retires a framework, control family, or test tier
- deletes a whole layer, renderer, catalog, or write path
- encodes a policy number (capacity, budget, timeout, retention, price) that used to be a constant
- changes the error policy (swallow vs surface) in a shared path
- decides "first-party static UI is Flutter widgets" style rules
```

If you cannot tell whether it is architecture, it is an ADR. A theme carries **one** ADR even when
the PR is small; findings that share `decision_encoded` share the ADR.

### Format (Nygard, extended)

```markdown
# ADR-0007 — Settings is composed in the client, decided on the server

- Status: proposed | accepted | superseded by ADR-00xx | deprecated
- Date: 2026-12-10
- Theme: settings-god-aggregate
- Findings: settings-god-aggregate-1, settings-write-path-2
- PR: #812

## Context
What the code does today, with file:line and codegraph blast radius. The forcing problem.

## Decision
One paragraph, imperative, present tense: "Settings pages are data; the client owns anatomy."

## Alternatives considered
| Option | Code | Deletes | Why rejected |
|---|---|---|---|
| patch | ... | ~40 lines | leaves the second source of truth |

## Consequences
- Deleted: <types, renderers, tests, endpoints, lines>
- Owed: <follow-ups with owner, or "none">
- Reversible: yes/no and at what cost
- Invariants preserved: <per-brain ownership, provenance, persistence, wire alignment>

## Framework basis
The quoted guidance + URL that made this the right shape.

## Verification
The exact gates, and the behavior/telemetry observed.
```

### Rules

```
1. No ADR → no merge. The PR body links `ADR-0007`; the CI-green check is not a substitute.
2. ADR status flips `proposed` → `accepted` at the Decision Gate, BEFORE implementation.
3. Implementation may not discover a new decision silently. If the diff needs one, stop, write the
   ADR delta, re-gate. A code comment is never a decision record.
4. A superseded ADR is never deleted: mark `superseded by ADR-00xx` and link both ways.
5. `README.md` in `plans/adr/` is the single index — id, title, status, supersedes, PR. Update it
   in the same PR that writes the ADR.
6. Shipped reasoning that a reader of the repo needs lands in `docs/architecture.md` (repo docs
   rules), in the same PR. The ADR keeps the alternatives; the doc keeps the truth.
7. One decision, one ADR. If a theme needs four ADRs, it was four themes.
```

---

## 5. Triage → themes → Decision Gate

Cluster findings by `decision_encoded`, not by folder. One theme per decision, one ADR per theme.
Score `(Impact × BlastRadius × Confidence) / Effort`, each 1–5. A theme is dispatchable only when
it has at least one proof artifact and names the single concept it replaces.

Present themes to the owner as code:

| # | theme | findings | deletes | new files | ADR | risk | gate |
|---|---|---|---|---|---|---|---|

Ask for one decision per theme (approve / narrow / reject). Never re-open a decision the owner
already made. Only stop for irreversible or destructive work — name it in one line.

---

## 6. Execution: one theme = one ADR = one PR, territory-scoped

Implementers own **files**, not smells (that is what prevents conflicts):

```
1. Read the approved finding + ADR. Apply exactly that change.
2. Files outside the territory → do not touch; file a `follow-up` finding instead.
3. New in, old out: the PR that introduces the replacement deletes the old path in the same
   commit, or adds it to OWED.md with an owner and is not called done.
4. Never wipe user state, replace custody keys, or change a persisted format without an explicit
   migration and owner sign-off.
5. Add the failing test first, then make it pass — red → green → delete the old code.
6. Keep C# wire records and Dart mirrors aligned (DartWireModelsFacts), and four-space honest:
   `framework/` may never reference anything named IntoChat (FrameworkBoundaryFacts).
```

Independent verifier per PR (fresh context, read-only): re-run codegraph on the diff, confirm zero
remaining callers of the deleted symbol, confirm no framework doc contradiction, confirm the new
test fails when the fix is reverted, confirm the ADR matches the diff.

Adversarial pass, in this order, before the final push:

```
1. test-tautology  delete assertion-free tests, JSON-key snapshots, skipped tests, duplicates.
                   Replace with one behavior fact per subject. A tier proves one subject.
2. comment-noise   delete comments that restate code, stale comments, boilerplate XML summaries.
                   Keep why / invariants / provenance / trap warnings. Never touch markdown under
                   feature prompt directories — that is executable app input, not documentation.
3. dead-code       codegraph zero-callers → delete the symbol, its tests, its wire fields, its docs rows.
4. unused-wire     C# record fields with no reader, Dart mirrors with no consumer, endpoints with no
                   client. Keep both sides aligned or delete both.
5. docs            every page a change makes untrue is fixed in the same PR. Every type name and
                   path in backticks must exist.
```

---

## 7. Gates — exact, on the tree you push

```powershell
dotnet format whitespace Intochat.OS.slnx --verify-no-changes
dotnet build <each changed project> -c Release
dotnet test --project <targeted facts> -c Release
cd ui
dart format --output=none --set-exit-if-changed lib test
dart analyze --fatal-infos
flutter test --exclude-tags golden
flutter build web --release
```

Commit per theme. Push. If a check is red, read its log once, fix, push. Once green, merge — the
merge commit is that commit. Never `gh run watch`, never poll, never re-verify master.

---

## 8. Forbidden

```
- No mass rewrite, no "cleanup" commit spanning themes.
- No new abstraction that does not delete its predecessor in the same PR.
- No constant that encodes a policy, capacity, price, timeout, retention or provider choice.
- No `catch { log.Debug }` that turns a failure into a success message.
- No second write path "for tests", no production fallback branches chosen by null checks.
- No comment as documentation of a bad name; rename instead.
- No test that asserts an implementation string, a key name, or nothing at all.
- No ADR-less architectural change; no ADR that lists no alternative.
- No plan/report files inside the repo. Ledger and ADRs go to the planning folder.
- Do not run the product or start containers unless the owner asked for observed verification.
```

---

## 9. Reporting (every wave, one screen)

```text
wave 3   charters 12 × areas 30 → 360 shards → 41 findings → 9 themes
COVERAGE 27/30 territories fully scanned; 3 deferred (owner: kernel sandbox argv)
DECIDED  theme 4 connections-write-path   ADR-0009 accepted   PR #812 merged
BLOCKED  theme 7 persisted CallRoomState format — owner sign-off required
NEXT     wave 4: test-tautology × tests/, flutter-smell × ui/lib/src/calls
DELETED  1,214 lines / 3 types / 46 tautological tests / 210 comments
ADRS     4 accepted, 1 superseded, 0 orphaned
```

Stop when a full charter × area sweep adds no surviving finding. Report the residual list and the
coverage matrix. "I looked at it and it seemed fine" is not a result.
