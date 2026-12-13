# Repository working instructions

Documentation lives next to the code: `docs/` for the product and `framework/docs/` for DigitalBrain. A change that makes a page untrue fixes the page in the same pull request. Dated plans, audits and reports do not go in this repository; they belong in the owner's planning folder (`E:/intochat/cloud/web/docs/plans`) and move to `E:/intochat/archive` when the work ends.

## Code work

- Use LSP for C# and Dart definitions, references, implementations and callers before changing code; check diagnostics after edits. Do not substitute text search for semantic change mapping.
- Use codegraph for general structure when available.
- Follow the existing neuron, signal, behavior and connector model. Propose new concepts, contract changes and module-shape changes before implementation.
- Preserve per-brain ownership and kernel-stamped signal provenance. Do not derive authority from settings.
- Contracts belong in `src/IntoChat.OS` and module `Contracts` assemblies (for example `src/Modules/Workspace/Contracts`, `IntoChat.OS.Modules.Workspace.Contracts`) and component `Contracts` assemblies (`src/Components/<Name>/Contracts`, `IntoChat.<Name>.Contracts`); generic runtime implementation belongs in DigitalBrain (`framework/src/*`); OS-only hosting that more than one OS process or module needs belongs in the host layer `src/IntoChat.OS.Host` (namespace equals folder; it never references a module or the Kernel); silo-only composition belongs in `src/IntoChat.OS.Kernel`; the identity and secrets authority is the identity module in `src/Modules/Identity` (`IdentityModule`), and the identity types other projects call belong in `src/Modules/Identity/Contracts`.
- First-party apps are compiled shell apps in `src/IntoChat.OS.Apps/<App>`, one folder per app with its scenarios, or screens of a component: a component under `src/Components/<Name>` owns its screens in `Screens/` (Aspire today), and new work follows the component shape (`src/Components/Aspire`); apps authored at runtime are pure-data agent apps (custom specialist bots, projected into an agent definition by `AgentAppPolicy` from manifest data alone) or synapse units, never source in this repository. Inline app specifications and runtime prompts are source inputs and remain here.
- Use shared module-owned testing infrastructure for engineering changes. Build individual projects on Windows rather than the solution. Tiers prove one subject: Unit = facts on TestOS, Integration = the same on a real silo through Testing.Silo, E2E = the product on an in-process host without Docker, Browser = the shell in a browser (nightly). The product tier boots the OS as a DigitalBrain app under Aspire's testing builder with no container; a journey that needs a container carries a `needs` trait and runs nightly. CI enforces a time budget per tier.
- Product assessment and documentation work does not authorize running tests or starting the product. Follow the user's requested verification scope.
- For runtime behavior changes, completion requires observed behavior and telemetry as well as appropriate automated checks; do not describe source inspection as live verification.
- Keep C# wire records and Dart mirrors aligned.
- Use concrete arrays in persisted state. Avoid self-calls on non-reentrant grains. Renew observer leases.
- Never wipe user state, replace custody keys or assume stored data is disposable. Coordinate changes to persisted formats explicitly.
- DigitalBrain lives under `framework/` in this repository. Product projects reference `framework/src/*` directly with no version pins; `framework/` may never reference anything named `IntoChat` (`FrameworkBoundaryFacts`).
- Warnings are errors, nullable is enabled and package versions are central. Avoid boilerplate XML summaries; keep comments accurate.

## Before the final push

Every code change runs the repository's checks on the tree that will be pushed, not only on the file
you touched, before the last push of a branch. `CONTRIBUTING.md` ("Checks to run before pushing")
holds the authoritative list; the short form is:

```
dotnet format whitespace Intochat.OS.slnx --verify-no-changes
dotnet build <each changed project> -c Release
dotnet publish src/IntoChat.OS.Kernel/IntoChat.OS.Kernel.csproj -c Release -r <rid> -p:IntoChatOSAot=true  # when Kernel/AOT closure changes
dotnet run intochat.cs verify-os-iso                     # when Sovereign OS kernel, host, components, ui/drm or eng/os-image change
dotnet test --project <test project> -c Release          # the targeted facts, once
cd ui
dart format --output=none --set-exit-if-changed lib test
dart analyze --fatal-infos
flutter test --exclude-tags golden
flutter build web --release
```

The two formatting gates fail the pull request before any test tier runs, and they are the ones a
single test file or a single analyzer pass hides: `dart format lib test` is repo-wide, and
`dotnet format whitespace` enforces the CRLF convention in `.editorconfig`, which newly created
files break most often. A build of the touched projects is not a substitute for either. When a CI
gate changes, update `CONTRIBUTING.md` and this list in the same pull request.

Product assessment and documentation-only work is exempt from the test and build steps, as stated
above; the formatting checks still apply to any file the work edits.

Once a pull request is green, its merge commit is that same commit. Do not watch or wait on the
post-merge CI run: never `gh run watch`, never sleep or poll checks, never re-verify master. Merge,
release, report the result. Read a failing check's log once when it is already red, and nothing more.

## Working with the owner

A request is an instruction: execute it in the same turn with the obvious defaults, and do not
re-open a decision it already makes (version, wording, merge target, approach). Do not substitute a
process preference of your own — waiting on CI, extra verification, review ceremony, a second
opinion — for the instruction. Disagreement is one line after the work, never a gate before it.

"Remember this" means: write it in this file in the same turn and behave accordingly. There is no
separate memory to update.

The one thing that stops execution is an irreversible or destructive action that was not asked for;
name it in one line instead of doing it.

## New in, old out

A change that introduces a new way of doing something removes the old way in the same pull request. If the old way cannot be removed yet, the pull request adds it to a tracked list with an owner and is not called done.

## Documentation rules

`docs/` holds at most: index, getting started, concepts, architecture, and one page per major part. Every type name and file path a page puts in backticks must exist in the code. The root README.md and each module README.md stay short, with the options and secrets tables kept in step by `ModuleDocumentationFacts` between its markers (run it with `UPDATE_DOCS=1` to rewrite them). Markdown under feature prompt directories is executable app input, not documentation.
