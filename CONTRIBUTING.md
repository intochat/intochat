# Contributing

- Open pull requests against `master`.
- CI must pass before a pull request is merged.
- Documentation lives next to the code: `docs/` for the product and `framework/docs/` for DigitalBrain. A change that makes a page untrue fixes the page in the same pull request. Dated plans and reports do not go in `docs/`.

## Where things go

- The framework is in `framework/`. It may not reference anything named `IntoChat` (`FrameworkBoundaryFacts`).
- System apps are in `src/IntoChat.OS.Apps`, one folder per app with its scenarios.
- Modules are in `src/Modules`, one folder per module.
- The Flutter shell is in `ui`. No project files for .NET go there.
- Apps never receive a credential. They reach outside services through `ICapabilityBroker` and a connection.

## Checks to run before pushing

CI runs these (`.github/workflows/ci.yaml` calls `_ci-dotnet.yaml`, `_ci-flutter.yaml` and `_ci-sovereign-os.yaml`). A red
check blocks the pull request before any test tier runs, so run the whole block, not only the step
you think you touched. On Windows, build each changed project and its dependents rather than the
whole solution.

```
dotnet format whitespace Intochat.OS.slnx --verify-no-changes
dotnet build Intochat.OS.slnx -c Release          # or <project> -c Release per changed project on Windows
dotnet publish src/IntoChat.OS.Kernel/IntoChat.OS.Kernel.csproj -c Release -r <rid> -p:IntoChatOSAot=true  # when Kernel/AOT closure changes
dotnet run intochat.cs verify-os-iso              # when Sovereign OS kernel, host, components, ui/drm or eng/os-image change
dotnet test --project <test project> -c Release   # the tier that covers the change, run once
```

For the shell, from `ui`:

```
flutter pub get --enforce-lockfile
dart format --output=none --set-exit-if-changed lib test
dart analyze --fatal-infos
flutter test --exclude-tags golden
flutter build web --release                       # cheapest full compile of the shell; build the platform you touched too
```

Two gates fail on whitespace alone, before a single test runs, and both are easy to miss when you
only ran one test file or one analyzer pass:

- `dart format lib test` is repo-wide and rewraps argument lists and imports. Format the files you
  touched, then re-run the check over `lib test`.
- `dotnet format whitespace` enforces the repository's CRLF convention (`.editorconfig`,
  `.gitattributes`). Newly created files are the usual offender; run the check, not only the build.

Never push a branch whose last commit has not run these on the tree that will be pushed. Update
this list when a CI gate changes so the two stay in step.

Test projects are in `tests` and `framework/tests`. The project name ends with its tier: Unit, Integration, E2E or Browser. [Testing tiers](framework/docs/testing-tiers.md) describes them.

When an HTTP route, its parameters or its body types change, run `dotnet run eng/openapi.cs -- --update` and commit `openapi/openapi.json` with the change. The `openapi` CI job fails when that file drifts from the document the kernel generates at build time.

When a grain, contract, state, or signal identity changes, rewrite `tests/IntoChat.OS.Architecture.Tests.Unit/ContractManifest.json` from `ContractManifest.Capture()` and commit it with the change. `ContractManifestFacts` fails when that file drifts.

### Ratchets

- The architecture project keeps the boundary facts no compiler and no analyzer sees yet: framework inwardness, module↔component references, test tiers, namespace scheme, path confinement, package roots, the contract manifest and the persisted-state rules. A rule that can only be checked by reading source text belongs in an analyzer (`framework/src/DigitalBrain.Analyzers`), not in this project; the text-scanning facts and their hand-maintained allowlists were deleted, and the rules they named are owed as analyzers. There is no capture-all script and no pin JSON besides `ContractManifest.json`.
- Quarantined facts: timing-dependent facts are `[Fact(Explicit = true)]` with a comment linking their GitHub issue (label `flaky`). They stay out of the PR gate; run them with `dotnet test --project <proj> -c Release -- --explicit only`. Never use `Skip` or retry attributes: a flake is root-caused with a deterministic seam.

### New in, old out

A change that introduces a new way of doing something removes the old way in the same pull request. If the old way cannot be removed yet, the pull request adds it to a tracked list with an owner and is not called done.
