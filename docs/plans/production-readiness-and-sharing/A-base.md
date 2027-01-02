# Workstream A: Base (data that survives, a release that builds, one clean trunk)

- **Status:** Draft, part of [DESIGN.md](DESIGN.md). Nothing in this file is built.
- **Master design:** [DESIGN.md](DESIGN.md). Its section 6 overrides this file wherever the two differ.
- **Milestones** (DESIGN.md section 8):

| Milestone | Steps of this workstream |
| :--- | :--- |
| M0 Trunk | A1, A2, A3, A4 |
| M1 Honest preview | A5, A6, A6a, A6b, A6c, A7, A7a, A10, A13 (the wording half), A16a |
| M2 Daily loop and LAN cluster | A8, A11, A12, A14 (made by this workstream, reviewed by the owner of B8). A9 is a pointer to F18, which is in this milestone. |
| M4 Sharing and release | A15, A16 |

The signing half of A13 is in no milestone; it runs whenever the credentials exist. Workstream E's step E2 (identity) lands in M1, after A7 and A7a and before A16a (DESIGN.md 6.2). E10, the review of A10's pull request, is in M1 as well.

How this file was made: the workstream design and a reviewer's attack on it were merged, and the seams named under "Reuse" were opened in the code on branch `mac-optimizations`. DESIGN.md was first written at `05e5e1ffa6`; this file and the other workstream files were read one commit later, at `c12f420992`. Two reconciliation passes then applied the rulings that settle the places where the workstream files disagreed; the last section lists what each pass changed. **Nothing was built or run.** Facts about open pull requests come from the designer's read-only listing of 2026-12-30 to 2027-01-02 and were not checked again here, except pull request #1119, whose local remote-tracking branch was compared with its merge base. Facts about systemd, macOS Keychain and AES-GCM behaviour come from public documentation and are marked as such.

---

## Goal

Give every other workstream a base it can trust:

1. Chats, settings and memory survive a restart on every Mac, every Windows and Linux desktop and on the Spark cluster's one kernel (it runs on the head box; the worker box runs no kernel), whatever started the kernel. The app never claims durability it does not have.
2. One green trunk (`master`) that all work branches from, with the security fixes merged.
3. A release pipeline that parses, builds all four desktop targets (macOS arm64, Windows x64, Linux x64, Linux arm64) and the two Linux kernel tarballs with the native mesh library inside, and is checked every night by a real package-and-boot run.
4. A backup that can be restored on another machine, holding what DESIGN.md 6.12 says it holds.
5. Two pre-releases: a first at the end of M1, which the cluster installs from, and a second in M4 with an update in place on two Macs.
6. The repository's own documents stop contradicting the code, in one pass at the end.

No step here changes `framework/src`.

## What is true today

Read from code unless the row says otherwise.

| # | Fact | Evidence |
| :-- | :--- | :--- |
| 1 | When no storage provider can configure, the kernel picks memory storage and says nothing. | `os/IntoChat.Kernel/Hosting/RuntimeHostStorageConfiguration.cs:33-37` |
| 2 | An in-process SQLite grain store existed (three files, 194 + 121 + 178 lines) and was deleted on 2026-12-30. An architecture fact now pins the deletion. | `git show 7351754f71^:software/sqlite/sqlite/Internal/SqliteGrainStorage.cs`, and `software/sqlite/sqlite/Internal/SqliteOrleansStorageProvider.cs` and `software/sqlite/sqlite/Internal/SqliteReminderTable.cs` at the same commit; the 2026-12-30 commit (DESIGN.md section 10, decision 1); `tests/IntoChat.Architecture.Tests.Unit/WaveBPersistenceAndVectorRatchetFacts.cs:105-116` |
| 3 | The deleted provider used fixed Orleans ports and refused cloud topology. Every provider that exists today uses dynamic ports. | `software/sqlite/sqlite/Internal/SqliteOrleansStorageProvider.cs:82` and `:63-66` at `7351754f71^`; `software/postgres/postgres/Internal/PostgresOrleansStorageProvider.cs:53`; `software/microsoft/orleans/IOrleansStorageProvider.cs:20`; `sdk/IntoChat.Sdk.Orleans/LoopbackOrleansPorts.cs:22` |
| 4 | No release bundles a database process. The two fetch scripts exist and a search of `.github`, `eng` and `tools` finds no caller. The supervisor starts a Postgres sidecar only if one happens to be present. | `eng/release/fetch-postgres-runtime.sh`, `eng/release/fetch-postgres-runtime.ps1`; `os/IntoChat.OS/Program.cs:102,147,166-171` |
| 5 | The in-kernel `LocalPostgresHost` sets a connection string that no code outside specs reads. | `software/postgres/postgres/Internal/LocalPostgresHost.cs:27,36,112`; `software/postgres/postgres/PostgresSoftware.cs:53-54` |
| 6 | Settings labels the storage engine "pgrust · Embedded Postgres-Wire" on any non-Windows machine with no connection string. That is the case where state is in memory. | `software/intochat/settings/Internal/Storage/BackupExportWorker.cs:280-299`; `software/intochat/settings/Internal/SettingsScreen.cs:622-626` |
| 7 | The home folder is resolved in several places with different defaults. The kernel resolver prefers `/var/lib/intochat` when that folder exists; the supervisor never does; the Linux key store has a default outside the home. | `sdk/IntoChat.Sdk.Sandbox/Hosting/SovereignHome.cs:144-153`; `os/IntoChat.OS/Program.cs:34-35`; `os/IntoChat.OS/Custody/Host/Custody/Stores/FileRootKeyStore.cs:69-75` |
| 8 | The supervisor reads `INTOCHAT_HOME` and passes no home to the kernel or to Flutter. The Flutter and Swift shells read `IntoChatOS__Home`. | `os/IntoChat.OS/Program.cs:34,154-171,207-213`; `ui/lib/runtime/transport/env_io.dart:12`; `ui/macos/Runner/KernelSupervisor.swift:33` |
| 9 | 51 lines in `os`, `sdk`, `software` and `tools` (outside specs and tests) name `INTOCHAT_HOME` or build a path from the literal `.intochat`. Some are deny-list entries, most are hand-written fallbacks. | `grep` over those folders on 2027-01-02 |
| 10 | The production start path already resolves the home once and registers it as a singleton. The test path (`AddIntoChatRuntime`) does not go through that call. | `os/IntoChat.OS/Boot/KernelBootstrapHosting.cs:25-40`; `os/IntoChat.Kernel/Program.cs:26`; `os/IntoChat.Kernel/Hosting/RuntimeHostExtensions.cs:81-100` |
| 11 | Amnesic mode is detected in several places by comparing the raw home value with a token. | `sdk/IntoChat.Sdk.Cloud/Boot/PresenceFile.cs:19-26`; `os/IntoChat.OS/Custody/Identity/Vault/VaultNeuron.cs:171-175`; `sdk/IntoChat.Sdk.Sandbox/Hosting/SovereignHome.cs:57-59,112-115` |
| 12 | The backup reads `<home>/cas`, capped at 256 files. That folder is the supervisor's store of installed software. The user's blobs are under the brain store folder. | `software/intochat/settings/Internal/Storage/BackupExportWorker.cs:155-159`; `os/IntoChat.OS/OperatingSystemHost.cs:11`; `os/IntoChat.Kernel/Hosting/RuntimeHostExtensions.cs:252-264` |
| 13 | The backup builds the whole archive in memory and encrypts it with one AES-GCM call. Its key is a file kept beside the data. Its "Postgres export" writes a row count per table. | `software/intochat/settings/Internal/Storage/BackupExportWorker.cs:129-198`, `:377-390`, `:307-348` |
| 14 | The vault's root key lives in the Keychain on macOS, in a DPAPI blob on Windows and in a file on Linux. | `os/IntoChat.OS/Custody/Host/Custody/CustodyHosting.cs:34-56` |
| 15 | The client release workflow uses `secrets.*` in a step `if` in two places, which GitHub does not allow. The second place is a copy of the macOS signing step inside the mobile job. | `.github/workflows/_release-clients.yaml:59`, `:253-292` |
| 16 | The packaging dry run covers five platforms and not `linux-arm64`. The self-hosted switch matches every runner whose name starts with `ubuntu-`, which includes the arm runner. | `.github/workflows/_ci-dotnet.yaml:299`; `.github/workflows/_release-clients.yaml:32,40` |
| 17 | CI runs on pushes to `master` and pull requests to `master`, on Linux runners only. | `.github/workflows/ci.yaml:3-7` |
| 18 | The mesh library is bound by plain `LibraryImport` with no resolver, so it loads from beside the kernel. The mesh project copies it to the publish output when the file exists. The packager stages a second copy under `runtime/bin`, and the strict check looks only there. The strict check also demands `pgrust` or `postgres`. | `software/intochat/mesh/Runtime/Mesh/Transport/IntoChatNetInterop.cs:11-14`; `software/intochat/mesh/IntoChat.Software.Mesh.csproj:38-54`; `tools/IntoChat.Release/Distribution/OsBundleStage.cs:116-133`; `tools/IntoChat.Release/Distribution/MsixDistributionPackager.cs:54-85` |
| 19 | The nightly job runs a namespace filter with `--ignore-exit-code 8`. The folder it targets holds 974 lines of helpers and no test. | `.github/workflows/nightly-e2e.yaml:47-48`; `tests/IntoChat.Tests.E2E/Browser/**` (no `[Fact]` or `[Theory]`) |
| 20 | The updater asks for pre-releases only when the channel is not `stable`, and `stable` is the default. A release event runs the container and package jobs whatever kind of release it is. | `os/IntoChat.OS/Updates/VelopackAppUpdater.cs:23,56-57,121-122`; `.github/workflows/release.yaml:56-86,104-135`; `.github/workflows/_release-containers.yaml:156`; `.github/workflows/_release-packages.yaml:135` |
| 21 | The update endpoints are anonymous on this branch. | `os/IntoChat.Kernel/Hosting/AppUpdaterHosting.cs:23` |
| 22 | Three Settings strings and one winget comment say "signed". The signer returns quietly when no identity is configured. | `software/intochat/settings/Internal/Panes/GeneralSettingsScreen.cs:120,271,273`; `eng/release/winget/IntoChat.yaml:3`; `tools/IntoChat.Release/Distribution/DesktopDistributionPackager.PlatformSigners.cs:42-43` |
| 23 | The Swift supervisor looks for a binary named `IntoChat.OS.Kernel`. The packager writes `IntoChat.Kernel`. | `ui/macos/Runner/KernelSupervisor.swift:19,164`; `tools/IntoChat.Release/Distribution/OsBundleLaunchers.cs:58` |
| 24 | The supervisor probes the kernel's health on the URL it was given, with a client that allows loopback only. It returns 0 when the kernel binary is missing or the lock is held. It gives the presence token only to Flutter. | `os/IntoChat.OS/Program.cs:53-62,76,161,189-201,212-213,336-364` |
| 25 | The only single-instance lock is in the supervisor. A bare kernel has none. | `os/IntoChat.OS/Program.cs:58`; `os/IntoChat.OS/Supervisor/PlatformIntegration.cs:42-54` |
| 26 | The grain state serializer picks Orleans binary or JSON per type by whether a codec exists. About 91 files declare persistent state. | `sdk/IntoChat.Sdk.Orleans/Serialization/HybridOrleansGrainStorageSerializer.cs:16-24` |
| 27 | In CI every end-to-end test gets a Postgres database from the harness. The restart test pins Postgres. | `.github/workflows/_ci-dotnet.yaml:142,179`; `tests/IntoChat.Tests.E2E/Support/KernelProcessHarness.cs:541-572`; `tests/IntoChat.Tests.E2E/Kernel/KernelFullSystemDurabilityFacts.cs:24-31` |
| 28 | The vector index is a dictionary when no Postgres data source is registered, and it and the link graph are singletons. Vectors are 256-D. | `software/intochat/memory/Internal/PgVectorHybridStore.cs:18-45`; `software/intochat/memory/MemorySoftware.cs:52-57` |
| 29 | The frozen kernel is 13 files and 539 lines with two Orleans package references, last changed 2026-12-25. Documents say 11 files, 307 lines, no dependencies. No `*.Contracts` project exists. No `Entity<TState>` class exists; the base class is `Neuron<TState>`. | `git ls-files framework/src/DigitalBrain`; `framework/src/DigitalBrain/*.csproj:11-12`; `AGENTS.md:15,28`; `framework/src/DigitalBrain.Runtime.Orleans/Neuron.cs:204` |
| 30 | The launch checklist names a script and a winget file that do not exist under those names. | `docs/guides/launch-checklist.md:6,13`; `eng/release/winget/IntoChat.yaml` |
| 31 | `mac-optimizations` is 15 commits ahead of `master` and 0 behind: 230 files, 14,578 added lines, 15 files under `ui/macos`. A second session committed to it during this pass. | `git rev-list --left-right --count master...mac-optimizations`; `git diff --shortstat master..mac-optimizations` |
| 32 | `master` is red for three formatting errors in one file. The branch carries the same lines. | Designer's reading of the failed CI log; `software/intochat/settings/Internal/Panes/OnboardingViewBuilder.cs` |
| 33 | 44 agent pull requests are open, seven of them security fixes. 20 touch no file the branch touches. All were opened on 2026-12-30, so their green checks are older than the lint failure on `master`. | Designer's listing, not checked again |
| 34 | The Spark unit starts the bare kernel with `Type=simple` and `Restart=on-failure`, pins the update channel, sets `INTOCHAT_HOME` and not `IntoChatOS__Home`, and switches the Postgres package off. | `eng/spark/intochat-spark.service:7,13,14,17,19,26` |
| 35 | The kernel tarball job publishes the linux-x64 and the linux-arm64 kernel with `dotnet publish` on one x64 runner and has no cargo step. The mesh project copies the native library from the build host's `target/release` folder, whatever runtime is being published. | `.github/workflows/_release-packages.yaml:27,37-49`; `software/intochat/mesh/IntoChat.Software.Mesh.csproj:39-53` |
| 36 | In the packages workflow one job, which runs only when a tag exists, both attaches the kernel tarballs to the release and pushes the NuGet packages. The release gate gives a version, a tag and a commit, and nothing that says "pre-release". | `.github/workflows/_release-packages.yaml:83,122,135`; `.github/actions/release-gate/action.yaml:10-19` |
| 37 | The kernel container image sets cloud topology. | `os/IntoChat.Kernel/Dockerfile:75,97` |
| 38 | The backup derives its key with PBKDF2 at 100,000 iterations. The vault seals each value under the machine's root key with the brain id in the sealing context, and the one method that returns clear values is reserved for the secret redactor. | `software/intochat/settings/Internal/Storage/BackupExportWorker.cs:191,248`; `os/IntoChat.OS/Custody/Identity/Vault/VaultNeuron.cs:43-51,105-118` |
| 39 | Graph files are kept under `<home>/state/graphs`. | `software/relatedb/relate/Internal/RelateNativeStore.cs:343-354` |

## Approach

The order is trunk, then durable state, then release, then documents.

**Trunk (A1 to A5).** Stop sharing the working tree. Fix lint on `master`. Merge the security and CI pull requests that touch no branch file. Bring `master` into `mac-optimizations`, repair the release workflow in it, build real packages from it once, then land it by pull request. Hand the overlapping pull requests to the workstreams that own those files.

**Durable state (A6 to A8, A12).** DESIGN.md 6.1 settles the engine: an in-process SQLite store on every device, desktops and the cluster's kernel. The Postgres provider stays for anyone who supplies a connection string. Memory storage is used only on explicit request; otherwise the kernel refuses to start and says why. This reverses the 2026-12-30 commit and narrows a founders' decision of 2026-10-17, so it is owner decision 1.

Why SQLite in the kernel and not a bundled Postgres-wire process: because it runs inside the kernel, every way of starting the kernel becomes durable at once (packaged desktop, bare kernel under systemd, dev run, tests). There is nothing to bundle, supervise, sign or secure. The other path needs a fetch step per target, pinned checksums, a packaging check, signing of nested binaries, a fix for bare-kernel starts, a replacement for trust authentication with a fixed password on a loopback port, and it leaves the only copy of each user's data in an engine whose own README calls it a beta (public source: the pgrust repository README, read by the designer).

Around the engine, four things are needed whichever engine is used: no silent memory fallback; one home folder resolved once; the memory indexes rebuilt from the ledger; a backup that reads the right folders and can be restored.

**Release (A10, A11, A13, A16a, A16).** Build the native mesh library in the release jobs, for the four desktop packages and for the two Linux kernel tarballs, and fail packaging without it. Remove the word "signed" until signing is real. Cut a first pre-release at the end of M1 on a preview channel (A16a); the cluster installs from it. Replace the nightly job that runs no test with a package-and-boot rehearsal on the four desktop targets and the kernel tarballs, and run the same boot check in every real release. Cut a second pre-release in M4 and update two Macs in place (A16).

**Documents (A15).** One pass at the end, which takes the corrections every workstream sends (DESIGN.md 6.9). Two exceptions: E1 writes ADR-0009 and its row in `docs/adr/README.md`, and F5 rewrites its own benchmark report.

**What this blocks.**

- A1 to A4 block everyone: all branches are cut from `master` after `mac-optimizations` lands.
- A6 blocks apps, memory, knowledge, sharing and cluster work: chats, settings and everything else that lives in grain state need it.
- A7 and A7a block E2: the key store and the brain folder sit under the one home, and E2's move of file-level items follows A7a's move. A7 also blocks the mesh file stores, the cluster install (F18), the file-backed peer store (E2a, DESIGN.md 6.5) and backup.
- A6, A7, A10, the wording half of A13 and E2 block A16a. No pre-release is cut before all of them are merged, so the first build that keeps data already has its own brain id (DESIGN.md 6.2).
- A10 blocks any networking feature from reaching a real install, and blocks F15 on the cluster: the linux-arm64 kernel tarball must hold the mesh library.
- A16a blocks F18, which installs the cluster's kernel from that pre-release.
- A11 blocks the final release and gives every workstream a packaged build to test on.
- A12 blocks workstream H.
- A8, A14, A15 and the signing half of A13 block nobody.

## In scope / Not in scope

**In scope**

- Grain state durable by default on every start path; memory storage only on explicit request; a refusal to start otherwise, which a person can see.
- A storage probe at start, one kernel per home, the storage status contract that the Settings Storage pane reads, and rules for state that now outlives a release.
- One home folder and one resolver; a one-time move for homes in an old location.
- The memory link graph and vector index rebuilt from the memory ledger (after C-A4, C-A5 and D9).
- Backup: the right CAS folder, no 256-file cap, a chunked archive written as a stream, the SQLite grain database, graph files, the brain key and the publisher key, vault values re-wrapped under a passphrase, a key from a passphrase, an offline restore (DESIGN.md 6.12).
- Release workflow repair; `linux-arm64` in the dry run; the native mesh library built and required for all four desktop targets and for the two Linux kernel tarballs.
- A first pre-release at the end of M1 on a preview channel, and a second in M4.
- A boot check in every release and a nightly rehearsal, replacing the nightly browser job. The check includes that each desktop bundle holds the four font families.
- Removing "signed" claims; using macOS signing once credentials exist.
- Landing `mac-optimizations`; merging the security and CI pull requests; a verdict for each open agent pull request.
- One session per working tree.
- One pass of document corrections, including those every other workstream sends.

**Not in scope**

- The Spark unit file, its environment file, its runbook and the personal defaults in the Spark package. Workstream F owns them (F18, and F16 for the neutral defaults); A9 is folded into F18 (DESIGN.md 6.9).
- Kernel HTTP security beyond the pull requests merged in A3: loopback trust, the person-only check, LAN bind, pairing, relays, discovery. Workstream E, steps E4a and E4b (DESIGN.md 6.9).
- The device id, the key store and the unique brain id. Workstream E, step E2, in M1 (DESIGN.md 6.2). There are no rows keyed `owner` to migrate, because E2 lands before the first build that keeps data.
- A supervisor or a self-update on the cluster. The head box runs the bare kernel from the linux-arm64 kernel tarball and is updated by F18's pinned script, which a person runs (DESIGN.md 6.13).
- Sending a backup to the cluster's kernel, quotas, listing and pulling it from another machine, choosing where backups go, and deleting a backup held on another machine. Workstream H.
- A restore screen in the app. Restore is an offline command (A12); the Settings backup row shows the command to run (DESIGN.md 6.12).
- A Windows installer rule for inbound UDP. E6 writes a note in `docs/guides/getting-started.md`; there is no installer rule in this iteration and no step for one in this file.
- Wiring chat episodes into memory. Workstream C, step C-A4. The default embedding model and a stable fallback. Workstream C, step C-A5.
- Owning `ui/macos/Runner`. Workstream B owns the macOS runner. A14 is one pull request there, made by this workstream, reviewed by the owner of B8 and landed after B8's pull request 1 (DESIGN.md 6.9).
- Multi-silo Orleans or a cluster of kernels across the two boxes. A home folder shared between two boxes over a network file system.
- Backup and restore of a Postgres database. Postgres users back up with their own tools, and Settings says so.
- Changing the 256-D vector size; adding a vector table under SQLite.
- Windows code signing, MSIX, Android and iOS signing, store uploads.
- New browser end-to-end tests.
- Any change to `framework/src`.

## Steps

**Count: 20 steps (3 S, 11 M, 6 L).** A9 is a pointer and A9a was dropped; neither is counted. A12 counts once, as L (12a is M, 12b is L). A13 counts as S (its signing half is M and waits for credentials). The second reconciliation pass added no step to this file, dropped none and changed no size: A6a, A11 and A12 each gained work inside the size they had. S, M and L are sizes for planning, not promises; the one week in A5 is a limit for a hand-over and not the size of a step.

Step numbers are the ones DESIGN.md uses. Steps with a letter (A6a, A6b, A6c, A7a) were added because of the review; A16a was added by the first reconciliation pass, and A9a, which the review had added, was dropped by it. The subsections are in number order. The build order differs from the number order in four places: A3 is split around A4; A10 and the wording half of A13 are built before A8, A11 and A12; A16a is built at the end of M1, long before A16; A15 is built last, with A16.

| Step | Title | Size | Milestone |
| :--- | :--- | :--- | :--- |
| A1 | One session per working tree | S | M0 |
| A2 | Make `master` green | S | M0 |
| A3 | Merge the security and CI fixes | M | M0 |
| A4 | Land `mac-optimizations`, release workflow repaired, packages built once | L | M0 |
| A5 | A verdict for every remaining agent pull request | M | M1 |
| A6 | Durable grain state by default, never silent memory | L | M1 |
| A6a | Storage probe, one kernel per home, a failure a person can see, the storage status contract | M | M1 |
| A6b | Rules for state that outlives a release | M | M1 |
| A6c | The shipped default is the tested default | M | M1 |
| A7 | One home folder | L | M1 |
| A7a | Move homes that sit in an old location | M | M1 |
| A8 | Memory graph and vector index rebuilt from the ledger | M | M2 |
| A9 | Spark unit that keeps its state | pointer to F18, not counted | M2 |
| A9a | Supervisor health probe with a wildcard bind | dropped, not counted | none |
| A10 | Native mesh library in every desktop package and in the kernel tarballs | M | M1 |
| A11 | Boot check in every release and a nightly rehearsal | L | M2 |
| A12 | A backup that can be restored (12a M, 12b L) | L | M2 |
| A13 | Stop saying "signed"; sign on macOS when credentials exist | S, then M | M1 (wording) |
| A14 | One kernel launcher on macOS (made by A, reviewed by B8's owner) | M | M2 |
| A15 | Document corrections, one pass | M | M4 |
| A16 | Second pre-release and a real upgrade proof | L | M4 |
| A16a | First pre-release, on a preview channel | M | M1 |

### A1. One session per working tree

**What.** Stop committing to `mac-optimizations` from more than one session. The other live session commits or parks its work on its own branch. From then on each workstream works in its own git worktree on its own branch cut from `master`, and `mac-optimizations` takes only fixes for its own pull request.

**Reuse.** `git worktree`. Branch protection on `master` (one required check, `ci`, and no required approvals, per the designer's listing).

**Files.** No repository files.

**Done when.** `git status` is clean on `mac-optimizations`; any parked work is on a named branch; no two sessions share a working directory; the owner has confirmed the other session has stopped or moved.

**Size.** S.

**Depends on.** Owner decision 10.

### A2. Make `master` green

**What.** One small pull request to `master` that fixes the three formatting errors that fail the lint job in `software/intochat/settings/Internal/Panes/OnboardingViewBuilder.cs`. Merge agent pull request #1109 (stop cancelling CI runs on `master`) and #1148 (port allocation in end-to-end tests). After this lands, every open agent pull request needs a CI re-run, because their green checks date from 2026-12-30.

**Reuse.** `dotnet format whitespace` (the gate in `AGENTS.md` section 4). Pull requests #1109 and #1148 as they are.

**Files.** `software/intochat/settings/Internal/Panes/OnboardingViewBuilder.cs`; `.github/workflows/ci.yaml` and `.github/workflows/codeql.yaml` (through #1109).

**Done when.** The `ci` run on the head of `master` is green.

**Size.** S.

**Depends on.** Nothing.

### A3. Merge the security and CI fixes

**What.** In two parts.

- Part 1, before A4. Re-run CI on each, then merge in this order: #1119 (authentication on `/api/os/updates`), #1126 (sandbox enrol key, fail closed), #1136 (Roslyn and PE allow-lists), #1117 (assembly admission through the PE verifier), #1111 (release gate checks CI), #1110, #1108.
- Part 2, after A4. Rebase and merge the three security pull requests that overlap the branch by one or two files: #1131 (mesh call signalling authentication), #1125 (marketplace bundle verification), #1128 (file read range clamp).

A person reads the diffs of #1126, #1136 and #1117 before they merge. They change behaviour to fail closed, `master` requires no approval, and CI is Linux only, so a break in sandbox or package loading on a desktop would turn no check red.

Nothing is added to #1119. It already changes `eng/verify-macos-update.sh` (eight lines: basic credentials from the environment, `curl -u`), `os/IntoChat.Kernel/Hosting/AppUpdaterHosting.cs` (an authorization requirement) and adds 222 lines of tests. This was read from the pull request's branch.

Kernel HTTP security beyond these pull requests belongs to workstream E, steps E4a and E4b (DESIGN.md 6.9).

**Reuse.** The open pull requests themselves. The basic bootstrap credential that already exists on the branch: `os/IntoChat.OS/Custody/Identity/Accounts/IdentityHosting.cs:45-49`. The loopback and presence-proof filter as the pattern for owner-only routes: `os/IntoChat.OS/Boot/RuntimeShutdownEndpoints.cs:11-28`.

**Files.** The files of the listed pull requests. `os/IntoChat.Kernel/Hosting/AppUpdaterHosting.cs:20-37`; `eng/verify-macos-update.sh:51-64`; `.github/actions/release-gate/action.yaml`.

**Done when.** All ten pull requests are merged with a green `ci` run that is newer than A2. A test shows that an anonymous POST to `/api/os/updates/apply` is refused. Each of #1126, #1136 and #1117 carries a comment from a named person who read the diff. `master` is green.

**Size.** M.

**Depends on.** A2. Part 2 depends on A4.

### A4. Land `mac-optimizations`, release workflow repaired, packages built once

**What.**

1. Bring `master` into the branch after A2 and part 1 of A3, so the branch has the lint fix. The branch is then no longer a plain fast-forward; conflicts are possible and are resolved in the branch.
2. Repair `.github/workflows/_release-clients.yaml`. `secrets.*` may not be used in a step `if`: move the presence test to a job-level `env` value and test `env` in the step. Delete lines 253-292, a copy of the macOS signing step inside the mobile job, which can never run.
3. Change the self-hosted switch so it matches `ubuntu-24.04` exactly. Today it matches every name that starts with `ubuntu-`, which would send the `linux-arm64` job to an x64 self-hosted runner when the repository variable is on.
4. Add `linux-arm64` to the packaging dry-run loop.
5. Fix what the first CI run on these commits reports.
6. Before merging, start `.github/workflows/release.yaml` by hand on the branch ref with `skip_containers` and `skip_mobile` set and no tag. `skip_packages` is **not** set: the packages job builds the two Linux kernel tarballs, and the cluster will run one of them. With no tag the gate leaves the tag empty, so the job that attaches and pushes is skipped, nothing is published and the cloud repository is not triggered. All four `package-desktop` jobs and the `build-packages` job must be green. This is the first time these 230 files are built for macOS, Windows and Linux arm64.
7. Open the pull request to `master` and merge it.

**Reuse.** The `actionlint` job: `.github/workflows/ci.yaml:108-124`. The manual dispatch inputs: `.github/workflows/release.yaml:6-31`. The gate's empty-tag path: `.github/actions/release-gate/action.yaml:33-48`. Publishing skipped on an empty tag: `.github/workflows/_release-clients.yaml:141` for the desktop packages and `.github/workflows/_release-packages.yaml:83` for the tarballs and NuGet packages. The tarball build: `.github/workflows/_release-packages.yaml:37-49`. `linux-arm64` as a known platform: `tools/IntoChat.Release/Release/ClientPlatformTargets.cs:38`.

**Files.** `.github/workflows/_release-clients.yaml:32,58-97,253-292`; `.github/workflows/_ci-dotnet.yaml:299`; whatever the first CI and package runs show to be broken.

**Done when.** The pull request is green, including `lint-workflows` and the packaging dry run for six platforms. A manual run of `.github/workflows/release.yaml` on the branch ref, with the packages job not skipped, shows four green `package-desktop` jobs and a green `build-packages` job with both kernel tarballs among its artifacts; the run is linked in the pull request. The pull request is merged. A push no longer produces a failed `_release-clients` run. `master` contains the branch head (at least `c12f420992`).

**Size.** L (was M). The lint failure is on the branch too, and no macOS or Windows build of these files has ever run.

**Depends on.** A1, A2, part 1 of A3.

### A5. A verdict for every remaining agent pull request

**What.** For each pull request left after A2 and A3:

- **Merge now**, after a CI re-run, if it touches no branch file and is green: #1113, #1115, #1123, #1114, #1124, #1133, #1134, #1135, #1144, and #1139 and #1147 once their failing check is understood.
- **Hand over** to the workstream that owns the files, with a date one week out. If nobody picks it up by then, close it with a one-line reason. Chat (#1120, #1130, #1132, #1141, #1142), settings (#1140, #1149) and assistant (#1116) go to workstream C. Calls (#1129, #1137, #1145) and files (#1122) go to workstream D. UI controls and tests (#1112, #1118, #1151, #1152, #1127, #1138, #1143, #1146) go to workstream B. Rust CI (#1121) goes to workstream E, which reviews its Rust source change; A10 does not wait for it.
- **Close** the rest with a one-line reason.

#1133 and #1143 edit the two memory files A8 touches; they are decided before A8 starts. #1138 may already delete the browser helpers A11 deletes.

This step must not hold up A6 or A7.

**Reuse.** The overlap list computed with `git diff --name-only master..mac-optimizations`.

**Files.** No files of this workstream. One tracking issue in the current GitHub milestone.

**Done when.** Every open agent pull request is merged, closed, or assigned to a workstream with a date. The count of pull requests with no owner is zero.

**Size.** M.

**Depends on.** A4. Owner decision 5.

### A6. Durable grain state by default, never silent memory

**What.**

1. **Restore the SQLite store.** Take the grain store, the reminder table and the provider from history and register the provider again at priority 50, below Postgres (100), so a connection string still selects Postgres. Two changes to the restored code:
   - replace `silo.UseLocalhostClustering()` with `silo.UseDynamicLocalhostClustering(configuration)`, as every current provider does. With the old fixed ports two kernels on one machine would collide;
   - take the home from the registered home singleton (A7), not from the old hand-written fallback chain in `ResolveDatabasePath`. The explicit `IntoChatOS:Software:sqlite:sqlite:DatabasePath` setting stays.
   The database file is `<home>/state/orleans.db`. The provider keeps refusing cloud topology, as the old one did.
2. **Remove the silent fallback in desktop and cluster builds.** Memory storage is chosen only when `IntoChatOS:Storage:UseInMemory=true` or the home is in amnesic mode. If no durable provider can configure, the kernel exits with a dedicated storage exit code and one clear line. This holds for every topology except `cloud` (item 6).
3. **One status record.** At selection time register one small record: engine, location, durable yes or no. Use it for the startup log, for the Settings Storage pane, and for the owner-only `/runtime/status` route. A6a publishes this record as the storage status contract, and from then on the pane takes its status text from that contract and from nowhere else (DESIGN.md 6.9). `/health` stays a status code: it gains a `storage` health check and shows neither engine nor path, because the cluster's kernel serves `/health` to the LAN without authentication. The guess that prints the pgrust label is deleted.
4. **Restart test.** Restore the SQLite form of the kernel restart test so it runs with no services on any operating system. The Postgres form stays in the integration job.
5. **New in, old out.** Delete the sidecar launcher that never shipped, the in-kernel `LocalPostgresHost` with its registration, option fields and specs, the two fetch scripts, the packager's Postgres staging, and the `pgrust` or `postgres` entry in the strict bundle check. Update the architecture facts that pin the old state. The Aspire development host's optional database containers stay; the facts that mention them change only if a container is removed.
6. **Container images keep today's behaviour (DESIGN.md 6.13).** The private cloud repository was not available and nobody has answered for it. A kernel role there that relies on the silent fallback would stop starting if the refusal applied to it. So under `cloud` topology, which the kernel container image sets, the selection stays as it is today, and the kernel writes one warning line when it ends up on memory storage. Desktop packages and the kernel tarballs do not run under `cloud` topology and get the refusal. Turning the refusal on for container images waits for the cloud owner and blocks no merge and no milestone. The restored SQLite provider refuses `cloud` topology, as the old one did, so a developer who sets that topology on a desktop gets today's behaviour and the warning line.

If the owner chooses the bundled Postgres-wire process instead (decision 1), items 2, 3, 4 and 6 and steps A6a to A6c still apply; items 1 and 5 are replaced by the work listed under Risks.

**Reuse.**
- `git show 7351754f71^:software/sqlite/sqlite/Internal/SqliteGrainStorage.cs` (194 lines), and at the same commit `software/sqlite/sqlite/Internal/SqliteOrleansStorageProvider.cs` (121) and `software/sqlite/sqlite/Internal/SqliteReminderTable.cs` (178).
- The twin that stays: `software/postgres/postgres/Internal/PostgresOrleansStorageProvider.cs:14-76`.
- The selection point: `os/IntoChat.Kernel/Hosting/RuntimeHostStorageConfiguration.cs:25-40`.
- Dynamic ports: `sdk/IntoChat.Sdk.Orleans/LoopbackOrleansPorts.cs:22`.
- The memory provider that remains for explicit use: `software/microsoft/orleans/IOrleansStorageProvider.cs:10-28`.
- Amnesic mode: `sdk/IntoChat.Sdk.Sandbox/Hosting/SovereignHome.cs:57-71,112-123`.
- The owner-only status route: `os/IntoChat.OS/Boot/RuntimeShutdownEndpoints.cs:32-40,82-83`.
- Health checks: `os/IntoChat.OS/Boot/RuntimeHostDefaults.cs:43-56`.
- The topology names and the cloud topology set by the image: `sdk/IntoChat/Software/IntoChatOSNames.cs:16-20,54-55`; `os/IntoChat.Kernel/Dockerfile:75,97`.
- The restart test: `tests/IntoChat.Tests.E2E/Kernel/KernelFullSystemDurabilityFacts.cs:18-35`.

**Files.**
- Restore and change: `software/sqlite/sqlite/Internal/*`; `software/sqlite/sqlite/SqliteSoftware.cs:49-55`.
- Change: `os/IntoChat.Kernel/Hosting/RuntimeHostStorageConfiguration.cs`; `os/IntoChat.OS/Boot/RuntimeShutdownEndpoints.cs`; `os/IntoChat.OS/Boot/RuntimeHostDefaults.cs`; `software/intochat/settings/Internal/Storage/BackupExportWorker.cs:280-299`; `software/intochat/settings/Internal/SettingsScreen.cs:622-626`.
- Delete: `os/IntoChat.OS/Supervisor/LocalPostgresSidecar.cs`; `os/IntoChat.OS/Program.cs:102,147,166-171`; `software/postgres/postgres/Internal/LocalPostgresHost.cs`; `software/postgres/postgres/PostgresSoftware.cs:53-54`; the `LocalPostgresHost` fields in `software/postgres/postgres/Contracts/PostgresModuleOptions.cs`; the `LocalPostgresHost` scenarios in `software/postgres/postgres/Specs/PgRustAndPostgresPgVectorSteps.cs`; `eng/release/fetch-postgres-runtime.sh` and `eng/release/fetch-postgres-runtime.ps1`; `tools/IntoChat.Release/Distribution/OsBundleStage.cs:6,95,98-114`; `tools/IntoChat.Release/Distribution/MsixDistributionPackager.cs:72-78`.
- Architecture facts: `tests/IntoChat.Architecture.Tests.Unit/WaveBPersistenceAndVectorRatchetFacts.cs:46-53` (requires `software/postgres/postgres/Internal/LocalPostgresHost.cs`) and `:105-116` (pins the SQLite deletion, to be turned round); check `:55-65` and `tests/IntoChat.Tests.Unit/Hosting/BrainDatabaseAppHostFacts.cs:34-44`.
- `software/postgres/postgres/Internal/PostgresContributors.cs` and the SQLite contributors were being edited by the other session; A1 comes first.

**Done when.**
- A test starts the kernel with an empty home and no storage settings, writes a chat message and a setting, kills the process, starts it again and reads both back. The test needs no service and runs on any operating system.
- With the SQLite package disabled and no connection string, the kernel exits non-zero with the storage exit code and one line that names the reason.
- With `IntoChatOS:Topology=cloud` and no provider that can configure, the kernel starts on memory storage as it does today and writes one warning line. A test pins this, with a comment that it waits for the cloud owner.
- Two kernels started on one machine with two different homes both come up.
- `/health` answers with a status only and includes the `storage` check. `/runtime/status` and the Settings Storage pane show the engine in use and its file path. No engine name or path appears in the anonymous `/health` answer.
- On a machine with no connection string, Settings no longer shows the pgrust label.
- The architecture tests and the Native AOT publish job are green.

**Size.** L (was M). The reviewer's correction counted the probe, lock and visible failure, which are now A6a; A6 and A6a together are the L.

**Depends on.** A4. Owner decisions 1 and 5. It does not wait for the cloud repository (item 6).

### A6a. Storage probe, one kernel per home, a failure a person can see, the storage status contract

Added by the review. Without it "refuses to start and says why" is provable only for a missing setting, and on a desktop the refusal is a line in a log file. The second reconciliation pass added item 4: workstream C owns the Storage pane, and this step is where workstream A gives it true text (DESIGN.md 6.9).

**What.**

1. **Probe before the silo starts.** Open the database file, set write-ahead logging, write a row and read it back. On failure (home not writable, disk full, file corrupt or locked) exit with the storage exit code and one line. The `storage` health check from A6 reports the probe's result.
2. **One kernel per home.** When the SQLite provider is selected, the kernel takes an exclusive lock file in `<home>/run`. If the lock is held, the kernel exits with one clear line. The supervisor's lock does not cover a bare kernel, and a bare kernel is what F18 starts on the cluster's head box; there the line lands in the systemd journal.
3. **A visible failure.** When the kernel exits with the storage exit code, the supervisor tells the person: a native message on a desktop, and a line on standard error plus a non-zero exit in headless mode. No such facility exists in the supervisor today. A new hand-built Flutter screen is not allowed (`AGENTS.md` section 2, rule 4); if the shell already has a "kernel unreachable" state, starting the shell in that state with the reason is acceptable and is agreed with the owner of B8, workstream B's shell step.
4. **The storage status contract.** The status record from A6 is published as one small read-only contract in `sdk/IntoChat.Sdk.Storage`, which the kernel and the Settings package both reference. It carries the engine, the location, durable yes or no, the probe's result, and the status text itself: one plain line for the state in use and one for a failure. A6b adds the count of quarantined rows. The Storage pane shows that text and composes none of its own, so no other file can put an engine label there. Workstream C owns the Storage pane. This workstream makes its own row edits in it, through C-S1's pane structure: the storage status rows here, and the backup row in A12. Workstream H adds its backup row the same way. C's lane reviews each of those edits and writes no storage wording itself.

**Reuse.** The lock-file pattern: `os/IntoChat.OS/Supervisor/PlatformIntegration.cs:42-54`. The place where the supervisor sees a failed start: `os/IntoChat.OS/Program.cs:189-201`. The lazy initialisation in the old `SqliteGrainStorage` as the code to call early. Health check registration: `os/IntoChat.OS/Boot/RuntimeHostDefaults.cs:43-45`. The project both sides reference: `os/IntoChat.Kernel/IntoChat.Kernel.csproj:77` and `software/intochat/settings/IntoChat.Software.Settings.csproj:28`. Where the pane builds its engine text today: `software/intochat/settings/Internal/SettingsScreen.cs:622-626`.

**Files.** `software/sqlite/sqlite/Internal/*`; `os/IntoChat.Kernel/Hosting/RuntimeHostStorageConfiguration.cs`; `os/IntoChat.OS/Program.cs`; `os/IntoChat.OS/Supervisor/PlatformIntegration.cs`; `sdk/IntoChat.Sdk.Storage/` (the contract); `software/intochat/settings/Internal/SettingsScreen.cs` (the storage status rows; reviewed by C's lane).

**Done when.**
- A test with a read-only home: the kernel exits non-zero with the storage exit code before it reports healthy, and the line names the path.
- A test starts a second kernel on the same home: the second exits with a line that names the lock, and the first keeps serving.
- A unit fact: the supervisor maps the storage exit code to the visible failure path, and in headless mode returns non-zero.
- A person starts the packaged desktop app with a home that cannot be written and sees a message, not a window that never opens. This needs a person; a screenshot goes in the pull request.
- A spec of the Settings package shows the Storage pane's status text equal to the contract's text in three cases: the SQLite store, Postgres by connection string, and memory storage on explicit request. A search of the Settings package finds no engine label outside the contract; its output is in the pull request.

**Size.** M. Part of the L counted under A6. The contract is the A6 record under a stated name, with two lines of text, so the size does not change.

**Depends on.** A6. C-S1 (M1) for the pane structure. If C-S1 has not merged when this step is ready, the row edit is made in the rows that exist and C-S1 carries it over; C's lane reviews it either way.

### A6b. Rules for state that outlives a release

Added by the review. Once state survives a restart it also survives an update, and the serializer chooses its format per type.

**What.**

1. **An architecture fact over persisted state types.** It records, for each type used as persistent state, whether it has a generated codec. A type may not move between the binary and the JSON form without a migration. `[Id]` numbers on state types may not change or be reused.
2. **A defined answer to a row that cannot be read.** The SQLite store moves the unreadable bytes to a quarantine table, writes one log line with the grain id and type, and lets the grain activate with empty state. The grain does not crash in a loop, and the original bytes are not overwritten. The status record shows the count of quarantined rows.
3. **No row migration.** E2 gives each new home its own brain id in M1, before the first build that keeps data is cut (A16a). So no durable row is keyed `owner`, E2 moves file-level items only, and this store needs no way to move a brain's rows to a new id (DESIGN.md 6.2). The quarantine table is for unreadable rows only. The count in item 2 is also a field of A6a's storage status contract.

The Postgres grain storage is not changed (see "Calls the designer made"); the fact in item 1 covers its types too.

**Reuse.** `sdk/IntoChat.Sdk.Orleans/Serialization/HybridOrleansGrainStorageSerializer.cs:16-24`. The read path of the restored `SqliteGrainStorage`. The read site in the twin, for comparison: `software/postgres/postgres/Internal/PostgresGrainStorage.cs:51`. The architecture test project: `tests/IntoChat.Architecture.Tests.Unit/`.

**Files.** `software/sqlite/sqlite/Internal/SqliteGrainStorage.cs`; a new fact file under `tests/IntoChat.Architecture.Tests.Unit/`; the status record from A6.

**Done when.**
- The fact fails on a trial change that adds a codec to an existing state type, and on a trial change that renumbers an `[Id]`. Both trials are linked in the pull request and then dropped.
- A spec writes a row, corrupts it and activates the grain: the grain activates, the bad bytes are in the quarantine table, one log line names the grain, and the status record shows one quarantined row.

**Size.** M.

**Depends on.** A6.

### A6c. The shipped default is the tested default

Added by the review. After A6 only the one restored test would run on SQLite, because CI hands every end-to-end test a Postgres database.

**What.** Change the end-to-end job so the harness does not get a Postgres connection by default; the kernel under test then uses the SQLite store. Keep one or two named tests on Postgres, the restart test among them, so the provider that stays is still exercised.

**Reuse.** `.github/workflows/_ci-dotnet.yaml:142,179`; `tests/IntoChat.Tests.E2E/Support/KernelProcessHarness.cs:541-572`; `tests/IntoChat.Tests.E2E/Kernel/KernelFullSystemDurabilityFacts.cs:24-31`.

**Files.** `.github/workflows/_ci-dotnet.yaml`; `tests/IntoChat.Tests.E2E/Support/KernelProcessHarness.cs`; the tests chosen to stay on Postgres.

**Done when.** In the `e2e-os` job the kernels under test report the SQLite engine in their status record, except in the named Postgres tests. Both groups are green on `master`.

**Size.** M. The size depends on how many tests fail on the first SQLite run; that is not known.

**Depends on.** A6, A6a.

### A7. One home folder

**What.**

1. **One resolver, one instance.** `SovereignHome` is the resolver. The production start path already registers it as a singleton. Register the same singleton inside `AddIntoChatRuntime`, which tests call, and make every site take the singleton. No site resolves the home for itself.
2. **The configuration key is not overwritten.** The raw value of `IntoChatOS:Home` stays as given. Several places recognise amnesic mode by comparing that raw value with a token; writing a path back would make them treat an amnesic home as a normal one and write the presence file and the vault to disk.
3. **Input order.** `IntoChatOS:Home`; else the `INTOCHAT_HOME` environment value, which is launcher input only; else one default.
4. **One default.** The default is the `.intochat` folder under the user profile, on every operating system. `/var/lib/intochat` is used only when it is configured. Today the kernel prefers it whenever the folder exists and the supervisor never does.
5. **The supervisor passes the home on.** It sets `IntoChatOS__Home` for the kernel and for the Flutter process, with the raw value, so the amnesic token survives. The shells already read that name.
6. **Replace the hand-written fallbacks** in `os`, `sdk`, `software` and `tools` with the singleton. The brain store default comes from it.
7. **An architecture fact.** The literal `INTOCHAT_HOME` may appear only in the launcher and the resolver. A path may be built from the literal `.intochat` only in the resolver. Deny-list registrations of that folder name are exempt.
8. **A stated limit.** Each device keeps its own local home. A home on a network file system shared by two boxes is not supported, because the SQLite write-ahead log is not safe there. The resolver does not detect this; F18's runbook states it.

**Reuse.** The resolver: `sdk/IntoChat.Sdk.Sandbox/Hosting/SovereignHome.cs:57-86,112-153`. The existing singleton registration: `os/IntoChat.OS/Boot/KernelBootstrapHosting.cs:25-40`. The test entry point: `os/IntoChat.Kernel/Hosting/RuntimeHostExtensions.cs:81-100`. Brain store options: `os/IntoChat.Kernel/Hosting/RuntimeHostExtensions.cs:252-257`. A site that already asks for the singleton first: `os/IntoChat.OS/Custody/Identity/Vault/VaultNeuron.cs:168`. Where the supervisor builds the two child environments: `os/IntoChat.OS/Program.cs:154-171,207-213`.

**Files.**
- `os`: `os/IntoChat.OS/Program.cs:34-35,154-171,207-213`; `os/IntoChat.OS/Boot/IntoChatLauncher.cs:89-90`; `os/IntoChat.OS/Provisioning/Software/SoftwareRegistry.cs:39`; `os/IntoChat.OS/Provisioning/Software/LocalSoftwareWebBundleHost.cs:67`; `os/IntoChat.OS/Provisioning/Execution/HostAccessNeuron.cs:225-232`; `os/IntoChat.OS/Custody/Host/Observability/LocalFlightRecorder.cs:115`; `os/IntoChat.OS/Custody/Host/Custody/BrainStoreOptions.cs:6-7`; `os/IntoChat.OS/Custody/Host/Custody/Stores/FileRootKeyStore.cs:69-75`; `os/IntoChat.OS/Custody/Host/Custody/CustodyHosting.cs:42-43`; `os/IntoChat.OS/Custody/Identity/Vault/VaultNeuron.cs:168-178`; `os/IntoChat.Kernel/Hosting/RuntimeHostExtensions.cs`.
- `sdk`: `sdk/IntoChat.Sdk.Sandbox/Hosting/SovereignHome.cs`; `sdk/IntoChat.Sdk.Cloud/Boot/PresenceFile.cs:19-32`; `sdk/IntoChat.Sdk.AI/Registry/SparkClusterStore.cs:37,58,63`.
- `software`: `software/relatedb/relate/Internal/RelateNativeStore.cs:343-351`; `software/intochat/settings/Internal/Storage/BackupExportWorker.cs:264-278`; `software/intochat/settings/Internal/SettingsScreen.cs:501,525,629`; `software/intochat/mesh/Runtime/Mesh/Mls/ZeroKnowledgeMailboxClient.cs:128-130`; `software/intochat/assistant/Internal/Provisioning/ResumableCasDownloader.cs:70-72`; `software/intochat/assistant/Internal/Provisioning/RuntimeBinaryProvisioner.cs:46-48`; `software/intochat/assistant/Internal/Providers/LocalLlamaCppRuntime.cs:40,50,323`; `software/intochat/perception/Internal/OnnxCpuSessionFactory.cs:35-43`; `software/intochat/data-studio/Internal/DataStudioScreen.cs:491`; `software/zaneris/passenger/PassengerSoftware.cs:52-55`; `software/artcraft/suite/ArtCraftSuiteSoftware.cs:126`, `software/artcraft/suite/Contracts/IArtCraftStudio.cs:289`, `software/artcraft/suite/Internal/ArtCraftBundleProvisioner.cs:502`.
- `tools` and scripts: `tools/IntoChat.Release/Distribution/MsixDistributionPackager.cs:129`; `eng/verify-macos-update.sh:51`.
- Readers that stay as they are: `ui/lib/runtime/transport/env_io.dart:12`; `ui/macos/Runner/KernelSupervisor.swift:32-37`.
- A new fact under `tests/IntoChat.Architecture.Tests.Unit/`.

**Done when.**
- A test sets only `INTOCHAT_HOME` to a temporary folder, boots the kernel, stores a secret, a memory, a chat and a CAS blob, and finds the vault, CAS, mesh store, graphs, grain database and backups under that folder, and nothing new under the default home. The root key is under the home on Linux, in a DPAPI blob under the home on Windows, and in the Keychain on macOS.
- The same check through `IntoChat.OS --headless`: the kernel's environment holds `IntoChatOS__Home`. A unit fact shows the Flutter start information holds it too.
- An amnesic case: with the amnesic token as the home, nothing is written outside the RAM root; no presence file and no vault file appear on disk.
- The architecture fact is green.

**Size.** L (was M). About 35 sites across `os`, `sdk`, `software` and the shells, two conflicting defaults, and the amnesic token.

**Depends on.** A4. A6 uses the singleton that already exists, so A6 does not wait for A7. E2 depends on this step and on A7a: its key store and the brain folder sit under the home this step resolves.

### A7a. Move homes that sit in an old location

Added by the review. Making the default one thing moves the vault and the key on any machine where the old resolvers disagreed, not only on the cluster's head box.

**What.** A one-time check at start, in the supervisor and in a bare kernel:

- If the resolved home is empty and exactly one old location holds data (`/var/lib/intochat`, or the Linux key folder outside the home), move it into the resolved home, the vault and its key together, and leave a marker so the check runs once.
- If the resolved home and an old location both hold data, refuse to start with a message that names both paths and the setting that selects one. Nothing is deleted.
- On macOS the Keychain item is not touched.

The on-box move on the cluster's head box, where the key, vault and CAS are split between two folders by what the unit file shows, is F18's runbook. The move of the file-level items that carry the old brain id (the vault and the `brains/owner` folder) is E2's and runs after this step's move. There are no rows to migrate (DESIGN.md 6.2).

**Reuse.** The three old defaults named in A7. The root key stores: `os/IntoChat.OS/Custody/Host/Custody/CustodyHosting.cs:34-56`.

**Files.** `sdk/IntoChat.Sdk.Sandbox/Hosting/SovereignHome.cs` or a small sibling type; `os/IntoChat.OS/Program.cs`; `os/IntoChat.OS/Boot/KernelBootstrapHosting.cs`.

**Done when.**
- A test with data under an old location and an empty resolved home: after start a stored secret decrypts and a chat is there, and the marker exists.
- A test with data in both places: the process exits non-zero with a message naming both paths, and both folders are unchanged.
- A second start after a move does nothing.

**Size.** M.

**Depends on.** A7. E2 depends on A7 and on this step, and lands after both.

### A8. Memory graph and vector index rebuilt from the ledger

This step stays in workstream A. `software/intochat/memory/Internal/BrainMemory.cs` is edited in this order: C-A4, C-A5, D9, A8, G2a (DESIGN.md 6.9). This step owns the index rebuild after a restart and nothing else in that file.

**What.** The memory ledger in grain state is the truth; the link graph and the vector index are caches. On activation `BrainMemory`:

- replays into the link graph only the entries the singleton graph does not hold (nodes, plus the supersedes link each record already carries);
- embeds only the ids missing from the singleton vector index, from a grain timer, in small batches, so `Search` is not blocked;
- does no embedding work at all when the embedder reports that it has no model. Text search covers the gap. The embedding model, the stable fallback and the per-brain key of the index are C-A5's (with C-A5a); the rebuild writes entries under that key and adds no key of its own;
- replays only what the ledger still holds. D9 adds a real delete to the in-memory graph, so that Forget is true; an item removed that way must not come back at the next start.

With SQLite as the default there is no database behind the vectors on a desktop, so this rebuild runs at every process start. It does not run again when the grain is reactivated after idling, because the singletons still hold the entries. No vector table and no SDK method are added.

**Reuse.** The graph and vector calls `RememberAsync` already makes: `software/intochat/memory/Internal/BrainMemory.cs:23-72`. The supersedes field: `software/intochat/memory/Internal/MemoryLedgerState.cs:40`. The singletons: `software/intochat/memory/MemorySoftware.cs:52-57`. The in-memory path of the index: `software/intochat/memory/Internal/PgVectorHybridStore.cs:18-45`. An activation override to copy: `software/intochat/chat/Internal/Conversation.cs:146-148`.

**Files.** `software/intochat/memory/Internal/BrainMemory.cs`; `software/intochat/memory/Internal/PgVectorHybridStore.cs` (one internal "has this id" check); `software/intochat/memory/Specs/*`.

**Done when.**
- A spec remembers three items, one superseding another, restarts the silo with fresh index instances, and gets the superseded neighbour from the neighbour expansion and vector hits from search.
- Reactivating the grain without a process restart embeds nothing (a counter in the spec).
- With no embedding model, activation does no embedding work and text search still answers.
- A search issued during the rebuild returns without waiting for the rebuild to finish.
- An item forgotten through D9's Forget is absent from the neighbour expansion and from search after a restart.

**Size.** M.

**Depends on.** A6. C-A4, C-A5 (with C-A5a) and D9, which edit the same file first, in that order. G2a edits it after this step. Pull requests #1133 and #1143 decided in A5.

### A9. Spark unit that keeps its state

Folded into workstream F, step F18 (DESIGN.md 6.9). F18 starts the bare kernel from the linux-arm64 kernel tarball under systemd. There is no supervisor and no self-update on the cluster, and the worker box runs no kernel, so the cluster is one IntoChat device (DESIGN.md 6.13). Workstream A supplies what F18 stands on: A6 (the durable store), A6a (the lock that stops two bare kernels opening one home, and a refusal line that lands in the journal), A7 and A7a (home resolution), A10 (the mesh library inside the tarball) and A16a (the pre-release F18 installs from). The review findings on this step are handed to F18 and listed under "Needs from other workstreams".

### A9a. Supervisor health probe with a wildcard bind (dropped)

Dropped in the reconciliation pass. The review added this step because the cluster install was going to start the packaged build through `IntoChat.OS --headless` with a bind on every interface, and by the code the supervisor's own health wait would fail there (`os/IntoChat.OS/Program.cs:76,161,189-201,336-364`). F18 starts the bare kernel, so nothing starts the supervisor with a wildcard bind and no step depends on the fix. The supervisor is left as it is; the finding is kept under Risks.

### A10. Native mesh library in every desktop package and in the kernel tarballs

The first reconciliation pass widened this step. It now covers the two Linux kernel tarballs as well, and it takes over the requirements workstream E states in E10 (DESIGN.md 6.9, 6.13). The cluster's kernel runs from the linux-arm64 tarball; without this step it would reach pairing with no mesh library.

**What.**

1. **Desktop packages.** Add one cached `cargo build --release` step to the `package-desktop` job, before packaging. That job already runs on a native runner for each of the four targets, so no cross-compile matrix is needed there. The reusable Rust workflow from pull request #1121 is not adopted here; #1121 also changes Rust sources and is judged on its own in A5, with workstream E reviewing the Rust change.
2. **One copy, beside the kernel.** Stage one copy only, beside the kernel, which is where the plain `LibraryImport` loads it from. Remove the second copy under `runtime/bin`.
3. **Split the strict check.** "Required in every desktop bundle" (the native library beside the kernel) becomes its own check that runs for every desktop package. The MSIX-only list stays separate.
4. **Status record.** At start the kernel tries to load the library and writes the result into the status record from A6 ("mesh native: loaded" or "missing").
5. **Kernel tarballs.** The job that publishes the linux-x64 and the linux-arm64 kernel tarball builds `libintochat_net.so` for each of the two targets and puts it beside the kernel in each tarball. The job fails when the library for a target is missing. Two things in the code stand in the way and are changed here (fact 35): the job runs both publishes on one x64 runner with no cargo step, and the mesh project copies whatever library sits in the build host's `target/release` folder, so a plain cargo step would put an x64 library into the arm64 tarball. The mesh project's copy is pointed at a folder staged per runtime identifier, and a release publish fails when that folder holds no library; "copy if present" stays for developer builds only. Whether the arm64 library is built on the native arm runner the desktop job already uses, or by a cross target, is the builder's choice.
6. **A glibc floor for the Linux libraries.** Both Linux libraries are built against a glibc no newer than a floor that is stated once in the workflow. F2 records the head box's glibc version and its CPU features. The floor is that glibc version. The arm64 library is built for the plain arm64 baseline, with no CPU feature switched on that F2's record does not show. The job reads the highest glibc symbol version each built library needs and fails above the floor.
7. **`cargo test` and `cargo deny` per target.** Both run in the job that builds each target: the four desktop targets, and the two tarball targets where those are a separate build. The policy file is `native/intochat_net/deny.toml`.

No Rust source is changed in this step. If one must be, workstream E reviews it. E10 is the review of this step's pull request and is in M1 with it; it also reads the glibc floor and the per-target test output. Nothing in this step's done-when waits for a later milestone.

**Reuse.** `software/intochat/mesh/IntoChat.Software.Mesh.csproj:38-54`; `software/intochat/mesh/Runtime/Mesh/Transport/IntoChatNetInterop.cs:11-14`; `tools/IntoChat.Release/Distribution/OsBundleStage.cs:53-59,116-133`; `tools/IntoChat.Release/Distribution/MsixDistributionPackager.cs:54-85`; the cargo cache and build step in CI: `.github/workflows/_ci-dotnet.yaml:58-68`; the tarball publish: `.github/workflows/_release-packages.yaml:37-49`; the native arm runner in the desktop matrix: `.github/workflows/_release-clients.yaml:38-41`.

**Files.** `.github/workflows/_release-clients.yaml` (the `package-desktop` job); `.github/workflows/_release-packages.yaml` (the tarball job); `software/intochat/mesh/IntoChat.Software.Mesh.csproj`; `tools/IntoChat.Release/Distribution/OsBundleStage.cs`; `tools/IntoChat.Release/Distribution/MsixDistributionPackager.cs`; `tests/IntoChat.Tests.Unit/Release/MsixDistributionPackagerFacts.cs`; the kernel start code that fills the status record.

**Done when.**
- A manual run of `.github/workflows/release.yaml` with no tag yields four desktop artifacts, each with the library beside the kernel executable and no second copy.
- The same run yields the two kernel tarballs, each with `libintochat_net.so` beside the kernel. A step in the job reads each library's header and fails unless its architecture is the tarball's.
- The job prints the highest glibc symbol version each Linux library needs. A trial branch that builds against a glibc newer than the floor turns the job red; the run is linked and the branch dropped.
- `cargo test` and `cargo deny` ran for every target in that run.
- A unit fact proves packaging throws when the library is missing. A release publish of the kernel for a runtime identifier with no staged library fails.
- A kernel started from a package or from a tarball reports "mesh native: loaded" in its status record; A11 asserts this every night.
- Workstream E has reviewed this step's pull request (E10, M1).

**Size.** M (was S). The desktop half alone is the S the reviewer gave. The tarball job, the staging per runtime identifier, the glibc floor and the per-target `cargo test` and `cargo deny` came with the first reconciliation pass.

**Depends on.** A4. A6 for the status record. F2 (M1) for the glibc version and the CPU features of the head box. E10 (M1) is the review of this step's pull request.

### A11. Boot check in every release and a nightly rehearsal

**What.**

1. **Boot check inside the `package-desktop` job**, so every real release is checked too. After packaging, start the staged bundle folder with `IntoChat.OS --headless --urls=http://127.0.0.1:<port>`, a temporary home, and basic credentials from the environment, as pull request #1119 does. Wait for `/health`.
2. **Write, kill, read.** Point the existing kernel process harness at the packaged kernel binary. It writes a setting and a chat message, kills the process, starts it again and reads both back. It reads the status record and asserts a durable engine and "mesh native: loaded". The harness writes its own presence file, so it can call owner-only routes; a shell script cannot, because a supervisor-started kernel gets only the hash of a token that lives in supervisor memory.
3. **Nightly.** Replace `.github/workflows/nightly-e2e.yaml` with a nightly run that packages the four desktop targets and builds the two kernel tarballs from `master` with no tag. Nothing is published and the cloud repository is not triggered.
4. **macOS runner.** The rehearsal uses a configured root key (`IntoChatOS:MasterKey`) on the runner, not the Keychain, which may fail or prompt in a session with no person. The Keychain path is tried on real Macs in A16.
5. **No trust in exit codes.** The supervisor returns 0 when the kernel binary is missing or the lock is held. The checks assert on `/health` and on the status record.
6. **Delete** the 974 lines of browser helpers that hold no test, unless A5 merged #1138 and it already removed them. With them go the `Microsoft.Playwright` package reference and version, and the `IntoChat.Tests.Browser` entries in the two `InternalsVisibleTo` lists. Remove the `tier=nightly` test filter if no test carries that trait; a search today finds none.
7. **The kernel tarballs too.** The write, kill and read check of item 2 also runs against the bare kernel unpacked from each of the two Linux tarballs, on a runner of the matching architecture and with no supervisor. That is how the cluster's head box runs it, and no other check in the repository starts that artifact.
8. **The four font families in each desktop bundle.** The boot check of each of the four desktop bundles fails unless the bundle's Flutter assets hold the four font families that `ui/pubspec.yaml` declares (Inter, Plus Jakarta Sans, Newsreader, JetBrains Mono), with every font file the bundle's font manifest lists present. Workstream B's pictures assume those families. The kernel tarballs hold no Flutter assets and get no font check.

The first pre-release (A16a) is cut before this step exists. A16a carries a check by hand in its place; from this step on every release run has the automatic one.

**Reuse.** The `package-desktop` job: `.github/workflows/_release-clients.yaml:30-136`; publishing skipped on an empty tag: `:138-141`. `--headless`: `os/IntoChat.OS/Program.cs:64-67`. Basic credentials: `os/IntoChat.OS/Custody/Identity/Accounts/IdentityHosting.cs:45-49`. The harness's executable override and presence file: `tests/IntoChat.Tests.E2E/Support/KernelProcessHarness.cs:126-136`. The configured root key store: `os/IntoChat.OS/Custody/Host/Custody/CustodyHosting.cs:36-40`. The shape of a boot check: `eng/verify-macos-update.sh:51-70`. The four font families: `ui/pubspec.yaml:61-94`.

**Files.** `.github/workflows/_release-clients.yaml` (the boot check and the font check); `.github/workflows/_release-packages.yaml` (the tarball boot check); `.github/workflows/nightly-e2e.yaml` (replaced); `tests/IntoChat.Tests.E2E/Browser/**` (deleted); `tests/IntoChat.Tests.E2E/IntoChat.Tests.E2E.csproj:15`; `Directory.Packages.props:70`; `os/IntoChat.OS/IntoChat.OS.csproj:83`; `os/IntoChat.Kernel/IntoChat.Kernel.csproj:155`; `.github/workflows/_ci-dotnet.yaml:236`.

**Done when.** The nightly run shows four green package-and-boot jobs and a green boot check of each kernel tarball. A release run shows the same checks. A trial branch that renames the library turns it red, and a trial branch that breaks storage turns it red; both runs are linked. Each of the four desktop jobs prints the four font families it found in its bundle, and a trial branch that takes one family out of `ui/pubspec.yaml` turns the check red; that run is linked too. `Microsoft.Playwright` is referenced nowhere in the repository.

**Size.** L (was M). Four operating systems, the two kernel tarballs, authentication, the root key on the macOS runner, and the status seam. The font check is one more assertion in a job that already opens the bundle, so the size does not change.

**Depends on.** A3 (for #1119), A6, A6a, A10.

### A12. A backup that can be restored

Workstream H sends this archive to the paired cluster kernel and fetches it on another machine, so the format and the restore are both needed (DESIGN.md section 7). DESIGN.md 6.12 settles what an archive holds. This step fixes the format in M2, and H reuses it unchanged.

**What an archive holds.**

| | Items |
| :--- | :--- |
| Always in | The grain state database, as a snapshot. The content store, `<home>/state/cas`. Graph files, `<home>/state/graphs`. The brain key and the publisher key, so that a restored install shows its chats and signs knowledge bundles as the same publisher. The knowledge registry, installed packs and shelf content. |
| In when the archive is written to a local file; one named entry that the caller can leave out | Vault values such as provider keys and tokens. Workstream H leaves them out by default when it sends an archive to another machine, with a switch (owner decision 11). |
| Never in | The device signing key, the Iroh seed and the peer store. They belong to the machine and not to the brain: a restore into an empty home makes a new device that pairs again, and a restore over a home that holds data leaves the machine's own in place (12b, item 5). The machine-bound root key: it is never copied and never replaced. `<home>/cas`, which is the supervisor's store of installed software. |

**12a. The archive holds the right things (M).**

1. **The archive format moves to `sdk/IntoChat.Sdk.Storage`**, reader and writer. The supervisor already references that project and may not reference software packages, Npgsql or SQLite.
2. **A chunked format with a version number.** AES-GCM in .NET encrypts one buffer in one call (public documentation), so writing as a stream needs a new format: each chunk encrypted on its own with a counter nonce. The archive is written to disk as it is produced. The clear header holds a format mark, the format version, the key-derivation id and its cost, the salt and the chunk size, and nothing else: no device name, display name, brain id, host name, date or file list. The header is defined once, here; until 12b its key-derivation id names the backup's existing local key file.
3. **User blobs** are read from the store's own folder, `<home>/state/cas`, with no file cap. `<home>/cas` is the supervisor's store of installed software and is left out.
4. **The grain database.** The SQLite package supplies a consistent snapshot through a small interface (`VACUUM INTO` or the SQLite backup API). The Settings package gets no SQLite reference. The knowledge registry, installed packs and shelf content travel with items 3 and 4 as far as they live in grain state or in the content store.
5. **Postgres.** The row-count "export" is deleted. On a machine that uses Postgres, Settings says the database is not part of this backup.
6. **Graph files** under `<home>/state/graphs` are included, through a small interface that the graph package supplies, as for the database. Whether that store can be copied while it is open was not read; finding out is the first task of this item.
7. **Settings size figures** stop measuring the wrong folder.
8. The Settings button stays "Verify Archive" until 12b is merged.
9. **A named list decides what goes in.** The archive is built from an allow-list of named entries, so a file that no entry names is left out, and the caller can leave one entry out. Beside it is a never-list that the writer checks: the device signing key record and the Iroh seed record in E2's key store, the peer store folder and the root key files. The list names those two records and not the key store folder as a whole, because the brain key and the publisher key are records of their own in the same folder and do travel (12b, item 3; DESIGN.md 6.2). E2a adds the path of its folder to the never-list when it lands in M3. If workstream G comes to keep knowledge content as plain files under the home, G adds one named entry in the step that creates the folder; that is not a format change.
10. **The raw vault files are no longer copied.** They are sealed under the machine's root key and cannot be read anywhere else. Vault values enter the archive in 12b, once the archive key comes from a passphrase. Until then an archive holds no secret, and the Settings row says so.

**12b. A passphrase, the keys that follow the brain, and a restore (L).**

1. **Key from a passphrase** the user types at export. The key is derived with PBKDF2-HMAC-SHA256 at 600,000 iterations. Today's figure is 100,000 (fact 38), which was set for 32 random bytes and not for a passphrase a person types. The cost is written in the header, and the reader refuses a header that states less than this floor. A passphrase shorter than 12 characters is refused at export with a message that says why. The derived key wraps a random key made for each archive, and that key encrypts the chunks. With this layout a later step can reuse a derived key without a format change, which H6 asks for; this step itself stores no key. The key file beside the data is removed.
2. **The passphrase never enters screen state.** It travels only in the submit signal. It is not written to the grain store, not included in the backup, and not rendered to other clients of the same screen. A masked input only hides the text; it does not keep it out of state.
3. **The keys that follow the brain.** The brain key and the publisher key are read from E2's key store through a seam E2 supplies, and written into the archive as two named records. In the key store each of the two is a record of its own, apart from the device signing key record and the Iroh seed record. The seam cannot return those two, and the key store folder is never copied.
4. **Vault values, re-wrapped.** When the vault entry is on, each value is opened through the custody layer and written inside the encrypted archive. Nothing that is sealed under the machine's root key is copied, and the root key itself never leaves the machine. The vault has no method today that gives clear values to an export (fact 38); one is added, and only the export path can reach it. Exporting an archive that includes vault secrets is a person-only action (DESIGN.md 6.6): it hands every secret to whoever typed the passphrase. The check is E4b's presence check, made in the export handler. The control in the Settings row also carries C-S1's mark, which keeps the Assistant's screen tool away from it; the mark is applied to the same control and is never the check. An export with the vault entry off is an ordinary action and has no check.
5. **Offline restore.** `IntoChat.OS --restore <archive>`, with the kernel stopped. There is no restore screen in the app in this iteration (DESIGN.md 6.12). The passphrase is read from a prompt or from standard input, never from the command line. Before it starts, and before it asks for the passphrase, the command prints that a restore is a move and not a copy: two live installs with one brain id are not supported, so the machine that made the archive must stop being used as that brain.
   - *Who may start it.* Starting a restore is a person-only action (DESIGN.md 6.6). For an offline command that means it is run by the kernel's operating-system user. E4b supplies that check as a library call that can be used with the kernel stopped; the command makes the call first, in both cases below, and this step adds no check of its own.
   - *Into an empty home.* Restore writes the files, writes the brain key and the publisher key as two records into a new key store through E2's seam, and seals the vault values under this machine's own root key, which the platform store creates in its usual way when there is none. The device signing key and the Iroh seed are made by E2 at the next start. The machine comes up as a new device, with a new device key, under the old brain id, and pairs again.
   - *Over a home that holds data.* Refused unless a person confirms: after E4b's check the command asks for a typed confirmation. Only the brain's data is replaced: the user data, the brain key record and the publisher key record. The machine keeps its own device signing key, Iroh seed, peer store and root key, none of which is ever in an archive. So it keeps its device id and its pairings and does not pair again.
   - No kernel route and no Assistant tool starts a restore.
6. **The Settings backup row.** The passphrase field and the vault switch are added through C-S1's pane structure, by this workstream, and C's lane reviews the edit (DESIGN.md 6.9). The row shows the same sentence the command prints, that a restore is a move and not a copy, and the command to run. The archive is written to the backups folder under the home, as it is today, and the row shows the path. No file chooser is added: B13's control is used by C and G only. Choosing another place for backups is workstream H's and is person-only there (DESIGN.md 6.6).

**Reuse.** Export, AES-GCM and PBKDF2 as they are today: `software/intochat/settings/Internal/Storage/BackupExportWorker.cs:114-201`; the derivation calls: `:191,248`; the backups folder: `:119`. The backup's local key file to remove: `:377-390`. The real CAS location: `os/IntoChat.Kernel/Hosting/RuntimeHostExtensions.cs:262-264`. The graph folder: `software/relatedb/relate/Internal/RelateNativeStore.cs:343-354`. Verify and size figures: `software/intochat/settings/Internal/SettingsScreen.cs:520-562,629-634`. The button: `software/intochat/settings/Internal/Panes/SettingsVaultAndAccessPanes.cs:178`. The root key stores, which restore uses to seal and never to export: `os/IntoChat.OS/Custody/Host/Custody/CustodyHosting.cs:34-56`. The vault's sealing and its one clear-value method: `os/IntoChat.OS/Custody/Identity/Vault/VaultNeuron.cs:43-51,105-118`. The supervisor's project references: `os/IntoChat.OS/IntoChat.OS.csproj:46-57`. The rule the supervisor must keep: `tests/IntoChat.Architecture.Tests.Unit/NamespacePurityFacts.cs:244-275`. E2's key store seam, and E4b's check in its two forms (the presence check in a handler, and the library call for a command run with the kernel stopped), once they exist.

**Files.** `sdk/IntoChat.Sdk.Storage/` (archive reader and writer, the allow-list and the never-list); `software/intochat/settings/Internal/Storage/BackupExportWorker.cs`; `software/intochat/settings/Internal/SettingsScreen.cs`; `software/intochat/settings/Internal/Panes/SettingsVaultAndAccessPanes.cs`; `software/sqlite/sqlite/` (the snapshot interface); `software/relatedb/relate/` (the graph copy interface); `os/IntoChat.OS/Program.cs` (the restore argument); `os/IntoChat.OS/Custody/Identity/Vault/VaultNeuron.cs` (clear values for the export path, and the vault file that restore writes); the key store E2 adds (the read and write seam for the two key records, agreed with E).

**Done when.**
- 12a: a test builds a home whose user CAS holds more than 256 files, exports, and finds every blob, the grain database snapshot and the graph files in the archive, and no vault file; the verify action accepts the archive. A unit fact shows the writer holds at most one chunk in memory. A unit fact reads the header bytes of an archive and finds only the fields named in item 2. A unit fact shows the writer refuses an entry that resolves to a never-list path: the device signing key record, the Iroh seed record, and a root key file. On a machine configured for Postgres, Settings states that the database is not in the backup.
- 12b, round trip: a test creates a chat, a memory, a secret and a CAS blob, exports with the vault entry on, deletes the home **and removes the root key from the platform store**, restores with the passphrase, boots, and finds all four, the secret readable. The restored install reports the brain id and the publisher public key it had before, and a different device id: this is the empty-home case, a new device that has no pairing.
- 12b, what stays out: the archive holds no device signing key, no Iroh seed, no peer store file and no root key. With the vault entry off the archive holds no vault value; after a restore the chats are there and the secrets show as not set.
- 12b, passphrase: a wrong passphrase fails with a clear message and writes nothing. A passphrase of fewer than 12 characters is refused at export. An archive whose header states a cost below the floor is refused. A search of the grain database, the logs and the archive finds the passphrase nowhere.
- 12b, restore over data: a restore into a home that is not empty refuses without the typed confirmation, and refuses when E4b's library call answers that the caller is not the kernel's operating-system user. With the confirmation, the chats of the archive are there, the brain id and the publisher public key are the archive's, and the device id, the device signing key record and the Iroh seed record are the ones the machine had before. That is the whole of this line in M2. One more line, "the peer store is the one the machine had before, and a peer paired before the restore is still listed", needs the peer store, which arrives with E2a in M3. It is added and run once E2a exists, in E2a's pull request together with its never-list entry, and this step is reported done in M2 without it.
- 12b, the two restore cases through one seam: the round trip above writes the two key records into a new key store, and the restore over data replaces the same two records and leaves the device records untouched. Both go through E2's seam, so the seam is shown for both cases.
- 12b, the sentence: the command prints that a restore is a move and not a copy before it asks for the passphrase, and a spec of the Settings package finds the same sentence and the restore command in the backup row.
- 12b, export with secrets: a spec shows that an export with the vault entry on is refused for a caller without the presence token and accepted with it, and that an export with the entry off is accepted as today.
- The Linux leg runs in CI. The macOS leg needs a person: restore on a second Mac, or on the same Mac with the Keychain item removed, with a note in the pull request.

**Size.** 12a M (was S). 12b L (was M). L together.

**Depends on.** A6, A7. E2 (M1) for the key store and its seam. E4b (M2) for the presence check in the export handler and for the library call a restore makes with the kernel stopped. C-S1 for the row and the mark. 12b after 12a. E2a (M3) is not waited for: the one proof line that needs the peer store runs when E2a lands. Owner decision 11 sets the default H uses for the vault entry; this step builds the entry whichever way it goes.

### A13. Stop saying "signed"; sign on macOS when credentials exist

**What.**

- **Wording (now).** Remove "signed" from the three update strings in Settings and from the winget template comment. Make the packager print SIGNED or UNSIGNED for each artifact in the job summary, where today it skips quietly. The Settings edits are three strings in a file workstream C owns; they are made early, before A16a cuts the first pre-release, and C's lane reviews them (DESIGN.md 6.9).
- **Signing (when the owner adds the Apple secrets).** The existing import step and signer run. Signing of nested binaries is in the code: the signer walks every dynamic library and every file without an extension under the app's resources, which holds the kernel and `runtime/bin`. What is not known is whether the kernel, the sandbox runner and the local model server run under the hardened runtime with the Runner's entitlements. So the rehearsal boots the signed build and runs one sandboxed package.

**Reuse.** `tools/IntoChat.Release/Distribution/DesktopDistributionPackager.PlatformSigners.cs:40-107` (codesign, notarytool and stapler are coded). The keychain import step: `.github/workflows/_release-clients.yaml:58-97`. `ui/macos/Runner/Release.entitlements`.

**Files.** `software/intochat/settings/Internal/Panes/GeneralSettingsScreen.cs:120,271,273`; `eng/release/winget/IntoChat.yaml:3`; `tools/IntoChat.Release/Distribution/DesktopDistributionPackager.PlatformSigners.cs:42-43,94,101`.

**Done when.** No user-visible text claims signed updates while the build is unsigned; in M1 the proof is a search for "signed" over the Settings package and `eng/release/winget`, with its output in the pull request. The job summary states the signing state of each artifact. After the secrets are added: `spctl -a -vv` on the built app reports a notarised Developer ID in the rehearsal job, and the signed build boots there and runs one sandboxed package.

**Size.** S for the wording. M for the signing half once credentials exist.

**Depends on.** A4. Owner decision 10 and A11 for the signing half.

### A14. One kernel launcher on macOS (made by A, reviewed by B8's owner)

Workstream B owns the macOS runner (DESIGN.md 6.9). This step keeps its number. The change to `ui/macos/Runner` is made by workstream A in one pull request of its own, reviewed by the owner of B8 (B's shell step), and it lands after B8's pull request 1. B8's owner says where it lands among B8's later pull requests.

**What.** Remove the kernel-launching half of the Swift supervisor. It looks for a binary the packager never produces, so by the code it cannot start a kernel in any packaged build. Meanwhile it leaves the base URL at a fixed local port and the presence token empty, while the real kernel listens on a dynamic port. Keep a small reader of the two values `IntoChat.OS` already sets for the Flutter process (`INTOCHATOS_UI_BASE` and `INTOCHAT_PRESENCE_TOKEN`), and of `IntoChatOS__Home` after A7. Point the callers at that reader. If the Runner is started without those values, show one clear message and not a dead window.

**Reuse.** Where the supervisor sets both values: `os/IntoChat.OS/Program.cs:205-215`. `IntoChat.OS` as the bundle executable: `tools/IntoChat.Release/Distribution/OsBundleLaunchers.cs:12-17`; the kernel's real name: `:58`.

**Files.** `ui/macos/Runner/KernelSupervisor.swift:14-72,159-240`; `ui/macos/Runner/AppDelegate.swift:218,322,895,1383`; `ui/macos/Runner/MainFlutterWindow.swift:59-64`; `ui/macos/Runner/MenuBarController.swift:322`.

**Done when.** In a packaged Mac build a deep link reaches the live kernel, and the request is visible in the kernel log. No reference to `IntoChat.OS.Kernel` remains under `ui/macos`. Flutter tests and the macOS package job are green. The deep-link check needs a person on a Mac; a screenshot or log excerpt goes in the pull request.

**Size.** M.

**Depends on.** A4, A7. B8's pull request 1, which lands first. B8's owner reviews this step's pull request. Owner decision 5 (licence to delete the dead half).

### A15. Document corrections, one pass

DESIGN.md 6.9 makes this the single pass that corrects VISION, AGENTS and the ADRs. It runs once, at the end of M4. Every workstream sends its corrections here and edits none of those documents itself. There are two exceptions: E1 writes ADR-0009 as a new file and adds its row to `docs/adr/README.md`, and F5 rewrites its own benchmark report.

**What.**

*How corrections are collected.* One tracking issue. Each workstream adds one line per correction: file, line, the text today, the true text, and the evidence. Workstream G does this in G13. This step applies every line and closes the issue.

*This workstream's own list.* Each is a one- or two-line edit, with a dated note where the document is an accepted ADR.

1. The frozen kernel is 13 files and 539 lines with two Orleans package references, last changed 2026-12-25; not "11 files, 307 LOC, 0 NuGet deps". Add an architecture fact on file count and package references so the number cannot drift again.
2. There is no `Entity<TState>`; the base class is `Neuron<TState>` in the framework.
3. A package is one project with `Contracts`, `Internal` and `Specs` folders. No `*.Contracts` project exists.
4. The mesh transport is the Rust library `native/intochat_net` loaded by P/Invoke, not pure .NET with `System.Net.Quic` and WireGuard. The decision itself is ADR-0009 (E1).
5. Vectors are 256-D in code; 384-D is a target.
6. User blobs are at `<home>/state/cas`; `<home>/cas` is the store of installed software.
7. ADR-0002 and the SQLite project description get a dated note that matches owner decision 1.
8. The launch checklist names the commands and the winget file that exist.

*From DESIGN.md section 14.* VISION.md and `docs/v2/README.md` state what exists after this iteration and what does not. The statement is taken from what was built, not from the plan. The candidates are: an identity per device; pairing without a server; access per scope; a tunnel between paired kernels, direct on the LAN and through home routers only where a relay is set up or the router allows it; a GB10 cluster shared as an inference service, which is not a compute pool; encrypted backup to a home box; signed knowledge files. Each is stated only if its workstream reports it built; cuts 1, 5 and 7 in DESIGN.md section 9 each remove one. What does not exist: the non-goals in DESIGN.md section 3, and routing by synapses between apps. The exact lines come from the workstreams through the tracking issue; this step does not invent claims about work it did not build.

**Reuse.** `AGENTS.md` section 4 (the real gate commands) for the checklist. `tests/IntoChat.Architecture.Tests.Unit/IdealArchitectureRatchetFacts.cs:10-31` as the place for the new ceiling.

**Files.** `AGENTS.md:15,28`; `README.md:68,80`; `VISION.md:17,29-30`; `CONTRIBUTING.md:17`; `GEMINI.md:11,28`; `docs/adr/0001-frozen-digitalbrain-kernel.md:1,11`; `docs/adr/README.md:7` (that line only; the row for ADR-0009 is E1's); `docs/adr/0002-dockerless-desktop-default.md`; `docs/specs/software-sdk-standard.md`; `docs/specs/digitalbrain-spec.md:11`; `docs/v2/memory-and-mesh.md:52,65,69`; `docs/v2/README.md`; `docs/guides/launch-checklist.md:6,13`; `software/sqlite/sqlite/Sqlite.Software.Sqlite.csproj:6`; `.agents/skills/intochat-loop/SKILL.md:37`; the files the other workstreams name in the tracking issue.

**Done when.** Each listed line matches the code. The new architecture fact is green. Every path named in the launch checklist exists. The tracking issue has no open line. VISION.md and `docs/v2/README.md` carry the section 14 statement, with nothing in it that was cut. `git log` over VISION.md, AGENTS.md and the accepted ADRs shows no edit by another step of this iteration, apart from E1's new ADR-0009 file and its row in the index.

**Size.** M. S for this workstream's own list, which the reviewer agreed with; M with the corrections from the other workstreams and the section 14 statement, which DESIGN.md 6.9 added after the review.

**Depends on.** A6 (item 7). Owner decision 6 for AGENTS.md and ADR-0001. Every workstream has sent its lines (G through G13).

### A16. Second pre-release and a real upgrade proof

The first pre-release, the preview channel and the gating of the release workflow are A16a's, in M1. This step is the second pre-release and the proof of an update in place.

**What.**

1. **Cut a second pre-release** from `master`, under A16a's gating. A11's boot check runs inside this release.
2. **The proof on two Macs.** Two Macs on the preview channel run an earlier pre-release (A16a's, or a later one) and are in use. Each updates in place to the new one. Record the version before and after, and a data check: a chat, a setting **and a stored secret** are still there and readable. On an unsigned Mac build the Keychain may refuse the updated binary access to the root key (public documentation on Keychain access for ad hoc signed binaries; not observed). If the secret check fails, the signing half of A13 is brought forward.
3. **The cluster's kernel.** It is one kernel, on the head box (DESIGN.md 6.13). A person updates it with F18's pinned script from the version it runs to this pre-release. The check is on state: a setting made before the update is there after it. No self-update is attempted and the unit is not changed for one.
4. Write the transcript to `docs/reports`. It names machines by role only.

**Reuse.** `os/IntoChat.OS/Updates/VelopackAppUpdater.cs:298-305,336-345` (the update apply path). `eng/verify-macos-update.sh`. A16a's preview channel note. F18's update script.

**Files.** `docs/reports/` (one transcript file). Workflow files only if the second run shows a fault in A16a's gating.

**Done when.** Two Macs run the second pre-release after updating in place, each still showing the chat, the setting and the secret created under the earlier version. The cluster's kernel runs the second pre-release after F18's script, still showing a setting made under the earlier version. The transcript is in the repository with channel, versions and checks. No release appeared in the cloud repository, the `:latest` tag did not move, and no NuGet package was pushed. This step needs people: two Macs and a shell on the cluster's head box.

**Size.** L (was M). The workflow gating and the channel note moved to A16a. What stays is an update path for an unsigned Mac app that nobody has shown, which may uncover updater work or bring signing forward; if it needs no code, this step is M.

**Depends on.** A16a, A11, A13, F18. Owner decision 10.

### A16a. First pre-release, on a preview channel

Added by the reconciliation pass (DESIGN.md 6.13, section 8). F18 needs a published release that holds the linux-arm64 kernel tarball, and the first point worth showing is the end of M1. Before this step existed, F18 and A16 each waited for the other.

**What.**

1. **Gate the release workflow on "not a pre-release".** Three things must not happen for a pre-release: the `:latest` container tag, the NuGet package push, and the trigger of the cloud repository. Today only a missing tag stops the cloud trigger, and the container and package jobs run for every release event. The kernel tarballs and their checksum file are still attached to a pre-release, because the cluster installs from them. Attaching and pushing sit in one job today (fact 36), so the gate goes on the push step and not on the job. The release gate gains an output that says whether the release is a pre-release.
2. **A preview channel.** The updater asks for pre-releases only when the channel is not `stable`, and `stable` is the default. Write down how to put a Mac on the preview channel. People on the current stable version are not offered the pre-release; that is intended.
3. **Cut the first pre-release** from `master` at the end of M1. It is not cut before A6, A6a, A7, A7a, A10, the wording half of A13 and workstream E's step E2 are merged. Data kept by this build is therefore already keyed by the install's own brain id (DESIGN.md 6.2).
4. **A check by hand**, because A11's boot check does not exist yet. A person installs the Mac build from the preview channel, writes a chat, quits, starts again and looks for the chat. The same person reads the status record, which must show a durable engine and "mesh native: loaded", and checks in the place E2 shows it that the install's brain id is not `owner`. Someone unpacks the linux-arm64 tarball, checks it against the checksum file and finds `libintochat_net.so` beside the kernel. Installing it on the cluster is F18's proof, not this step's.

**Reuse.** The cloud trigger to gate: `.github/workflows/release.yaml:104-135`. The `:latest` tag: `.github/workflows/_release-containers.yaml:156`. The attach step and the package push: `.github/workflows/_release-packages.yaml:122,135`. The gate's outputs: `.github/actions/release-gate/action.yaml:10-19`. The channel: `os/IntoChat.OS/Updates/VelopackAppUpdater.cs:23,56-57,121-122`.

**Files.** `.github/workflows/release.yaml`; `.github/workflows/_release-containers.yaml`; `.github/workflows/_release-packages.yaml`; `.github/actions/release-gate/action.yaml`; `docs/guides/getting-started.md` (a short note on how to choose the preview channel).

**Done when.**
- A pre-release cut from `master` carries four desktop artifacts, both kernel tarballs and the checksum file.
- No release appeared in the cloud repository, the `:latest` tag did not move, and no NuGet package was pushed. The run is linked.
- A Mac on the preview channel installs the build; a chat written before a quit is there after the next start; the status record shows a durable engine and "mesh native: loaded"; the install's brain id, read where E2 shows it, is its own and not `owner`. This needs a person; a note or a screenshot is attached to the release.
- A Mac on the `stable` channel is not offered the pre-release.
- The linux-arm64 tarball taken from the release matches its checksum and holds `libintochat_net.so` for arm64.

**Size.** M.

**Depends on.** A4, A6, A6a, A7, A7a, A10, A13 (the wording half), E2. Owner decision 2 (the pre-release at the end of M1 is the preview) and owner decision 10 (a pre-release here does not trigger a release of the cloud repository).

## Review findings and how each was resolved

The reviewer's verdict was "sound with fixes". It raised 21 problems (1 blocker, 14 major, 6 minor), 14 missing steps, 8 things it judged oversized or unneeded, and 10 size lines. All are listed.

**Problems**

| # | Severity | Finding | What the design now does |
| :-- | :--- | :--- | :--- |
| 1 | major | The branch carries the lint failure, nothing builds the macOS, Windows or Linux arm64 package before merge, and "no conflicts" stops being true once A2 and A3 land first. | Changed A4: `master` is brought into the branch first; a manual `.github/workflows/release.yaml` run on the branch must show four green package jobs and a green kernel tarball job before merge; the "no conflicts" wording is gone. |
| 2 | major | If the self-hosted variable is on, the Linux arm64 packaging job goes to an x64 runner. | Changed A4: the switch matches `ubuntu-24.04` exactly. |
| 3 | major | The provider in history uses fixed Orleans ports and its own home fallback. | Changed A6: dynamic ports, and the home from the singleton. Done-when adds "two kernels on one machine both come up". |
| 4 | major | "Refuses to start" is provable only for configuration; real failures surface late, and on a desktop the refusal is invisible. | Added A6a: a probe before the silo starts, a `storage` health check, and a failure a person can see. |
| 5 | major | Nothing stops two kernels opening the same home. | Added A6a: an exclusive lock in `<home>/run` taken by the kernel. |
| 6 | minor | The delete list is incomplete; fail-loud may hit the cloud deployment. | Changed A6: specs, option fields and the extra architecture facts are in the file list. Reconciliation pass: the refusal applies to desktop and cluster builds; under `cloud` topology the container images keep today's behaviour until someone answers for the cloud repository (A6, item 6). |
| 7 | major | Writing the resolved path back into the key breaks amnesic mode. | Changed A7: the key is not overwritten; one singleton; an amnesic case in done-when. |
| 8 | major | "The existing default" is not one thing; the site list covered a third of the places; the shells read a third name; custody cannot be under the home on macOS. | Changed A7: one stated default, the longer file list, `IntoChatOS__Home` passed to both child processes, custody wording per operating system, size L. Added A7a for the move. |
| 9 | major | Starting the Spark through the supervisor with a wildcard bind most likely fails the supervisor's own health wait. | A9a was added for this and then dropped in the reconciliation pass: F18 starts the bare kernel from the kernel tarball, so the supervisor is not started on the cluster at all (DESIGN.md 6.13). The supervisor's health wait is not changed; see Risks. The unit itself is F18's. |
| 10 | major | Self-update under this systemd unit is unlikely to work; the unit pins the stable channel. | The cluster's kernel is updated by F18's pinned script, which a person runs; there is no self-update there (DESIGN.md 6.13; A16, item 3). The hand-over of `KillMode` and `Restart` settings to F18 is withdrawn, because no self-update is built. |
| 11 | minor | Templating the unit does not remove personal names and addresses; they are also compiled into defaults and placeholders. | Handed to workstream F with the site list (see "Needs from other workstreams"). This workstream no longer makes the claim, because the unit and the Spark defaults are F's under DESIGN.md 6.9. |
| 12 | major | The done-when checked a folder the kernel does not load from; nothing catches a missing library at run time. | Changed A10: one copy beside the kernel, the required check points there, and a load result in the status record. |
| 13 | major | The rehearsal named no seam for authentication, for what "the packaged app" is, or for seeing that the library loaded; the Keychain on the runner is a risk; exit codes prove nothing. | Changed A11: boot the staged bundle inside the package job with basic credentials; harness against the packaged kernel; status record; configured root key on the runner; no assertion on exit codes. Size L. The reconciliation pass added the same check for the two kernel tarballs (item 7). The reviewer named `INTOCHATOS__KERNEL_BINARY` as the harness override; the code shows the harness reads `INTOCHATOS__AOT_KERNEL_BINARY` or an option, and A11 cites that. |
| 14 | major | Including the vault files does not make secrets restorable; the root key is elsewhere. | Changed A12 (12b). The first fix carried the root key in the archive. The reconciliation pass replaced it with DESIGN.md 6.12: vault values are re-wrapped under the passphrase and sealed again under the target machine's own root key, and the root key is never copied (12b, items 4 and 5). The test still removes the root key from the platform store before restoring. |
| 15 | major | No Postgres export exists; AES-GCM cannot stream as claimed; a passphrase in a Settings field becomes shared, persisted state. | Changed A12: backup is scoped to the SQLite store and the row-count export is deleted; a chunked format with a version; a stated PBKDF2 cost and a least passphrase length (12b, item 1); the passphrase only in the submit signal. Sizes M and L. |
| 16 | major | `IntoChat.OS --restore` had no legal home for its code. | Changed A12: the archive format moves to `sdk/IntoChat.Sdk.Storage`; the SQLite package supplies the snapshot through an interface; restore only writes files. |
| 17 | **blocker** | The machines would never see the second pre-release; a pre-release still pushes `:latest` and packages. | Now in A16a: a preview channel for the test Macs; `:latest`, the package push and the cloud trigger gated on "not a pre-release", while the kernel tarballs are still attached. A16 keeps the second pre-release and records the channel in its transcript. |
| 18 | minor | An unsigned Mac build may lose access to the root key after an update. | Changed A16: the data check includes a stored secret; a failure brings the signing half of A13 forward. |
| 19 | minor | The extra work described for #1119 is already in the pull request, with a different mechanism; all green checks predate the lint regression. | Changed A3 and A2: the sentence is removed; every pull request is re-run after A2; a person reads #1126, #1136 and #1117. |
| 20 | minor | With SQLite as default, re-embedding becomes the permanent path and would run on every reactivation, inside a grain turn. | Changed A8: only missing ids, a grain timer, small batches, nothing when there is no model. Moving the step to the knowledge workstream is not accepted; see the next table. |
| 21 | minor | Nested-binary signing is in the code; the unknown is the hardened runtime. | Changed A13: the item is replaced by "boot the signed build in the rehearsal and run one sandboxed package". |

**Missing steps**

| # | Missing step | What the design now does |
| :-- | :--- | :--- |
| 1 | A real package build of the branch before it merges. | Changed A4 (item 6 and done-when). |
| 2 | A startup storage probe and a failure the user can see. | Added A6a. |
| 3 | A one-kernel-per-home lock inside the kernel. | Added A6a. |
| 4 | Rules for state schemas now that state outlives a release. | Added A6b. |
| 5 | Make the shipped default the tested default. | Added A6c. |
| 6 | Migration for existing homes on desktops. | Added A7a. |
| 7 | Pass the home to the Flutter process as `IntoChatOS__Home`. | Changed A7 (item 5 and done-when). |
| 8 | A way for a headless packaged run to authenticate. | Changed A11: basic credentials from the environment, which exist on the branch and which #1119 uses; A11 depends on A3. On the cluster F18 starts the bare kernel, and how a person authenticates there is F18's. |
| 9 | A "mesh native library loaded" fact in the status record. | Changed A10 (item 4); asserted in A11. |
| 10 | Root key handling in backup and restore. | Changed A12 (12b, items 4 and 5): vault values are re-wrapped and sealed under the target's root key; the root key is not carried (DESIGN.md 6.12). |
| 11 | Pre-release handling beyond the cloud trigger, and a preview channel. | A16a (items 1 and 2). |
| 12 | Confirmation that no cloud role depends on the silent memory fallback. | Changed A6 (item 6): container images keep today's behaviour under `cloud` topology, so no confirmation is needed before merging. Turning the refusal on there waits for the cloud owner. |
| 13 | Remove the Playwright reference and the two `InternalsVisibleTo` entries with the browser helpers. | Changed A11 (item 6 and done-when). |
| 14 | A note that each box keeps its own local home. | Changed A7 (item 8); handed to F18's runbook. Only the head box runs a kernel (DESIGN.md 6.13). |

**Judged oversized or unneeded**

| # | Reviewer's proposal | Outcome |
| :-- | :--- | :--- |
| 1 | Move A8 to the knowledge workstream. | Not accepted. DESIGN.md section 8 keeps A8 in M2 under this workstream and 6.9 orders it after C-A4, C-A5 and D9. The reviewer's fixes to the step are applied. |
| 2 | Move A14 to the shell workstream. | Accepted in substance. DESIGN.md 6.9: workstream B owns the macOS runner and A14 goes through B. The step keeps its number. Workstream A makes the change, B8's owner reviews it, and it lands after B8's pull request 1. |
| 3 | Drop self-update on the cluster; prove update in place on the two Macs only. | Accepted (A16; DESIGN.md 6.13). |
| 4 | Do not adopt #1121's workflow with a four-target matrix; one cargo step is enough. | Accepted for the desktop half of A10, which is the reviewer's S. The kernel tarball work that the reconciliation pass added makes the step M. #1121 is judged on its own, with E reviewing the Rust change. |
| 5 | Cut the nested-binary signing item. | Accepted (A13). |
| 6 | Defer 12b (passphrase and offline restore). | Not accepted. DESIGN.md section 7 lists "a backup that can be restored" as this workstream's delivery, and workstream H restores the archive on another machine. 12a is built first so it can ship alone if 12b slips. |
| 7 | Keep engine and path out of anonymous `/health`. | Accepted (A6, item 3). |
| 8 | Do not give each of 31 pull requests its own verdict; a date and then closing is enough, and it must not hold up A6 and A7. | Accepted (A5). |

**Size corrections**

| Step | Designer | Reviewer | In this file |
| :--- | :--- | :--- | :--- |
| A4 | M | L | L |
| A6 | M | L | L (with A6a, which is M) |
| A7 | M | L | L |
| A9 | S | M for the packaged form | Folded into F18, which starts the bare kernel and not the packaged form. A9a is dropped. |
| A10 | M | S | M after the reconciliation pass. The desktop half is the reviewer's S; the kernel tarballs, the glibc floor and the per-target `cargo test` and `cargo deny` were added. |
| A11 | M | L | L |
| A12 | S + M | M + L | M + L |
| A13 | S | S wording, M signing | S, then M |
| A16 | M | L | L. The gating and the channel moved to the new A16a, which is M. |
| A1, A2, A3, A5, A8, A15 | as designed | fair | A1 S, A2 S, A3 M, A5 M, A8 M. A15 is M because DESIGN.md 6.9 widened it after the review. |

**From the cross-workstream check**

| Finding | Outcome |
| :--- | :--- |
| A9 and A7 against F18. | F owns the unit, A owns home resolution; A9 is a pointer (DESIGN.md 6.9). |
| A10 and E10 are the same job. | A10 owns it, including E10's requirements for the kernel tarballs (a glibc floor, `cargo test` and `cargo deny` per target). E10 is the review of A10's pull request, in M1. |
| A8 edits the file C-A4 and G2 fix. | C-A4 owns the fix and G2 is dropped. The file is edited in the order C-A4, C-A5, D9, A8, G2a. |
| A14 and B8 both edit the macOS runner. | B owns the runner. A makes the A14 change in its own pull request, B8's owner reviews it, and it lands after B8's pull request 1. |
| A15, E1 and G13 edit the same documents. | A15, once, at the end; every workstream sends lines. E1 writes ADR-0009 and its row in the index; F5 rewrites its own report. |
| Storage: SQLite in the kernel against Postgres on the Spark. | DESIGN.md 6.1: SQLite on every device. A6 is written to it. |
| A16's upgrade proof cannot work while the unit pins the stable channel. | A16a sets up the preview channel for the Macs. F18 deletes the channel line from the unit, and its pinned script installs whichever version it is given. |
| F18 and A16 each waited for the other. | A16a cuts a first pre-release at the end of M1 and F18 installs from it. A16 depends on F18, and F18 no longer depends on A16. |
| The cluster's start mode: the supervisor in this file, the bare kernel in F18. | The bare kernel from the kernel tarball (DESIGN.md 6.13). A9a is dropped. |
| No step put the mesh library into the cluster's tarball. | A10, items 5 to 7. A11 boots that tarball. |
| What a backup holds was left between A, E, G and H. | DESIGN.md 6.12. A12 is written to it. |
| The Storage pane: who writes its wording. | C owns the pane. A supplies the status text through A6a's contract and makes its own row edits; H adds its backup row; C's lane reviews both. |
| Restore over a home that holds data: a new device, or the same one. | DESIGN.md 6.12: the same one. It keeps its device key, Iroh seed, peer store and root key. Only a restore into an empty home makes a new device (A12, 12b item 5). |

## Decisions for the owner

The last column is the decision in DESIGN.md section 10 (numbered 1 to 12 there) that holds the question. Approving the design accepts the recommendations.

| # | Question | Options | Recommendation | Section 10 |
| :-- | :--- | :--- | :--- | :-- |
| 1 | Where does a device keep its state? | (a) SQLite inside the kernel on every device, Postgres still used whenever a connection string is given. (b) Bundle and start a Postgres-wire process on every desktop. (c) Option a now, look at b again later. | (a), which is (c) in practice. It is one step and not about eight, it makes every start path durable, and both engines use the same one-table layout, so moving later is cheap. It reverses the 2026-12-30 commit and narrows a founders' decision of 2026-10-17, so it is the owner's to make. | 1 |
| 2 | What is the preview? | (a) No date for the whole iteration; the pre-release at the end of M1 is the preview (A16a). (b) A dated preview. | (a). A16a is cut when the steps it depends on are merged, not on a date. | 2 |
| 3 | May the superseded code be deleted? | (a) Delete the Postgres sidecar launcher, the in-kernel `LocalPostgresHost` and the fetch scripts (if decision 1 is a), the browser helpers that hold no test, and the kernel-launching half of the Swift supervisor. (b) Keep them switched off. | (a). The repository rule is "new in, old out", and all of it stays in git history. Part of it is recent work, so the owner's word is needed. | 5 |
| 4 | What happens to the 44 open agent pull requests? | (a) Merge the ten security and CI ones first, merge the other green ones that touch no branch file, hand the overlapping ones to the owning workstream with a one-week limit, close what is not picked up. (b) Close all and issue the work again. (c) Leave them. | (a). | 5 |
| 5 | May the documents state the frozen kernel's real size? | (a) Keep the freeze, correct the numbers, add a test that holds them. (b) Move the two extra files out (a framework change). (c) Drop the numbers. | (a). Nothing in this workstream needs a framework change. | 6 |
| 6 | May the other session on this working tree be stopped or moved now? | (a) It commits on its own branch and the shared branch is frozen, before A2 starts. (b) Move it to its own worktree at once. (c) Carry on sharing. | (a). It committed to the branch during this pass. | 10 |
| 7 | Which signing credentials will exist? | (a) Apple Developer ID and notarisation now; the rest later. (b) All platforms now. (c) None; ship unsigned to the team and say so. | (a). The signing code and the workflow step exist. Until the secrets are added the app stops saying "signed" (A13). | 10 |
| 8 | Should a pre-release here trigger a release of the cloud repository? | (a) No. (b) Yes, keep the versions in step. | (a). A16a and A16 each cut a pre-release, and nobody has answered for the cloud repository. | 10 |
| 9 | Who answers for the cloud repository? | (a) A named person. (b) Nobody for now. | (a) when there is one. Under (b) DESIGN.md 6.13 applies: container images keep today's storage behaviour (A6, item 6) and no step of this workstream waits. | 10 |
| 10 | When a backup is sent to another machine, are provider keys and tokens inside it? | (a) No by default, with a switch; a backup written to a local file includes them. (b) Always. (c) Never. | (a). A12 builds the vault entry as something the caller can leave out, whichever way this goes; workstream H sets the default. | 11 |

Decision 12 of section 10 (the smaller decisions that go ahead as recommended) holds nothing that a step of this workstream waits for.

Settled by the rulings and no longer asked here:

- How the cluster gets a new version. DESIGN.md 6.13: a person runs F18's pinned script; there is no supervisor and no self-update on the cluster.
- Whether the device signing key, the Iroh seed and the peer store belong in a backup. DESIGN.md 6.12: never.
- Whether an export that carries vault values is person-only. DESIGN.md 6.6 now names it: yes.
- Whether a restore over a home that holds data makes a new device. DESIGN.md 6.12: no. The machine keeps its device identity and its pairings; only a restore into an empty home makes a new device.
- Whether the app gets a restore screen. DESIGN.md 6.12: no. Restore is an offline command, and the Settings backup row shows it.
- Whether the root key travels in a backup. DESIGN.md 6.12: never; only the question of vault values remains, as row 10.
- Whether data kept by preview builds must survive the change of brain id. DESIGN.md 6.2: E2 lands before the first build that keeps data, so there is nothing to carry.

## Calls the designer made

- **Landing order.** Lint fix, then the security and CI pull requests that touch no branch file, then `mac-optimizations`, then the rest.
- **Fail loudly means the kernel refuses to start.** Not a banner over a running app. Memory storage stays available only through the explicit flag and amnesic mode.
- **`/health` shows no engine and no path.** Those are on the owner-only status route and in Settings.
- **One default home.** The `.intochat` folder under the user profile. `/var/lib/intochat` only when configured. A machine that used the other location is moved once or refuses to start (A7a).
- **`IntoChatOS:Home` is the single home key; it is never overwritten.** `INTOCHAT_HOME` stays as launcher input.
- **The memory ledger is the truth.** The link graph and vector index are rebuilt from it. No vector table and no SDK method were added. The cost is embedding at every process start on a machine with no Postgres.
- **The Postgres provider, grain storage and reminder table are not touched.** CI integration tests depend on them. The quarantine of unreadable rows is in the SQLite store only.
- **The root key is not part of a backup.** The first design carried it under the passphrase. DESIGN.md 6.12 replaced that: vault values are re-wrapped under the passphrase and sealed again under the target machine's root key, and whether they travel when an archive leaves the machine is owner decision 11. The cost that remains: whoever holds an archive with vault values and its passphrase holds every secret in it, and a lost passphrase loses the backup.
- **The key-derivation cost and the least passphrase length.** PBKDF2-HMAC-SHA256 at 600,000 iterations and 12 characters. The iteration count is the figure public guidance gives for that function; it was not read again in this pass. PBKDF2 is kept because it is in the .NET base library and adds no dependency under Native AOT. DESIGN.md 6.12 asks A12 to state both; the values are this file's.
- **A two-level key in the archive.** The passphrase key wraps a key made per archive. H6 can then be built later without a format change. No step of this workstream stores a key.
- **An export without vault values is not gated.** DESIGN.md 6.6 names "exporting an archive that includes vault secrets" as person-only, so that part is no longer a call of this file. The same button with the vault entry off stays an ordinary action (A12, 12b item 4).
- **The restore command and its typed confirmation.** That restore is an offline command and not a screen, and that a restore over a home that holds data keeps the machine's own device id and pairings, are now DESIGN.md 6.12. What stays this file's: the command is `IntoChat.OS --restore`, the passphrase never comes from the command line, and the confirmation over a home that holds data is typed (A12, 12b item 5).
- **The storage status contract sits in `sdk/IntoChat.Sdk.Storage` and carries the text itself.** The kernel and the Settings package both reference that project in code, so no new reference is needed. Carrying the two lines of text in the contract is what keeps a second wording out of the pane (A6a, item 4).
- **The font check reads the bundle, not the build inputs.** A11 looks in each packaged desktop bundle for the four families, because a bundle that dropped a font is what a person would get.
- **Container images are told apart by topology.** The refusal to start applies everywhere except under `cloud` topology, which the kernel image sets. That is how "leave container images on their current storage behaviour" (DESIGN.md 6.13) is met without a new setting.
- **Backup covers the SQLite store only.** Postgres users back up with their own tools.
- **The nightly browser job is replaced, not repaired.** A package-and-boot run on four targets proves more than an empty test filter.
- **The rehearsal uses a configured root key on the macOS runner.** The Keychain path is tried on real Macs in A16.
- **The cluster's kernel is updated by a person with F18's pinned script.** This is now DESIGN.md 6.13 and no longer a call of this file.
- **A10 is M and A16 stays L.** The rulings gave A10 more work and named no size; they moved part of A16 into A16a and named no new size for what is left.
- **Documents say 256-D,** because the code and an architecture fact do; 384-D is labelled a target.
- **A8 stays in this workstream** although the reviewer would move it, because DESIGN.md places it here.

## Risks

- The first package build of `mac-optimizations` covers 15 commits and about 14,600 added lines that no macOS or Windows job has built. A4 could take longer than L.
- Another session is still committing to the branch. Until A1 is done any branch may pick up its edits, including in the storage files A6 changes.
- Decision 1 reverses the 2026-12-30 commit (DESIGN.md section 10, decision 1). By the design's reading of history the storage default has changed three times since October, and it may change again if the decision is not shared with the team before A6 starts.
- **If E2 slips behind A6.** E2 is in M1 and A16a is not cut before it, so no packaged build keeps rows keyed `owner`. Anyone who runs a build from `master` between A6 and E2 does keep such rows; that preview data may be reset, and nothing migrates it (DESIGN.md 6.2). If E2 slips past the end of M1, A16a waits for it and M1 ends later.
- **The first pre-release has no automatic boot check.** A16a is in M1 and A11 is in M2. A16a's check is made by hand.
- Making storage fail loudly can break development and test paths that relied on the silent fallback. The designer counted 11 test call sites that set the memory flag explicitly; the rest will write a small database into their temporary home.
- The cloud deployment could not be read. A6 therefore leaves the fallback in place under `cloud` topology (`os/IntoChat.Kernel/Dockerfile:75,97`; `os/IntoChat.Kernel/Hosting/RuntimeHostStorageConfiguration.cs:33-37`), with a warning line. The cost: "never silent memory" does not hold for container images until someone answers for the cloud repository, and a desktop set to `cloud` topology by hand keeps the fallback too.
- The Native AOT publish with the SQLite native library runs in CI only for Linux x64. macOS and Linux arm64 are first built by A4's package run and first booted by A11.
- **The ruling on the kernel tarballs meets two facts in the code.** The tarball job builds both architectures on one x64 runner with no cargo step (`.github/workflows/_release-packages.yaml:27,37-49`), and the mesh project copies the build host's library whatever the target (`software/intochat/mesh/IntoChat.Software.Mesh.csproj:39-53`). A cargo step added without the rest of A10 item 5 would put an x64 library into the arm64 tarball.
- **The glibc floor needs a fact from the cluster.** A10 is in M1 and takes the head box's glibc version and CPU features from F2, also M1, which needs a person with a shell there. If F2 has not recorded them when A10 is built, A10 sets the floor from the oldest base the runners offer and builds for the plain arm64 baseline, and F18 confirms both on the box. A10 stays in M1 either way.
- **Gating a pre-release meets one job that does two things.** Attaching the tarballs and pushing the NuGet packages sit in one job that is gated only on a tag (`.github/workflows/_release-packages.yaml:83,122,135`). A16a gates the push step. A mistake there either pushes packages from a pre-release or leaves the cluster with no tarball to install.
- **The vault has no export of clear values.** The one method that returns them is reserved for the secret redactor (`os/IntoChat.OS/Custody/Identity/Vault/VaultNeuron.cs:105-111`), and each value is sealed with the brain id in its context (`:51,118`). A12 adds a narrowly guarded read for the export path, and restore must seal under the brain id the archive carries. E2's move of the vault to the new brain id lands first, in M1.
- **The check for an offline restore cannot rest on a presence file, by what the code shows.** The rulings make it a library call from E4b, usable with the kernel stopped, that holds when the command is run by the kernel's operating-system user. In code a kernel started by the supervisor is handed only the hash of a token that lives in supervisor memory (`os/IntoChat.OS/Program.cs:163`), the validator returns on that hash (`os/IntoChat.OS/Custody/Identity/Accounts/PresenceProofValidator.cs:122-132`) and writes a presence file only when it has neither a hash nor a configured token (`:140-146`). So a packaged desktop has no presence file under its home for an offline command to read, and E4b's call has to decide there by something else. What it answers for a home that does not exist yet, the empty-home case, is E4b's to state too. A12 makes the call and adds no check of its own. If the library call is late, the restore command waits for it; 12a does not.
- **One proof line of A12 runs a milestone after the step.** A12 is in M2 and the peer store arrives with E2a in M3. "The peer store is kept by a restore over data" is run when E2a lands. Until then the step shows it for the device id, the device signing key record and the Iroh seed record only.
- **Where each bundle format keeps its Flutter assets was not opened.** A11's font check needs the place of the font manifest in each of the four desktop bundles; finding it is the first task of that item.
- **A6a's row edit and C-S1 are both in M1.** If C-S1 lands second, it carries the storage status rows over into its pane structure; C's lane reviews the edit in either order.
- **Restore seals under the target's root key from an offline command.** On macOS that is Keychain access from `IntoChat.OS --restore` with no app window. Whether the Keychain prompts or refuses there was not observed; the macOS leg of A12 needs a person.
- **The supervisor's health wait with a wildcard bind is as the review found it** (`os/IntoChat.OS/Program.cs:76,161,189-201`). A9a was dropped because nothing in this design starts the supervisor that way. Whoever later runs `IntoChat.OS --headless` with a bind on every interface will meet it.
- Unifying the home default moves the vault and its key on some Linux machines. A7a refuses to start in the unclear case, which is safe but will surprise someone.
- On the cluster's head box the key, vault and CAS are, by the unit file, in a different folder from graphs and models. Nobody has looked on the machines. Switching to one home without moving them first would make the box look empty. F18's runbook carries this.
- Seven agent pull requests fail the end-to-end job, probably from port collisions. If #1148 does not cure it, the fail-closed release gate from #1111 blocks releases until it is fixed.
- Update in place of an unsigned Mac app has never been shown, and the Keychain may refuse the updated binary. A16 may uncover updater work or force signing earlier.
- A backup under a passphrase is lost if the passphrase is lost. Today's backup key file is lost if the disk is lost. The first is the better failure, but users will notice the change.
- Embedding at activation is slow for a large ledger, and today the embedder returns all-zero vectors when its model file is missing. A8 skips embedding in that case; the fix is C-A5's.
- A6b's ratchet on state types will fail pull requests in other workstreams that change a state type. That is its purpose, but it needs a short note in the contributor guide.
- If the owner chooses the bundled Postgres-wire process: add checksum pinning, a replacement for trust authentication with a fixed password, orphan process and stale lock handling, bundle size on Windows, the source-offer duty of the engine's licence, and a fix for bare-kernel starts.

## Needs from other workstreams

| From | What is needed |
| :--- | :--- |
| **B (UI kit and shell)** | **B8:** review the A14 pull request in `ui/macos/Runner`, which this workstream makes and which lands after B8's pull request 1; say where it lands among B8's later pull requests, and confirm how `AppDelegate` uses the kernel URL and presence token. B8's owner also agrees the visible storage failure in A6a if it uses a shell state. **B11** (M2): the copy scanner, which keeps "signed" and the pgrust label from coming back once A13 and A6 remove them. The removals themselves are in M1, are shown by a search, and do not wait for B11. B's pictures assume four font families; A11's boot check includes that each desktop bundle holds them. Take the UI pull requests handed over in A5. This workstream does not use B13. |
| **C (daily loop)** | **C-A4** and then **C-A5** (with C-A5a) land before A8 in `software/intochat/memory/Internal/BrainMemory.cs`; C-A5 owns the embedding model, the stable fallback and the per-brain key that A8 relies on. **C-S1:** the pane structure through which this workstream makes its own row edits: the storage status rows (A6, A6a) and the backup row with its mark (A12). C owns the Storage pane. A supplies the status text through A6a's contract and makes those edits itself; H adds its own backup row; C's lane reviews both, and the three string edits in `software/intochat/settings/Internal/Panes/GeneralSettingsScreen.cs` (A13). C writes no storage wording of its own and does not take the wording over. C-S1's mark on the export control keeps the Assistant's screen tool away; the check is E4b's. Decide #1133 and #1143 with A5. |
| **D (honest apps)** | **D9** lands before A8 in the same memory file and adds a real delete to the in-memory graph. **D4** (M1): put "signed" and the pgrust label on the list of claims it commits. **D4a** (M2) runs that list through B11's scanner. A13 and A6 make the two removals themselves and do not wait for either. Take the calls and files pull requests handed over in A5. |
| **E (networking spine)** | **E2**, in M1, after A7 and A7a (it depends on both) and before A16a: the device id, the key store (custody-wrapped, owner-only records in one folder), the unique brain id, and the move of the file-level items (the vault and the `brains/owner` folder). It asks no row migration of A6 and takes no backup first. E2 also gives A12 a seam that reads and writes the brain key record and the publisher key record and cannot return the device signing key record or the Iroh seed record. The seam is proven for both restore cases: into an empty home, where the two records go into a new key store, and over a home that holds data, where they replace the two records and the device records stay. **E2a** (M3): adds the path of the peer store folder to A12's never-list, and with it the proof line that a restore over data keeps the peer store. **E4b** (M2): the person-only check. A12 uses it in two forms: the presence check in the handler of an export with vault values, and a library call, usable with the kernel stopped, that a restore makes and that holds for a command run by the kernel's operating-system user. **E4a** and **E4b:** kernel HTTP security beyond the pull requests in A3, before the cluster's kernel keeps real data behind a LAN bind. **E10** (M1): the review of A10's pull request, including the glibc floor, and a verdict on #1121. **E6:** writes the Windows inbound-UDP note in `docs/guides/getting-started.md`; no installer rule is asked of this workstream. **E1:** ADR-0009 and its row in `docs/adr/README.md`; every other correction goes to A15's tracking issue. |
| **F (cluster inference)** | **F18:** the unit, with everything the review raised on A9: an environment file so that no name or address sits in the public repository; `IntoChatOS__Home` set, and with it the setting E4b names, which makes the kernel write a presence file that only the service user can read (a restore on the box is run as that user); the two misleading storage lines removed; the bare kernel started from the linux-arm64 kernel tarball of A16a's pre-release, with no supervisor; the pinned update script that a person runs, which A16 uses with a state check; the on-box move of key, vault and content store into one home before the switch; the statement that a home is local to its box. Size M, per the reviewer. F18 does not wait for A16. **F2** (M1): record the glibc version and the CPU features of the head box; A10 takes its floor from that. **F16:** the personal defaults outside the unit, with the guard fact that fails on home paths and private addresses outside tests: `software/nvidia/spark/NvidiaSparkOptions.cs:16-26`; `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs:104,133` (named by the reviewer, not opened here); `eng/spark/docker-compose.pgx1.yml:60,62,81`; `eng/spark/docker-compose.pgx2.yml:23,25,44`; and, with C, the placeholders at `software/intochat/settings/Internal/Panes/OnboardingViewBuilder.cs:169`, `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs:510` and `software/intochat/settings/Internal/Panes/OnboardingScreen.cs:434`. **F15** relies on the mesh library inside the tarball (A10). **F5** rewrites its own benchmark report; F's other corrections go to A15's tracking issue. F names no companion binary for desktop bundles, and this workstream no longer asks for such a list. Provide a person with a shell on the head box for A16. |
| **G (knowledge loop)** | **G13:** send document corrections, including the benchmark wording under owner decision 6, to A15's tracking issue. **G5** signs with the publisher key record in E2's key store, which A12 carries in every archive; G makes no second key. If a G step keeps knowledge content as plain files under the home, that step adds one named entry to A12's allow-list. |
| **H (storage on the cluster)** | Reuse A12's archive format unchanged and build no second format. **H2:** send the file as A12 wrote it, and leave the vault entry out by default, with a switch (owner decision 11). **H4:** fetch, check with A12's verifier and hand over to A12's restore command. There is no restore screen; the Settings backup row shows the command and the sentence that a restore is a move and not a copy. A restore over a home that holds data keeps the machine's device key, Iroh seed, peer store and root key, so the machine keeps its device id and its pairings and does not pair again; only a restore into an empty home makes a new device (A12, 12b item 5; DESIGN.md 6.12). There is one outcome per case, not two to choose between. H adds its own backup row to the Storage pane through C-S1's pane structure, and C's lane reviews it. **H6**, if it is built, reuses a derived key through the two-level key layout and asks for nothing more in the format. Send H's correction line to A15's tracking issue. |
| **All** | Branch from `master` only after A4, one worktree each, and open pull requests to `master` so the required `ci` check runs. Do not change the codec or `[Id]` numbers of a persisted state type without a migration once A6b is merged. Do not edit VISION.md, AGENTS.md or an accepted ADR; send the line to A15's tracking issue (E1 and F5 excepted, as above). |
| **A person outside the workstreams** | Whoever comes to answer for the cloud repository (owner decision 10). No step of this workstream waits for that person; the list below says what does. |

**Waits for the cloud owner.** None of these blocks a merge or a milestone (DESIGN.md 6.13).

- Turning the refusal to start on for container images (A6, item 6). Until then they keep today's fallback, with a warning line.
- Whether a pre-release here may ever trigger a release of the cloud repository. A16a gates it off.
- No type in `sdk/IntoChat.Sdk.Cloud` or `sdk/IntoChat.Sdk.Connectors` is deleted by this workstream. A7 changes how `sdk/IntoChat.Sdk.Cloud/Boot/PresenceFile.cs` finds the home and removes nothing.

## Changes in the reconciliation pass

There were two passes. Each applied a set of rulings, and DESIGN.md contains both sets.

**First pass.** The rulings R1 to R16 settle what the builder check and the consistency check found; DESIGN.md sections 6, 8 and 10 contain them. Item numbers such as 3.5 are the consistency check's; "builder 2" is the builder check's question 2.

| Change in this file | Behind it |
| :--- | :--- |
| A9a (supervisor health probe) dropped. A9 now says what the cluster runs: the bare kernel from the linux-arm64 tarball, one kernel on the head box, no supervisor, no self-update. "Both Sparks" replaced wherever it meant a kernel (Goal, A6, A6a, A7a, A16, scope lists, Risks, Needs). | R7; 3.4, 4.7; builder 5 |
| A10 widened to the two Linux kernel tarballs, with staging per runtime identifier, a glibc floor and per-target `cargo test` and `cargo deny`. Size S to M. Fact 35 added. | R7; 3.6, 2.13 |
| A11 also boots the two kernel tarballs (item 7). | R7 |
| A4's manual run no longer skips the packages job. | R7; 3.5 |
| New step A16a: first pre-release at the end of M1 on a preview channel, with `:latest`, the package push and the cloud trigger gated off and the tarballs still attached. A16 keeps the second pre-release, the update in place on two Macs, and the cluster update by F18's script with a state check. F18 depends on A16a; A16 depends on F18. Fact 36 added. | R7, R16; 3.5, 2.10 |
| A12 rewritten to DESIGN.md 6.12: what is always in, what the caller can leave out, what is never in; brain key and publisher key carried; vault values re-wrapped and the root key never copied; a stated key-derivation cost, a least passphrase length and a header with no names; restore into an empty home or, after a person-only confirmation, over a home that holds data; "a move, not a copy" said by the command; format fixed in M2 for H. Depends on E2 and E4b. Facts 38 and 39 added. | R6, R1, R5; 3.7, 4.1, 4.2, 2.14; builder 2 |
| A12 no longer offers B13's file chooser. | R9 |
| An export with vault values goes through the person-only check. This is this file's reading of DESIGN.md 6.6, flagged under "Calls the designer made" and Risks. | R1 |
| Row migration removed everywhere: A6b item 3, A7a, "Not in scope", Risks, and the E row of Needs. E2 is named as an M1 step that follows A7 and precedes A16a. The risk "rows keyed `owner`" is replaced by "if E2 slips, preview data may be reset". | R5; builder 4 |
| A6 item 6 and its done-when: no written confirmation from the cloud owner is required. The refusal ships in desktop and cluster builds; container images keep today's behaviour under `cloud` topology. A "Waits for the cloud owner" list added. Fact 37 added. | R13; builder 6 |
| A8: the order in `software/intochat/memory/Internal/BrainMemory.cs` is C-A4, C-A5, D9, A8, G2a; A8 depends on D9 and must not bring back what Forget removed; the per-brain key is C-A5's. | R9; 3.16 |
| A15 takes corrections from every workstream; E1's ADR-0009 with its index row and F5's report are the two exceptions. The section 14 statement now follows the rewritten master (an inference service and not a compute pool; signed knowledge files; the tunnel's limits) and states only what was built. | R9; 1.14, 7.13 |
| A14 names B8. Needs rows name the step on the other side: B8, B11, C-A4, C-A5, C-S1, D4, D9, E1, E2, E2a, E4a, E4b, E10, F2, F5, F15, F16, F18, G5, G13, H2, H4, H6. | R9; 3.1 to 3.17 where they name this file |
| Milestones restated: A5 in M1, A16a in M1, A9a gone, A14 in M2, A15 in M4. The header table and the step table agree. | R16; 2.7, 2.8 |
| Step count stated once, at the top of Steps: 20 steps, 3 S, 11 M, 6 L. | R12; section 6 of the consistency check |
| "Decisions for the owner" mapped to decisions 1 to 12 of DESIGN.md section 10. Added: the preview (2), who answers for the cloud repository (10), vault values in a backup that leaves the machine (11). Removed: how the cluster is updated, and the questions 6.12 and 6.2 settle. | R6, R7, R13, R14; builder 7 |
| Review tables brought in line with the steps: problems 6, 9, 10, 13, 14, 15 and 17; missing steps 8, 10, 11, 12 and 14; the size lines for A9, A10 and A16; five rows of the cross-workstream table. | 4.7 |
| Wording: one sentence near the top on the two commits; bare file names replaced by repository-relative paths; the sentences that pointed at one teammate reworded; "is proven" removed where it read as a claim; "today" and "within the day" removed from an owner option. | R12; 5.4, 5.5, 7.15 |

**Second pass.** The rulings R17 to R48 settle what the recheck after the first pass found, and amend R16. DESIGN.md sections 6.2, 6.3, 6.5, 6.6, 6.12, 8, 9 and 10 contain them, with a new section 15. Item numbers here are the recheck's.

- **Restore (A12, 12b items 5 and 6).** The two cases are stated as DESIGN.md 6.12 now has them: into an empty home the machine is a new device that pairs again; over a home that holds data it keeps its device key, Iroh seed, peer store and root key, and only the brain's data is replaced. A "Who may start it" line is added: the check is E4b's library call, usable with the kernel stopped, for a command run by the kernel's operating-system user; "reads the presence file" is gone. The command prints the move sentence before it starts, and the Settings backup row shows the sentence and the command. "No restore screen" is said in the step and under "Not in scope". Done-when: the proof that the peer store is kept runs once E2a exists; both cases go through E2's seam; a line for the sentence. R17; 1.1, 1.2, 3.14, 4.6, 7.1, 7.2.
- **Export with vault values (A12, 12b item 4).** It is person-only by DESIGN.md 6.6 and no longer this file's own reading. The check is E4b's presence check in the handler; C-S1's mark is named as not the check. The call and the risk that flagged it are replaced; three questions moved to "Settled by the rulings". R18; 1.4, 7.1.
- **The key store (A12, and wherever E2's store is named).** "Key file" became "key store" in the header notes, Approach, "Not in scope", A7, A12 and the E and G rows of Needs. The never-list names the device signing key record and the Iroh seed record, not the store as a whole; the brain key and the publisher key are records of their own. R19; 1.5.
- **A14.** Made by workstream A in its own pull request, reviewed by B8's owner, landed after B8's pull request 1: header table, step table, heading, opening paragraph, Depends on, "Not in scope", two review rows and the B row of Needs. R27; 3.5.
- **The Storage pane (A6, A6a, A6b).** A6a gains item 4, the storage status contract, with a done-when line, a Files entry and a dependency on C-S1; its title changes. A6 item 3 and A6b item 3 point at it. The C row of Needs no longer says C takes the wording over. R31; 3.10.
- **A10.** F2 records the head box's glibc version and CPU features and the floor comes from that. E10 is the review of A10's pull request, in M1, so nothing in the done-when waits for a later milestone. Opening paragraph, item 6, done-when, Depends on, the glibc risk, a review row and the E and F rows of Needs. R32, R43, R16 as amended; 3.12, 4.1, 7.5.
- **A11.** Item 8 added: each desktop bundle holds the four font families. Reuse, Files, done-when and the size note follow. R37; 3.18.
- **Companion binaries.** The ask is dropped from the F row of Needs. R38; 3.19.
- **Windows inbound UDP.** E6 writes the note; "Not in scope" and the E row of Needs say this file has no step for it. R39; 3.20.
- **E2 depends on A7 and A7a.** Header note, Approach, A7, A7a and the E row of Needs say so in the same words. R42; 3.23.
- **The claims check.** The B and D rows of Needs name B11 (M2), D4 (M1) and D4a (M2). A13's M1 proof is a search, and neither A13 nor A6 waits for the scanner. R22; 7.4.
- **The presence file on the box.** The F row of Needs names the setting that E4b names and F18's unit sets. R33; 7.5.
- **Wording.** The commit hash is gone from fact 2 and the file says "the 2026-12-30 commit"; the two sentences about telling one person are removed (owner decision row 1, Risks). A16a's Files line names `docs/guides/getting-started.md`. "The real engine" became "the engine in use", and "already coded" became "in the code" (A13 and review row 21). One sentence at the top of Steps says that sizes are for planning. R46, R12; 5.4, 5.5, 5.7.
- **Milestones and count.** No step of this file moved. The header notes that E10 is in M1. The count is restated at the top of Steps: 20 steps, 3 S, 11 M, 6 L, unchanged. R16 as amended, R12; section 6 of the recheck.
- **Calls and Risks.** Two calls recast (export, restore) and two added (where the contract sits, what the font check reads). Risks added: what the code shows about the presence file under the supervisor; the one proof line that runs after A12; where each bundle keeps its Flutter assets; the order of A6a and C-S1. R17, R18, R31, R37.

Rulings with nothing to change in this file: R20, R21, R23 to R26, R28 to R30, R34 to R36, R40, R41, R44, R45, R47 and R48. This file never named the tunnel seam's key (R30).
