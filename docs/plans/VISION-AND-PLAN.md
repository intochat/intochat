# IntoChat: one vision and one implementation plan

- **Status:** Approved by the owner on 2027-01-02, for local work on `mac-optimizations`. The actions in 3.8 still need their own yes.
- **Date:** 2027-01-02. Read against branch `mac-optimizations` at `2253ef5130`.
- **Replaces:** the 30 documents added by that commit (the production readiness design with its eight workstream files, and the app product briefs). They stay readable in git history at `2253ef5130`.
- **Long-term direction:** `VISION.md` and `docs/v2/README.md` stay. This file says what is built next. Step A15 corrects those two at the end, so that they describe what then exists.

**How to read it.** The owner needs Part 1, the milestone table and 3.8 (actions that need their own yes) in Part 3, and Part 6. A builder reads Part 2, then the batch in Part 3, then only the cards for that batch in Parts 4 and 5.

| Part | What it holds |
| :-- | :--- |
| 1 | Vision: what we are making, for whom, what is true today, what counts as done or failed |
| 2 | Shared rules R1 to R16. They bind every step |
| 3 | Order, gates, where each proof runs, risky actions |
| 4 | Step cards: A base, B kit and shell, C daily loop, D honest apps, E networking, F cluster, G knowledge, H storage, S shared app work |
| 5 | App cards: one per app |
| 6 | Decisions for the owner, each with a recommendation |

---

## Part 1. Vision

### 1.1 In one paragraph

IntoChat is a home window where a small team asks an assistant to do work, sees it work, approves what matters, and finds the result again tomorrow. It runs on the person's own computer. It uses the team's own two GB10 machines (the "Spark cluster") as its main brain. It pairs devices directly, with no outside VPN. Each app in it does a few jobs fully, works the same for a person and for the assistant, and never shows something that is not true.

### 1.2 Who it is for

A team of two to five people who build IntoChat and use it every day. Macs come first. Windows and Linux keep working. The first outside readers are developers, at the pre-release that ends M1.

### 1.3 The four promises

1. **It keeps your work.** Chats, settings and memory survive a restart on every way the app can start. A backup can be restored.
2. **It is honest.** Every screen is Ready, marked Preview, hidden, or deleted. Nothing invented is shown. A check keeps it so.
3. **The assistant is useful and under control.** It reads and uses the apps through the same verbs a person uses. It asks before anything that deletes, overwrites, spends, sends out, installs, or listens. Only a person can approve.
4. **The team shares what it owns.** One pairing and one revoke button cover computing on the cluster, encrypted backup on the cluster, and knowledge passed between people as signed files.

### 1.4 What is true today

| Area | Today |
| :--- | :--- |
| Saved data | Chats, settings and memory live in RAM unless a separate Postgres runs. No release ships one, and the kernel does not say so |
| Release | The client release workflow does not parse. `master` is red for a formatting error. 44 agent pull requests are open, seven of them security fixes |
| Screens | The visual language is sound. A few shared causes make screens look bad: rows wrap, heights are ignored, pages have no frame, and the Appearance settings are thrown away by Flutter |
| Apps | Several apps show demo data beside a real store they never call. In Tasks and Notes, the window and the assistant work on different copies |
| Assistant | The approval question is shown and the answer goes nowhere. Chats never reach memory. Long chats are not trimmed to the cluster model's 12,288-token window |
| Networking | A real Rust Iroh library exists and the app never starts it. The pairing codes on screen are fixed text |
| Cluster | The only access check is "the address is private". It has no queue, one voice call for everyone, and personal paths in its defaults. It cannot be rebuilt from the repository |
| Knowledge | One tested merge engine that the product does not call. Ten shipped knowledge packs are placeholders with invented counts |
| Identity | Every default install has the same brain id, `owner`. Any local process counts as the person |

### 1.5 The apps

| App | The job | M1 | M2 |
| :--- | :--- | :--- | :--- |
| Chat | Ask on a chosen model, watch and approve the work, return to earlier chats | Ready, but approving an action and attaching a file arrive in M2 | Ready |
| Settings | Choose what answers, make IntoChat yours, keep its keys and data | Ready | Ready |
| Setup and key sheet | Three steps from first launch to a working chat; the one place a person types a secret | Ready | Ready |
| Command Center | Open any app or Settings page from the keyboard, or hand the text to the assistant | Ready | Ready |
| Files | Find, read, open and tidy files in allowed folders | Ready | Ready |
| Calculator | The same exact answer for a person and the assistant, one shared history | Ready | Ready |
| Notes | Write short documents, keep them, find them; the assistant works on the same notes | Preview | Ready |
| ArtCraft | Get back to a file in its studio and let the assistant edit the open file | Preview | Ready |
| DevTools | For the team that builds IntoChat: open the developer pages this build serves | Preview | Preview |
| Tasks | One to-do list that the person and the assistant both read and write | Hidden | Ready |
| Memory | See, correct and remove what the assistant remembers | Hidden | Ready |
| Calls | Talk to the assistant and read back what was said | Hidden | Ready if M2 has room |
| Browser | Search the web and read a page as clean text | Hidden | Tools; window if M2 has room |
| Markdraw | Diagrams the assistant draws and a person corrects | Hidden | Ready if M2 has room |
| Marketplace | Install and remove what IntoChat can download | Hidden | Preview |
| Data Studio | Look inside a database file, read only | Hidden | Hidden |
| Gallery | Pictures. The job moves into Files later | Deleted | Deleted |
| Spaces | The window is deleted; the package stays as the friends service | Deleted | Deleted |
| Mesh Devices | The invented screen is deleted; M3 builds the real "Devices" screen | Deleted | Deleted |

### 1.6 Goals

- **G1.** Every install keeps its data across a restart, and says truthfully where it is kept.
- **G2.** One green branch, a release that builds for macOS arm64, Windows x64, Linux x64 and Linux arm64, and a check that the package starts.
- **G3.** Shared screen faults are fixed once, and a picture test shows a visual regression before it lands.
- **G4.** Chat, Settings and the assistant do what they show.
- **G5.** Every app is in one declared state, and no listed screen says something untrue.
- **G6.** Each install has its own identity. Two installs pair inside the app, and access is decided per device and per scope.
- **G7.** The cluster serves the team fairly, reports its real state, is tuned by a recorded experiment, and its setup is written down in the repository.
- **G8.** One knowledge loop a person can watch: an answer verified on one install becomes a signed file, changes the next answer on another, and can be removed.
- **G9.** The vision documents say what really exists.

### 1.7 Not in this plan

- v2 parts nothing would use yet: `MeshValue`, `MeshRef`, `MeshCow`, erasure coding, reciprocity and causal ledgers, mixnets, attestation, wallet, commons.
- A cluster of kernels, a team brain with shared private memory, memory sync between a person's devices.
- Shared rooms and messages between people. Video calls.
- A desktop app attached to a kernel on another machine. A phone client. Windows and mobile signing. App stores.
- Chat routing by synapse weights, calibrated decision heads, one request spread over several people's GPUs.

### 1.8 The plan has failed if, at the end

- a listed screen claims something untrue;
- data is lost on restart, or the app claims durability it does not have;
- a remote device, or a local process without the presence token, can act as the person;
- the assistant can approve its own calls, or press a control that pairs a device, grants a share, imports a knowledge pack or reveals a secret;
- a speed figure is reported without the raw results behind it;
- knowledge leaves a machine with the person's own prompt text in it, unseen and unapproved.

### 1.9 The approach

Fix the base. Fix the shared screen causes and make every screen honest. Build identity, pairing and per-device scopes once, in the product's own mesh. Computing, storage and knowledge then each become one scope on the same pairing. Tuning the cluster runs beside this as a measured experiment.

Two other ways were rejected. Sharing the cluster through a login and a third-party VPN is faster, but keeps the VPN and is built twice. Redesigning every screen first shows more, but rebuilds apps nobody uses yet and puts sharing last. One thing is taken from the first: the cluster gets named callers and a fair queue on the local network before pairing exists.

---

## Part 2. Shared rules

Every step follows these. A card does not repeat them.

**Repository rules.** `AGENTS.md` binds every step. The ones that bite most often: `framework/src` is frozen (only optional step G14 may touch it, and only with the owner's yes). Configuration lives only under `IntoChatOS:Software:<owner>:<name>`. Every surface is a C# `Screen<TState>` rendered by Flutter, with colours and type from the exported tokens. Wire types in `sdk/IntoChat.Sdk.Cloud` and `sdk/IntoChat.Sdk.Connectors` stay backward compatible. Native AOT with no suppressions. `TimeProvider`, never the system clock. No `ConfigureAwait(false)` in grains. Code that is replaced is deleted in the same change.

**R1. One state store on every device.** Grain state is kept by an SQLite store inside the kernel, on desktops and on the cluster's kernel. Postgres is used only when someone supplies a connection string. Memory storage is used only on explicit request. Otherwise a kernel that cannot open its store refuses to start, and a person can see why.

**R2. One identity model, before the first build that keeps data.**
- At first run each install creates a **device id** and a **device signing key**, sealed by the existing custody layer in one key store, and asks once for a **display name**.
- Each new home gets a **unique brain id** in place of `owner`.
- The same key store holds the Iroh seed, the brain key and a **publisher key** that signs knowledge bundles, each as its own record. The publisher key belongs to the person's brain, not to the device. Its public half is named on the signed device card.
- Peers are keyed by device id, never by brain id.
- There are three kinds of peer. **Own device:** the same person's second machine, full trust. **Shared box:** a machine with no screen, such as the cluster's kernel. The person's machine holds scopes on the box; the box gets nothing from that person's brain and is never a trusted publisher. **Another person:** nothing by default; each share is a separate switch with a limit.

**R3. One transport.** The Rust Iroh library is kept and finished (ADR-0009). One new protocol, `intochat/tunnel/1`, carries HTTP, server-sent events and WebSocket to the kernel of a paired peer and ends only there. Callers use one seam that gives an HTTP handler and a WebSocket connection for a device id. There is no local listening port. The mTLS listener on port 7443, the old envelope protocol and the mock WireGuard fields are deleted.

**R4. Access is decided at the far end.** The far end knows the caller from the QUIC handshake and reads that peer's scopes and limits from its own peer record. Signed grants are not sent. Six scopes: `compute.infer`, `compute.voice`, `compute.image`, `storage.backup`, `knowledge.read`, and the internal `mesh.envelope`, which only an own device holds and which is never shown as a share. A request that arrives by tunnel is refused unless its route declares a scope the peer holds. One exception: an unpaired node may reach the pairing hello route, rate limited, while the person has a pairing window open. A tunnel connection carries a non-loopback address, so every "loopback means owner" check fails closed.

**R5. Peers survive a restart.** The peer directory is a small file-backed store beside the key store, loaded at kernel start. It does not depend on grain storage.

**R6. Things only a person may do.** "In person" means the caller holds the kernel's presence token: the desktop shell, or a command run by the kernel's own operating-system user. A process that merely connects on loopback is an agent. Person only:
- answering a tool approval, or a question a task is waiting on;
- opening a pairing window, confirming a pairing, changing or revoking a peer's scopes;
- answering the secret prompt; exporting an archive that includes vault secrets;
- starting a restore; choosing where backups go and whether they carry vault secrets; deleting a backup held on another machine, or letting another device read it;
- marking an answer "Worked"; exporting a knowledge pack; consenting to a bundle import, trust in its publisher included; publishing to a shelf;
- finishing setup; changing which folders may be read or written.

One check, built in E4b, is used everywhere. A separate mark keeps the assistant's screen tool away from these controls. The mark is never the check itself. Any program that runs as the kernel's user can read a presence file, so a tool that runs shell commands must always ask for approval.

**R7. One knowledge format.** The signed `.intochatskill` bundle. In this plan it carries text only: rules, notes, and question-and-answer recipes. Import refuses scripts, compiled heads and weight blobs.

**R8. One readiness property.** A screen declares `Ready`, `Preview` or `Hidden`. Hidden sets the existing `Headless` flag, and every way of opening a screen refuses it. A package with no screen is on or off by the existing `Enabled` switch. There is no third mechanism. When an app turns visible in M2, its card adds it back to the app list in `KernelFullSystemDurabilityFacts.cs` (D2 explains that list).

**R9. One owner per shared file.** Part 3 lists the files that force one lane and the order in which steps edit them. Two worktrees never edit the same one at once.

**R10. Usage.** The Usage app and its meter are deleted. Billing lives in Settings. Use of the cluster is counted per device as a small daily total in the cluster's own store and shown on the cluster card in Settings. No prompt text and no request log are kept.

**R11. The third-party VPN.** Its address range stays allowed as a visible line in the site configuration until the two-machine test outside the local network has passed (E11). Then the gateway stops listening on every interface (F15a). A way to reach the boxes without IntoChat is kept for repairs, for good.

**R12. What a backup holds.**
- Always: the state database, the content store, graph files, the brain key, the publisher key, the knowledge registry, installed packs and shelf content.
- Never: the device signing key, the Iroh seed, the peer store, the machine's root key.
- Vault secrets: included in an archive written to a local file; left out by default when it is sent to another machine, with a switch.
- Restore is a command run while the kernel is stopped. There is no restore control on a screen. Into an empty home, the machine becomes a new device and pairs again. Over a home with data, after a person-only confirmation, the machine keeps its own identity and pairings. If the archive is from another brain, other devices still hold this machine's old brain and publisher keys: pair own devices again, and expect its knowledge packs to show as from an unknown publisher. A restore is a move: two live installs with one brain id are not supported, and the app says so.

**R13. The cluster is one IntoChat device.** The head box runs the bare kernel from the linux-arm64 tarball under systemd, updated by a pinned script that a person runs. The worker box runs no kernel. Nobody has answered for the private `intochat/cloud` repository. Until someone does, cloud wire types are kept (unused ones marked obsolete), container images keep their current storage behaviour, and no step waits for it.

**R14. One pattern for every app.**
1. One store owns the data: a grain behind the package's contract. The screen is a view of it and keeps only selection, search text and an unsaved draft.
2. A person's click and an assistant's tool call the same contract verbs.
3. Every control has a stable key and a real label, so the generic screen tools can use it.
4. An app adds typed tools for its core jobs only, at most six. Names are `<app>_<verb>` or `<app>_<noun>_<verb>`.
5. A tool asks the person before: delete, overwrite (replacing a file on disk or the whole body of a saved item), spending, sending data off the computer, installing code, using the microphone. Nothing else asks. No such tool ships before C-A1 and C-A2.
6. An open screen shows an assistant's change at once. The store keeps a list of open screens and tells them after a write, as Chat does today.
7. A list returns at most 50 items with no bodies. A read returns a bounded amount and says when it was cut.
8. The assistant sends at most twelve tools per turn. Three are fixed: search, read a screen, act on a screen.

**R15. Rules for every screen.**
1. A page frame, one toolbar row, and a list or a list with a detail pane. No new layout node.
2. One primary button.
3. Status in words, and only when something is not normal.
4. No badge without a function. No engineering terms, LAN addresses, drive letters or package names. The one exception is the cluster address in Settings and Setup, which a person must confirm.
5. An empty state, a no-results state and a load-failed state, each with one next step.
6. A person's own delete asks once, names the item, and says whether it can be undone.
7. No seeded demo rows.
8. Typing does not save on every key. A draft is held and written on a pause.
9. Shortcut labels come from the client, and appear only when the shortcut works.
10. A default and a minimum window size, checked at the minimum.

**R16. One branch.** All work lands on `mac-optimizations` in small commits, one step or app list at a time. Nothing is pushed straight to `master`. Part 3 has the working rules.

---

## Part 3. Order, gates and proofs

"Chat M1" means the M1 work list on the Chat app card. "Item 2" is an item of that list. "A, then B" means A lands first. Some ids have no step card, because their work is inside an app card:

D5 = Calls M1. D6 = Tasks M2, and D6a is its item 7. D7 = Files M1. D8 = Calculator M1. D9 = Memory M2 items 1 to 3. D10 = Notes M1 and Browser M1. D11 = Marketplace M2 items 1 to 6. D12 = DevTools M2. D13 = Markdraw M2. "A12" alone means A12a and A12b.

| Milestone | What exists at the end | Gate |
| :-- | :--- | :--- |
| **M0** | A repaired base: the automatic checks pass and every package builds. Nothing new to see in the app | `ci` is green on the branch. A release run with no tag builds four desktop packages and two kernel tarballs |
| **M1** | A first build for outside developers: it keeps its data, and the apps are in the M1 states of 1.5. Not yet: approving actions, backup, pairing | A published pre-release. A chat survives a restart on a Mac. No cloud release, `:latest` move or NuGet push |
| **M2** | Apps that do real work, in the M2 states of 1.5, with approvals, automatic memory of chats, and backup and restore. Nothing is published | The daily-loop checklist (C-V1) passes on a packaged Mac build |
| **M3** | Devices that find and trust each other on one network. Across networks needs the optional relay (1.14) | A Mac pairs with the cluster and chats with no typed address; the owner checks it on a packaged build |
| **M4** | Knowledge files shared between people, encrypted backup on the cluster, and a second pre-release. No final release is in this plan | A real upgrade from the first pre-release keeps the data |

### 3.1 Working on one branch

1. **Main folder.** It stays on `mac-optimizations`. IntoChat runs from it: do not stop it, and do not build Debug there.
2. **Parallel steps.** Each gets its own worktree and a short-lived local branch: `git worktree add <path> -b work/<step> mac-optimizations`.
3. **At most three worktrees.** The disk has 63 GB free and one Release build takes 11 GB. In a wide batch, take steps in the order listed.
4. **One landing agent.** It rebases a finished step onto the branch tip, runs the step's tests again, and adds it by fast-forward or cherry-pick. No merge commits: `master` refuses them.
5. **One push per batch.** `ci` takes up to about 43 minutes, and a new push cancels the run in progress.
6. **Commit message.** Step id, what was deleted, the check output, and `Closes #<n>` where an issue or pull request is replaced.
7. **Golden pictures are never merged by hand.** Rebase, then make them again with B2's container command.
8. **A red gate stops the next batch from landing.** Work in worktrees may go on.

**The one pull request.** With the owner's yes, open one draft pull request from `mac-optimizations` to `master`. It makes `ci` run on every push. Without it, run `gh workflow run ci.yaml --ref mac-optimizations` after each push. Nothing is pushed straight to `master`.

**Agent pull requests.** Pick them one at a time: `git fetch origin pull/<n>/head`, then cherry-pick. Three need a hand merge: #1136 after #1126 (three sandbox files, keep both checks), #1108 after #1110 (`artcraft-images.yaml`), #1125 (`MarketplaceScreen.cs`).

**Landing on `master`.** Needed before A16a and A16; recommended at the end of M2 and M3 too. Each landing needs the owner's word (Decision 1.7). Scheduled workflows run only from `master`, and a new workflow can be started by hand only once its file is there. A squash or rebase landing gives the commits new ids. So after each landing, check that nobody has unlanded commits on the branch, push a tag of the old tip and restart `mac-optimizations` from `master`. Rebase worktrees still in work, such as E4b, onto it and close the rest. That takes one forced push (`--force-with-lease`), on the owner's word. If the owner allows merge commits for this pull request, no restart is needed.

### 3.2 Baseline

Measured on 2027-01-02 in a clean clone at `2253ef5130`:

- Release build: 0 warnings, 0 errors.
- Tests: 616 unit, 97 architecture, 16 integration, 3 eval, 5 calculator, 132 Flutter.
- All pass once `native/intochat_net` is built, except `DocHygieneFacts`. The planning documents broke that one, and the first commit of this plan repairs it.
- The end-to-end project was not run.

A step may not leave fewer passing tests than this, unless its card deletes the test.

### 3.3 Batches

**Common gate for every batch** (`AGENTS.md` section 4): Release build; architecture tests; tests of the packages touched; kernel AOT publish if the kernel, DI, codecs or serialization changed; `generate_wire.dart --verify`, `flutter analyze` and `flutter test` if `ui/`, `design/` or `sdk/IntoChat.Sdk.UI/` changed; one push; green `ci`. The Gate column lists only what comes on top. Each card's "Done when" also applies.

**M0**

| Batch | Steps | Order and shared files | Gate |
| :-- | :--- | :--- | :--- |
| 0 | This plan committed, the 30 documents it replaces deleted, `docs/README.md` links here. A1. Owner's answers | | Clean tree, one session, `DocHygieneFacts` passes |
| 1 | A2 | | First green `ci` on the branch; no failed `_release-clients` run |
| 2 | A3, first seven. Beside it: E1, B5a, F1a, F2 (a person on the boxes) | A3 one pick at a time | Anonymous POST to `/api/os/updates/apply` is refused; the reader's name is recorded |
| 3 | A4, then A3's last three | `_release-clients.yaml`, `_ci-dotnet.yaml` | Dry run for six platforms; manual release run gives all six artifacts |

**M1**

| Batch | Steps | Order and shared files | Gate |
| :-- | :--- | :--- | :--- |
| 4 | Data Studio M1 item 1, then A7. D1. C-A7a. C-C1, then C-C3. F1 code, F2a, then F1's check on the box. Setup M1 items 1, 2, 4, 5, 6, then B1. A5 starts | `ChatScreen.cs`: C-C1, C-C3 | Data Studio opens no `orleans.db`; one home folder |
| 5 | A7a. D1a. B1a. F7. C-A0a. A5's picks land | B1a after C-C1, C-C3 and D1 | An old home moves and opens with its data; hidden screens are refused |
| 6 | **One joint change:** D2, C-S5, Gallery M1, Spaces M1, Mesh Devices M1. Then E2 (not its display-name row). Then F6, B2 | The joint change starts by deleting `tests/IntoChat.Tests.E2E/Browser/**`. D2's owner makes the only edit to the shared end-to-end lists and the eval cases. Settings rows of Spaces and Mesh wait for C-S1 | 50 eval cases; durability test passes; brain id is not `owner` |
| 7 | D2a. D3, then D3a, then D3b. M1 lists: Notes, Browser; after D2a: Memory, Calls; after D3: Tasks, Markdraw, Marketplace, DevTools; after D3a: rest of Data Studio. F8, then F9 | `ChatScreen.cs`, `FileAssociationCatalog.cs`: D2a only. `MarketplaceStoreCatalog.cs`: Marketplace only. `SemanticToolBeltSteps.cs`: D3 only. `IntoChat.slnx`, `IntoChat.Kernel.csproj`: D3a | No Qdrant; no canned connector tools; every manifest matches its code |
| 8 | C-S1 (with Spaces M1 item 6), then A6. B3, then B5 | `SettingsScreen.cs`: if C-S1 is late, A6 goes first | Chat, settings and memory survive a kernel restart |
| 9 | C-S2, E2's display-name row, A6a, F10, in that order. A6b. A10 with its review E10. B4, then C-C5 | Settings package: one lane | Two tarballs and four packages hold the native library; a failed storage probe is shown |
| 10 | D4, then C-S6, S3, S4. B6. A13 wording. A6c. After D4: Calculator M1, Files M1, ArtCraft M1; then D14 | `ModelRegistry.cs`, `ProviderHttpClients.cs`: S3, S4. D14 goes last: it compares the full list of settings rows | Claims list committed; `artcraft_save` and both `gridcraft_*` tools are off the Assistant; a stopped cluster gives a plain error and a true model name |
| 11 | M1 lists: Chat, Settings, Command Center; then Setup item 3 | Refresh the onboarding fixture once. B2's golden check becomes required | All M1 states as decided (1.3); goldens green |
| 12 | Landing on `master`. A16a. C-V1, first pass | | **M1 gate** |

**M2**

| Batch | Steps | Order and shared files | Gate |
| :-- | :--- | :--- | :--- |
| 13 | E4b. C-A0, then C-C4, then C-A4. B7, B9, B11. B8 part 1. Marketplace M2 items 1 to 6, then G1 part A, then G4. A12a. F2b, F11. C-S3, C-S4 | `ChatScreen.cs`: B8 part 1, C-C4, C-A4 | A local process without the presence token cannot do a person-only action |
| 14 | C-A1, then C-A2. C-S1a, then S9. C-A5, then C-A5a. B13, then A14, then B8 parts 2 to 5 (after C-S1a), then S7 and B12. A12b. F3, then F12. G1 part B, then G4a. D4a | `MarketplaceScreen.cs`: G1 part B, G4a | Approve and deny work in the app; an offline restore gives the same brain; new homes start with chosen folders only |
| 15 | C-A3a, C-A3b, C-C2, F12a, in that order. S1. Memory M2 items 1 to 3. F11a. F16, then F13 and F17. A11 | `NvidiaSparkOptions.cs`: F16, F13. S1 lands with an exception list: Tasks, the remaining ArtCraft tools, and `memory_remember` | Boot check is green for four packages; C-A3d's first tool-selection time is taken before S2 lands |
| 16 | C-A3c. S2, then C-A9, then S8. A8, then G2a. **One joint change:** S5 and Tasks M2. S6. F14. F18, then F18a. F4, then F5 | `AssistantOptions.cs`: C-A3c, S2, C-A9, S8. Tasks leaves S1's exception list | Every screen press asks; the cluster unit runs as its service user; F13's check on the box is closed after F18 |
| 17 | C-A3d, then Calculator M2. M2 lists: Chat, Command Center, Files, Notes, rest of Memory; Settings, then Setup. G3 after Chat M2. G1 part C after C-A3d. Optional: F3a | `ChatScreen.cs`: Chat M2, G3. Memory turns Ready only here | Tool-belt time measured and its limit agreed |
| 18 | M2 lists: Browser (tools, then window), ArtCraft, then rest of Marketplace; Calls, Markdraw, DevTools, Spaces, Mesh Devices, Data Studio. Optional: D14a, F4a; B9a, then B10 and S10 | `ArtCraftBundleProvisioner.cs`: ArtCraft, Marketplace | A cut app stays Preview or Hidden, and its state says so |
| 19 | C-V1, second pass. Landing on `master` (recommended) | | **M2 gate** |

If M2 is late, cut in this order: Markdraw, Browser window, Calls, Marketplace, Notes (Decision 1.1). For Marketplace, only batch 18's part can be cut: G1 part B, G4a and E5 wait for batch 13's part.

**M3**

| Batch | Steps | Order and shared files | Gate |
| :-- | :--- | :--- | :--- |
| 20 | E2a, E12 | | Peer records survive a restart; A12b's proof that a restore keeps the peer store runs |
| 21 | E3, then E3a | `MeshHttpEndpoints.cs`: E3, E5, E7, E7a, H1 | Two kernel processes reach each other |
| 22 | E4, then E6 | `iroh_node.rs`: E4, E6 | An unpaired node is refused in Rust |
| 23 | E4a | It walks every route, B13's included | Default deny holds on every mapped route |
| 24 | E5 | After G4a | Port 7443 is gone |
| 25 | E7, with the new Devices screen | `ui/macos/Runner`: one lane | Pairing works between two machines |
| 26 | E8, then E7a. Optional: E6a | | Revoking stops access |
| 27 | F15 part 1, then E9, then F15 parts 2 and 3. Landing on `master` (recommended) | `SparkClusterStore.cs`: E9, F15 | **M3 gate** |

**M4**

| Batch | Steps | Order and shared files | Gate |
| :-- | :--- | :--- | :--- |
| 28 | E11, H1, G5, C-A6, C-A7b | | Two networks proven, or the gap written down |
| 29 | F15a (after E11, owner's go-ahead). H1a, H2. G6, then G7. C-A7c, F19. Optional: C-A1a | `MarketplaceScreen.cs`: G6, G7, later G11 | A pack imports only after consent |
| 30 | H3, then H4. G8, then G10. C-A8 | `BrainMemory.cs`: G8 | A pack made on one install answers on another |
| 31 | H5. Optional: H6, G11; G9, then G12 | `TurnPipeline.cs`, chat and assistant files: G9 last | A backup restores on a second machine |
| 32 | G13, then A15. Optional: G14, in its own commit, with the owner's yes | Only G14 may touch `framework/src` | Documents match the code |
| 33 | Landing on `master`. A16. C-V1, third pass | | **M4 gate** |

**May start early.** E4b needs only A3: build it beside M1 and land it first in M2. E2a needs only E2: build it in M2 if a lane is free. C-A0, C-A0a, C-C4, B9, B11's scanner and G1's memory-observer part need nothing from M1.

**Widest batches:** 7, 13 and 18. With three worktrees they are queues, not one burst.

### 3.4 Files that force one lane

One lane at a time edits these, in the order given.

| Files | Order |
| :--- | :--- |
| `os/IntoChat.OS/Program.cs` | A7, A7a, A6, A6a, A12b |
| Settings package | Setup M1 (all but item 3), D2, D2a, C-S1, A6, C-S2, E2's row, A6a, F10, C-S6, B6 rows, A13, Settings M1, Setup M1 item 3, C-S3, C-S4, B7, A12a, C-A1, C-S1a, S9, C-A5a, B8 part 2, A12b, F14, Settings M2, Setup M2, E7, H2, H3, H4, H6 |
| `BrainMemory.cs` | C-A4, C-A5, Memory M2 items 1 to 3, A8, G2a, G3, G8 |
| `TurnPipeline.cs` | S4, ArtCraft M1, C-A0, G1 part A, C-A1, C-A2, G1 part B, C-A3b, C-C2, F12a, C-A3c, S2, C-A9, S8, G1 part C, G9 |
| `CapabilityRoutingContextProvider.cs` | C-A7a, D1a, C-A2, C-A3a, C-A3b, S2, S8, C-A8 |
| Assistant models: `ModelRegistry.cs`, `ProviderHttpClients.cs`, `AssistantOptions.cs`, `AssistantSoftware.cs` | C-A7a, F7, F6, F10, S3, S4, C-S3, C-A1, F11a, C-A3b, F12a, C-A3c, S2, C-A9, F14, C-A3d, G1 part C, E9, F15, C-A7b, G8 |
| Spark package: `NvidiaSparkEndpoints.cs`, `NvidiaSparkClusterService.cs`, `NvidiaSparkJsonContext.cs`, `NvidiaSparkFacts.cs` | F1a, F1, F7, F6, F8, F9, F11, F3, F12, F16, F13, F3a, F15, F15a |
| `ui/macos/Runner` (B8's owner keeps the lane) | A13, B6, B8 part 1, B13, A14, B8 parts 2 to 5, S7, E6, E5, E7 |

### 3.5 Critical path

Steps were weighted by size (S 1, M 2, L 4). The weights are not days.

**Main path:** A1, A2, A3, A4, A7, A7a, E2, A6, A10, E3, E3a, E4, E4a, E5, E7, E8, E7a, F15 part 1, E9, E11, then H5 or F15a. A delay here delays the end.

| Goal | What decides it |
| :--- | :--- |
| First build (A16a) | A4, A7, A7a, E2, A6, A6a, A6c |
| End of M2 | A6, C-A1, C-A2, F12a, Chat M2. E4b must be ready before C-A1 |
| Pairing (E7) | Main path, plus E4b, C-A1, C-A2, C-A3b and B13 into C-A3c; B8 into E6; Marketplace M2 items 1 to 6, G1 part B and G4a into E5 |
| Cluster by device id (E9) | Main path, plus F11, F16, F17, F18, F18a into E7a |
| Knowledge between installs (G10) | B1 to B4, C-C5, C-A4, C-A5, C-A5a, Memory M2, A8, G2a, G3, G6, G7, G8 |

**To shorten it:** put the best lane on A7, A7a, E2 and A6. Build E4b beside M1 and E2a during M2. Get F2's record of the boxes early, because A10 needs it. Cutting M2 apps frees lanes but does not move M3 by itself.

### 3.6 Where each proof runs

**Agents finish alone** once the plan is approved. The proof is automatic on this Mac or in `ci`.

- **A:** A2, A6, A6b, A6c, A7a, A8, A12a, A13 wording; A7 except its Windows check; A3 once the named person has read the three diffs; A15 as a draft for the owner.
- **B:** B1, B1a, B2, B3, B4, B5a, B9, B11, B12.
- **C:** C-C5, C-S1, C-S1a, C-S3 to C-S6, C-A0, C-A0a, C-A2, C-A3a, C-A3b, C-A4, C-A5, C-A6, C-A7a, C-A8, C-A9.
- **D:** D1 to D4a, D14.
- **E:** E1, E2a, E3a, E4, E4a, E5, E8, E12; E4b except its check with another user of the same machine; E10 after A10 and F2.
- **F:** F1a, F6, F9, F10, F12, F16 (after F2), F11's code.
- **G, H, S:** G1, G2a, G3, G4, G4a, G5, G8, G13; H1, H1a, H2, H4; S1, S2, S5, S8, S9.
- **Apps, M1:** Settings, Command Center, Notes, Tasks, Memory, Calls, Browser, Markdraw, Marketplace, Data Studio, Spaces, Gallery, Mesh Devices.
- **Apps, M2:** Settings, Files, Calculator, Notes, Tasks, Markdraw; Command Center except its palette on Windows and Linux.

**Agents build, a person proves.** Report these as "built, not proven" and name the missing proof.

- **On this Mac's screen:** A6a, A14, B5, B6, B7, B8, B13, C-C1 to C-C4, C-S2, C-A1, C-A3c, C-A5a, E2, G6, G7, S6, S7. Apps: Chat, Setup, ArtCraft and DevTools; Files M1, Calculator M1; M2 of Memory, Calls, Browser and Marketplace.
- **On the boxes:** E3, E7a, E9, F1, F2b, F3, F7, F8, F13, F14, F18, H3, S3, S4. Agents also write the scripts and runbooks for F2a, F17 and F18a.
- **On a second machine:** A12b, E6, E7, E11, F11a, F12a, F15, G10.
- **By a release run or with credentials:** A4, A10, A11, A16a's gating, A13 signing.
- **On a Windows or Linux desktop:** parts of A7, B6, B13, E2 and S7.

**Agents must not start without a person's word.**

1. A1's check that the other session has stopped.
2. Closing a pull request (A5), landing on `master`, publishing (A16a, A16). C-V1 is the owner's own pass.
3. Anything on the boxes: F2, F2a, F3, F4, F5, F17, F18, F18a, F19, C-A3d, and the box part of any step above.
4. F15a, which closes local network access, and H5, which wipes a machine.
5. E6a's server, DNS name and token (Decision 1.14).
6. C-A7b and C-A7c, before the vendor's terms are checked.
7. B9a, B10 and S10, before Decision 1.22 and a working FigCraft connection.
8. Changes the private cloud repository could notice: deleting the Space grain, cloud SDK types, container defaults.
9. Optional steps nobody picked: C-A1a, D14a, F3a, F4a, G9, G11, G12, G14, H6.

Ask for three permissions together with the plan's approval: push to `mac-optimizations` with its one draft pull request, start `ci` and the release run with no tag, and use this Mac's screen.

### 3.7 Rules for automatic proofs on this Mac

- Build with `-c Release` or in a worktree. The running app's chats may exist only in memory.
- Every test gets its own temporary home (`TestHome`) and free ports. Never use `~/.intochat`.
- Set `IntoChatOS:MasterKey` in tests. Without it every home shares one Keychain item, `io.intochat.os.masterkey`.
- Another database answers on `localhost:5432`. Start a throwaway Postgres on another port and set `INTOCHATOS_POSTGRES_TEST_CONNECTION`.
- Make goldens only in B2's pinned linux/amd64 container. This Mac has Flutter 3.47.8 and `ci` pins 3.47.6.
- Linux paths, file permissions and compose files can be tried in Colima first. The Linux result that counts is the `ci` run.
- Some checks in five end-to-end files (`DesktopShellSmokeFacts`, Stage06, 07, 09 and 12) return at once when the system is not Windows, and show green. Do not count them. New tests report "skipped".
- `Stage08` and `Stage09` start Docker containers and may pull images.
- Missing here: `pwsh`, `actionlint`, `cargo-deny`, `iroh-relay`, `systemd-analyze`. Installing them is a download, so ask first.
- There is no Developer ID here, so notarising cannot be proven. No access to the boxes was found from this Mac.

### 3.8 Actions that need their own yes

Approving the plan is not enough for these, unless the approval names them.

| Action | Steps | Risk and guard |
| :--- | :--- | :--- |
| Push the branch | every batch | The team sees it and workflows start. Never force, except the agreed restart after a landing |
| Start `release.yaml` by hand | A4, A10, A11 | Without `skip_containers` it pushes images and moves `:latest`, even with no tag. Always set it |
| Publish a pre-release | A16a, A16 | Today it also moves `:latest`, pushes NuGet packages and triggers the cloud repository. A16a's three gates are tested first |
| Close agent pull requests | A5 | The owner approves the list first |
| Land on `master` | batches 12, 19, 27, 33 | Starts the ArtCraft image publish and CodeQL |
| Run B2's bless workflow | B2 | It commits to the branch. Prefer the local container |
| Use Apple credentials, a public relay or a vendor account | A13, E6a, C-A7b, C-A7c, Calls, Browser | Costs money or sends data out. The owner adds the keys |
| Download models, tools or other parties' releases | C-A5a, D14a, F4a, ArtCraft, Marketplace | Name source and size, then ask |
| Restart or switch the engine or gateway | F2a, F2b, F3, F4, F4a, F5, F18, A16 | Chat is down for everyone for minutes. Keep the previous version folder |
| Move the box's custody, vault or service user | F18, F18a | A wrong move loses its identity and secrets. Copy first |
| Close local network access | F15a | Every unpaired device loses the cluster |
| Delete stored archives | H1a, H5 | Gone for good |
| Delete a home and its Keychain root key | A12b, H5 | **Never on this Mac.** Other homes may share the key |
| First run on a real home | A7a, E2, A6, A6b | Test on copies. Back up the home (`~/.intochat` here, the gateway's home on the box) before the first A7a build |
| Restore over a home with data | A12b, H4 | Typed confirmation and the presence check |
| Stop the running app on this Mac | any screen proof | Its chats may be lost |

Large deletions of code need no extra yes where Decisions 1.2 and 1.5 cover them: one commit each, kept in git history. The Space grain, the old device sync and the `gridcraft_*` tools wait for Decisions 1.24 and 1.25.

### 3.9 Size

Parts A to H and S hold 157 step cards: 42 small, 88 medium, 27 large. 13 of them are optional. Part 5 adds 19 app cards. About 45 steps need a person, a second machine, the cluster or a credential for part of their proof. Sizes come from reading code, not from doing the work. No date is promised. M0 and M1 are the first part worth showing outside the team. M2 is the widest part, and M3 the slowest, because its steps follow one another.

---

## Part 4. Step cards

Each card says when the step runs, its size, what it needs first and where its proof runs. Ids are stable: Part 3 and the app cards use them. The cards come from reading the code at `2253ef5130`, mostly without running it. Line numbers move, so find the named code first. If the code differs from a card, trust the code and record the difference. Names of new types, files and tests are the builder's choice unless another card uses them. The owner reviews user-facing wording at each milestone.

### A. Base

Goal: give every other workstream a base it can trust. Chats, settings and memory survive a restart on every way the kernel can start, and the app never claims durability it does not have. The branch is green and holds the security fixes, the release builds four desktop packages and two Linux kernel tarballs with the native mesh library inside, and a backup can be restored on another machine.

**Rules for this workstream:**

- **Branch.** All work lands on `mac-optimizations` (R16). "Bring in" a pull request means cherry-pick it onto the branch. Reviews and proof links go in the commit message or the tracking issue. `ci` starts by itself only for pushes to `master` and pull requests to `master`. So keep one long-lived draft pull request from `mac-optimizations` to `master` open, once the owner agrees to it; without it, start `ci` by hand with `--ref mac-optimizations` after each push. The branch lands on `master` before A16a and before A16, each time on the owner's word (Decision 1.7). GitHub runs scheduled workflows only from `master`, so A11's nightly run is started by hand until its change has landed there. The release gate refuses a manual `release_tag` re-run from any ref but `master`.
- **Build order.** M0: A1, A2, A3 (first seven), A4, A3 (last three). M1: A7, A7a, then E2, A6, A6a, A6b, A10 with its review E10, A13 (wording), A6c, and A16a last. A5 runs beside them and holds up nothing. M2: A12a, then A14 and A12b, then A11, then A8 after D9. M4: A15, then A16.
- **Shared files.** `os/IntoChat.OS/Program.cs`: A7, A7a, A6, A6a, A12b. Settings package: C-S1, A6, C-S2, E2's display-name row, A6a, F10. `BrainMemory.cs`: C-A4, C-A5, D9, A8, G2a, G3, G8. `ui/macos/Runner`: B6, B8 part 1, B13, A14, B8 parts 2 to 5, S7.
- **No build that keeps data is handed out before E2 is in.** E2 gives each home its own brain id. Rows written under `owner` by a developer build between A6 and E2 may be reset. Nothing migrates them.
- `framework/src` is not changed.
- Every device uses SQLite; Postgres only when a connection string is set (R1, Decision 1.6).
- Memory storage only on explicit request: `IntoChatOS:Storage:UseInMemory=true` or an amnesic home. The one exception is `cloud` topology (A6).
- `IntoChatOS:Home` is the single home key and is never overwritten. `INTOCHAT_HOME` is launcher input only.
- The Postgres provider, its grain storage and its reminder table stay as they are, for anyone who supplies a connection string.
- No type in `sdk/IntoChat.Sdk.Cloud` or `sdk/IntoChat.Sdk.Connectors` is deleted. Nothing waits for the cloud repository (R13).
- No step except A15 edits `VISION.md`, `AGENTS.md`, `GEMINI.md`, `docs/specs/` or an accepted ADR (E1 writes ADR-0009; F5 rewrites its own report). Everyone else sends A15 one line per correction: file, line, text today, true text, evidence.
- After A6b, no persisted state type changes its codec or `[Id]` numbers without a migration.
- Superseded code is deleted in the same change.

#### A1 One session per working tree
- **When:** M0 · **Size:** S · **Needs:** none · **Proof:** owner
- **Change:** Stop committing to `mac-optimizations` from more than one session in the same folder. The other live session commits its work or parks it on its own named branch. From then on the main folder stays on `mac-optimizations`, and agents that work in parallel each use their own `git worktree` and a short-lived local branch `work/<step>` cut from it, at most three at once. When a step is done and its gates pass, it is rebased onto the branch tip, tested again and added by fast-forward or cherry-pick. No merge commits: `master` refuses them. One lane at a time edits a shared file. This matters most for A6: the other session edits `software/postgres/postgres/Internal/PostgresContributors.cs` and the SQLite contributors, which are next to the files A6 changes.
- **Files:** none in the repository.
- **Done when:** `git status` is clean on `mac-optimizations`. Any parked work is on a named branch. No two sessions share a working directory. The owner has confirmed that the other session has stopped or moved.

#### A2 Make the branch green
- **When:** M0 · **Size:** S · **Needs:** A1 · **Proof:** auto
- **Change:** Fix the three whitespace formatting errors in `software/intochat/settings/Internal/Panes/OnboardingViewBuilder.cs` that fail the lint job. The same lines are on `master` and on the branch. Use `dotnet format whitespace`.

  In `.github/workflows/_release-clients.yaml`, `secrets.*` is used in a step `if`, which GitHub does not allow, so GitHub cannot read the file and `lint-workflows`, a job inside `ci`, cannot pass. Move the presence test to a job-level `env` value and test `env` in the step. Delete lines 253-292, a copy of the macOS signing step inside the mobile job.

  Bring in agent pull request #1109 (stop cancelling CI runs on `master`) and #1148 (port allocation in end-to-end tests) as they are. Seven agent pull requests fail the end-to-end job, probably from port collisions; #1148 is expected to cure that. If it does not, find the cause now, because the release gate from #1111 (A3) blocks releases while CI is red. Open the one draft pull request to `master` if the owner has agreed. Green checks on the agent pull requests date from 2026-12-30 and do not count; run CI again after this step.
- **Files:** `software/intochat/settings/Internal/Panes/OnboardingViewBuilder.cs`; `.github/workflows/_release-clients.yaml:59,253-292`; `.github/workflows/ci.yaml`; `.github/workflows/codeql.yaml`.
- **Done when:** A `ci` run on the head of `mac-optimizations` is green, `lint-workflows` included. A push no longer produces a failed `_release-clients` run.

#### A3 Bring in the security and CI fixes
- **When:** M0 · **Size:** M · **Needs:** A2; the last three also need A4 · **Proof:** auto, owner
- **Change:** Cherry-pick ten open pull requests onto the branch, one at a time.
  - Before A4, in this order: #1119 (authentication on `/api/os/updates`), #1126 (sandbox enrol key, fail closed), #1136 (Roslyn and PE allow-lists), #1117 (assembly admission through the PE verifier), #1111 (release gate checks CI), #1110, #1108.
  - After A4, resolving overlaps with the branch: #1131 (mesh call signalling authentication), #1125 (marketplace bundle verification), #1128 (file read range clamp).
  - A named person reads the diffs of #1126, #1136 and #1117 before they land (Decision 1.8). #1136 conflicts with #1126; keep both checks, and have the same person read the result. They change behaviour to fail closed, and CI is Linux only, so a break in sandbox or package loading on a desktop would turn no check red.
  - Add nothing to #1119. It already changes the update routes and `eng/verify-macos-update.sh` and adds tests.
  - Kernel HTTP security beyond these ten is E4a and E4b.
- **Files:** the files of those pull requests, among them `os/IntoChat.Kernel/Hosting/AppUpdaterHosting.cs`; `eng/verify-macos-update.sh`; `.github/actions/release-gate/action.yaml`.
- **Done when:** All ten changes are on the branch and `ci` is green on a run newer than A2. A test shows that an anonymous POST to `/api/os/updates/apply` is refused. The name of the person who read #1126, #1136 and #1117 is recorded for each.

#### A4 Repair the release workflow and build every package once from the branch
- **When:** M0 · **Size:** L · **Needs:** A1, A2, first seven of A3 · **Proof:** auto
- **Change:**
  1. Make the self-hosted switch match `ubuntu-24.04` exactly. Today it matches every name starting with `ubuntu-`, which would send `linux-arm64` to an x64 runner.
  2. Add `linux-arm64` to the packaging dry-run loop.
  3. Push and wait for a finished green `ci`, because the gate from #1111 asks for one on the same commit. Then start `.github/workflows/release.yaml` by hand with `--ref mac-optimizations`, `skip_containers` and `skip_mobile` set, `skip_packages` **not** set, and no tag. With no tag nothing is published and the cloud repository is not triggered. `skip_containers` must always be set: otherwise images are pushed and `:latest` moves, even with no tag. So first make the containers job in `release.yaml` run only when there is a tag.
  4. Fix what these first macOS, Windows and Linux arm64 builds report.
- **Files:** `.github/workflows/_release-clients.yaml:32`; `.github/workflows/_ci-dotnet.yaml:299`; whatever the first runs show to be broken.
- **Done when:** `ci` is green on the branch, including `lint-workflows` and the packaging dry run for six platforms. The manual release run shows four green `package-desktop` jobs and a green `build-packages` job with both Linux kernel tarballs among its artifacts; the run is linked.

#### A5 A verdict for every remaining agent pull request
- **When:** M1 · **Size:** M · **Needs:** A4 · **Proof:** owner
- **Change:** 44 agent pull requests are open (Decision 1.8). Judge each one left after A2 and A3 against `mac-optimizations`, not against `master`:
  - **Bring in now** if CI is green after a re-run and it overlaps nothing on the branch: #1113, #1114, #1115, #1123, #1124, #1133, #1134, #1144; also #1139 and #1147 once their failing check is understood. Land #1115 before #1124 and drop #1124's change to `MeshSkillEndpoints.cs`, which #1115 deletes. #1115 also deletes `SkillBundleHttpValidator.cs`, which #1125 (A3) edits; decide which one wins before Marketplace M1.
  - **Hand over** with a date one week out, then close with a one-line reason if nobody picks it up. To C: #1116, #1120, #1130, #1132, #1140, #1141, #1142, #1149. To D: #1122, #1129, #1137, #1145. To B: #1112, #1118, #1127, #1135 (not before M1 is done: it deletes the Flutter test files that D2, D4 and the app cards edit), #1138, #1143, #1146, #1151, #1152. To E: #1121 (Rust CI; E reviews its Rust source change).
  - **Close** the rest with a one-line reason.

  Decide #1133 and #1143 before A8: both edit memory files A8 touches. #1138 may already delete the browser test folder that D2 deletes; take that part early, in D2. Closing pull requests needs the owner's word. This step must not hold up A6 or A7.
- **Files:** none of this workstream; one tracking issue.
- **Done when:** Every open agent pull request is brought in, closed, or assigned to a workstream with a date. The number with no owner is zero.

#### A6 Durable grain state by default, never silent memory
- **When:** M1 · **Size:** L · **Needs:** A4, A7, A7a, E2 (all but its display-name row), Data Studio M1 item 1, Memory M1 item 2, DevTools M1 · **Proof:** auto
- **Change:** Three app changes land first. Data Studio stops opening `orleans.db`, because everyone's state now lives in it. Memory drops its second store and DevTools drops its grains, because this step would otherwise save both to disk. In the Settings package C-S1 goes first; if it is late, this step goes first.
  1. Restore the three SQLite files named under Files from `git show 7351754f71^:software/sqlite/sqlite/Internal/`. Register the provider in `SqliteSoftware.cs` as an instance, because the kernel collects only instances; priority 50, below Postgres (100). Replace `silo.UseLocalhostClustering()` with `silo.UseDynamicLocalhostClustering(configuration)`. Take the home from the home singleton. The database is `<home>/state/orleans.db`; the setting `IntoChatOS:Software:sqlite:sqlite:DatabasePath` stays. The provider refuses only `cloud` topology; the old code also refused `local+cloud`, which would now stop a desktop from starting.
  2. Select memory when `UseInMemory` is set or the home singleton is in memory; today only the setting is checked. If no durable provider can configure otherwise, the kernel exits with a dedicated storage exit code and one clear line.
  3. Under `cloud` topology, which the container image sets, keep today's memory fallback and write one warning line.
  4. Register one status record (engine, location, durable yes or no). The startup log, the Storage pane and the owner-only `/runtime/status` use it. `/health` gains a `storage` check and shows no engine and no path. Delete the guessed "pgrust" labels.
  5. Restore the SQLite form of the kernel restart test. The Postgres form stays in the integration job.
  6. Delete the superseded Postgres sidecar code listed under Files. The Aspire host's optional database containers stay.
  7. (Optional) When the kernel runs in memory on purpose, chat shows one fixed line that nothing will be saved.
- **Files:** Restore in `software/sqlite/sqlite/Internal/`: `SqliteGrainStorage.cs`, `SqliteOrleansStorageProvider.cs`, `SqliteReminderTable.cs`. Change: `software/sqlite/sqlite/SqliteSoftware.cs` (registration, capability `orleans.storage.sqlite`, title and description, which now say "read-only file importer"); `os/IntoChat.Kernel/Hosting/RuntimeHostStorageConfiguration.cs`; `os/IntoChat.OS/Boot/RuntimeShutdownEndpoints.cs`; `os/IntoChat.OS/Boot/RuntimeHostDefaults.cs`; `software/intochat/settings/Internal/Storage/BackupExportWorker.cs:280-299`; `software/intochat/settings/Internal/SettingsScreen.cs:622-626`; `software/microsoft/orleans/Internal/OrleansContributors.cs:13` (fixed text "Healthy · Silo Active (PostgreSQL / pgrust)", if still present; DevTools M1 removes it); `tests/IntoChat.Tests.E2E/Kernel/KernelFullSystemDurabilityFacts.cs`. Delete: `os/IntoChat.OS/Supervisor/LocalPostgresSidecar.cs` and its calls in `os/IntoChat.OS/Program.cs:102,147,166-171`; `software/postgres/postgres/Internal/LocalPostgresHost.cs`, its registration (`software/postgres/postgres/PostgresSoftware.cs:53-54`), its option fields `AutoStartLocalSidecar`, `BinaryDirectory`, `DataDirectory`, `LocalPort` (`software/postgres/postgres/Contracts/PostgresModuleOptions.cs`) and its scenarios (`software/postgres/postgres/Specs/PgRustAndPostgresPgVector.feature` and `PgRustAndPostgresPgVectorSteps.cs`); `eng/release/fetch-postgres-runtime.sh` and `.ps1`; Postgres staging in `tools/IntoChat.Release/Distribution/OsBundleStage.cs:6,95,98-114`; the `pgrust`/`postgres` entry in `tools/IntoChat.Release/Distribution/MsixDistributionPackager.cs:72-78`. Update `tests/IntoChat.Architecture.Tests.Unit/WaveBPersistenceAndVectorRatchetFacts.cs:46-53,105-116` (`SqliteOrleansStorageProvider_IsPermanentlyDeleted` forbids what this step restores; turn it round); check `:55-65`, `tests/IntoChat.Tests.Unit/Hosting/BrainDatabaseAppHostFacts.cs:34-44` and the `pgdata` paths in `tests/IntoChat.Tests.E2E/CleanMachineDay0LifecycleFacts.cs:34-38,137-138`.
- **Done when:** A test with an empty home, no storage settings and no services writes a chat message and a setting, kills the kernel, starts it and reads both back, on any operating system. With the SQLite package disabled and no connection string, the kernel exits with the storage exit code and one line naming the reason. With topology `local+cloud` and no storage settings it uses SQLite. With an amnesic home it uses memory and writes no database. With `IntoChatOS:Topology=cloud` and no provider, it starts on memory with one warning line; a test pins this and says it waits for the cloud owner. Two kernels with two homes both run on one machine. `/runtime/status` and the Storage pane show engine and path; anonymous `/health` shows neither. Architecture tests and the Native AOT publish are green.

#### A6a Storage probe, one kernel per home, a failure a person can see
- **When:** M1 · **Size:** M · **Needs:** A6; C-S1 for the pane structure (if C-S1 is late, edit the existing rows and C-S1 carries them over) · **Proof:** auto, Mac screen
- **Change:**
  1. Before the silo starts, open the database, set write-ahead logging, write a row and read it back. On failure exit with the storage exit code and one line. The `storage` health check reports the result.
  2. With SQLite selected, the kernel takes an exclusive lock file in `<home>/run`. If it is held, the kernel exits with one clear line.
  3. On the storage exit code the supervisor tells the person: a native message on a desktop; a standard error line when headless, because kernel errors reach only `supervisor.log` today. It already returns the kernel's exit code. No new Flutter screen; showing the existing "kernel unreachable" state with the reason is allowed, agreed with B8's owner.
  4. Publish the status record as a read-only contract in `sdk/IntoChat.Sdk.Storage`: engine, location, durable, probe result, and the status text (one line for the state in use, one for a failure). The Storage pane shows that text and writes none of its own. C owns the pane and reviews this row edit.
- **Files:** `software/sqlite/sqlite/Internal/*`; `os/IntoChat.Kernel/Hosting/RuntimeHostStorageConfiguration.cs`; `os/IntoChat.OS/Program.cs`; `os/IntoChat.OS/Supervisor/PlatformIntegration.cs` (lock pattern at `:42-54`); `sdk/IntoChat.Sdk.Storage/`; `software/intochat/settings/Internal/SettingsScreen.cs`; `software/intochat/settings/Internal/Panes/SettingsVaultAndAccessPanes.cs:153,174` (engine pill, and a description that names Postgres and pgrust).
- **Done when:** With a read-only home the kernel exits with the storage exit code before it reports healthy, and the line names the path. A second kernel on the same home exits naming the lock while the first keeps serving. A unit fact maps the exit code to the visible failure, and to a non-zero exit when headless. A Settings spec shows the pane text equals the contract text for SQLite, Postgres and requested memory. A search finds no engine label in the Settings package outside the contract. A person starts a packaged app with an unwritable home and sees a message (screenshot).

#### A6b Rules for state that outlives a release
- **When:** M1 · **Size:** M · **Needs:** A6 · **Proof:** auto
- **Change:**
  1. Add an architecture fact over every type used as persistent state. It records whether the type has a generated codec, because the serializer picks Orleans binary or JSON per type by that. A type may not move between the two forms without a migration. `[Id]` numbers may not change or be reused.
  2. When the SQLite store meets a row it cannot read, it moves the bytes to a quarantine table, writes one log line with the grain id and type, and lets the grain activate with empty state. The grain does not crash in a loop and the original bytes are not overwritten. The count of quarantined rows is a field of the status contract from A6a.
  3. There is no row migration to a new brain id. The Postgres store gets no quarantine, but the fact covers its types too.
  4. Write a format number in the SQLite store and raise it whenever a release changes saved state. A build that meets a higher number than it knows refuses to open the store and names both versions; otherwise an older build would quarantine good rows. Quarantined rows are never deleted automatically. No command puts them back; the log line and the status say they exist.
  5. Add a short note on the fact to the contributor guide, because it will fail changes made by other workstreams.
- **Files:** `software/sqlite/sqlite/Internal/SqliteGrainStorage.cs`; a new fact file in `tests/IntoChat.Architecture.Tests.Unit/`; the status record; `CONTRIBUTING.md`. Read: `sdk/IntoChat.Sdk.Orleans/Serialization/HybridOrleansGrainStorageSerializer.cs:16-24`.
- **Done when:** The fact fails on a trial change that adds a codec to an existing state type, and on one that renumbers an `[Id]`; both trials are recorded and dropped. A spec corrupts a row and activates the grain: it activates, the bytes are in the quarantine table, one log line names the grain, and the status shows one quarantined row. A store with a higher format number is refused, and its file is unchanged.

#### A6c The shipped default is the tested default
- **When:** M1 · **Size:** M · **Needs:** A6, A6a · **Proof:** auto
- **Change:** Today CI hands every end-to-end test a Postgres database, so the shipped SQLite default would be tested by one test only. Change the `e2e-os` job (not `test-integration-os`, which keeps Postgres) so the harness gets no Postgres connection by default and the kernel under test uses the SQLite store. Keep one or two named tests on Postgres, the restart test among them, so the provider that stays is still exercised. Fix what fails on the first SQLite run; how many tests that is, is not known. `KernelFullSystemDurabilityFacts` also visits a list of app screens. D2 has already set that list for M1; a step that later removes, hides or brings back a screen updates this test in the same change.
- **Files:** `.github/workflows/_ci-dotnet.yaml:172-188` (the connection is line 179); `tests/IntoChat.Tests.E2E/Support/KernelProcessHarness.cs:541-572`; `tests/IntoChat.Tests.E2E/Kernel/KernelFullSystemDurabilityFacts.cs`; the tests chosen to stay on Postgres.
- **Done when:** In the `e2e-os` job the kernels under test report the SQLite engine in their status record, except in the named Postgres tests. Both groups are green on the branch.

#### A7 One home folder
- **When:** M1 · **Size:** L · **Needs:** A4, Data Studio M1 item 1 (it deletes that app's own path lookup) · **Proof:** auto
- **Change:**
  1. `SovereignHome` is the only resolver. The production path already registers it as a singleton; register the same one inside `AddIntoChatRuntime`, which tests use. Every site takes the singleton. The supervisor uses the resolved path for its own lock, endpoint file and logs; today it uses the raw value, so an amnesic token would become a folder name.
  2. Never write a resolved path back into `IntoChatOS:Home`. Several places recognise amnesic mode by the raw value.
  3. Input order: `IntoChatOS:Home`, else `INTOCHAT_HOME`, else the default.
  4. One default on every operating system: `.intochat` under the user profile. `/var/lib/intochat` is used only when configured. The bootable image mounts its data there and passes no home, so add `IntoChatOS__Home=/var/lib/intochat` to the kernel environment in `early_init.cc`.
  5. The supervisor sets `IntoChatOS__Home`, with the raw value, for both the kernel and the Flutter process.
  6. Replace about 35 hand-written fallbacks in `os`, `sdk`, `software` and `tools`. The brain store default comes from the singleton.
  7. Add an architecture fact: the literal `INTOCHAT_HOME` appears only in the launcher and the resolver, and a path is built from `.intochat` only in the resolver. Deny-list entries and path-segment checks are exempt.
  8. A home on a network file system shared by two machines is not supported. The resolver does not detect it; F18's runbook states it.
- **Files:** `sdk/IntoChat.Sdk.Sandbox/Hosting/SovereignHome.cs`; `sdk/IntoChat.Sdk.Cloud/Boot/PresenceFile.cs`; `sdk/IntoChat.Sdk.AI/Registry/SparkClusterStore.cs`; `os/IntoChat.Kernel/Hosting/RuntimeHostExtensions.cs`. In `os/IntoChat.OS/`: `Program.cs:34-35,154-171,207-213`, `Boot/IntoChatLauncher.cs`, `Provisioning/Software/SoftwareRegistry.cs`, `Provisioning/Software/LocalSoftwareWebBundleHost.cs`, `Provisioning/Execution/HostAccessNeuron.cs`, `Custody/Host/Observability/LocalFlightRecorder.cs`, `Custody/Host/Custody/BrainStoreOptions.cs`, `Custody/Host/Custody/Stores/FileRootKeyStore.cs`, `Custody/Host/Custody/CustodyHosting.cs`, `Custody/Identity/Vault/VaultNeuron.cs`, `Custody/Host/Machine/MachineHosting.cs` (only for an in-memory home: the machine id file goes under the RAM root). In `software/`: `relatedb/relate/Internal/RelateNativeStore.cs`, `intochat/settings/Internal/Storage/BackupExportWorker.cs`, `intochat/settings/Internal/SettingsScreen.cs`, `intochat/mesh/Runtime/Mesh/Mls/ZeroKnowledgeMailboxClient.cs`, `intochat/assistant/Internal/Provisioning/ResumableCasDownloader.cs`, `intochat/assistant/Internal/Provisioning/RuntimeBinaryProvisioner.cs`, `intochat/assistant/Internal/Providers/LocalLlamaCppRuntime.cs`, `intochat/perception/Internal/OnnxCpuSessionFactory.cs`, `zaneris/passenger/PassengerSoftware.cs`, `artcraft/suite/ArtCraftSuiteSoftware.cs`, `artcraft/suite/Contracts/IArtCraftStudio.cs`, `artcraft/suite/Internal/ArtCraftBundleProvisioner.cs`. Also `tools/IntoChat.Release/Distribution/MsixDistributionPackager.cs:129`; `eng/verify-macos-update.sh:51`; `eng/os-image/initramfs/src/early_init.cc:135-142`; a new fact in `tests/IntoChat.Architecture.Tests.Unit/`. Exempt in the fact: `software/postgres/postgres/Internal/LocalPostgresHost.cs:130` (until A6 deletes the file), `os/IntoChat.OS/Custody/Host/Configuration/IntoChatOSHostConventions.cs:16`, `software/artcraft/suite/Internal/ArtCraftWebEndpoints.cs:723`, `software/artcraft/suite/Internal/ArtCraftStudio.cs:84`, `software/intochat/files/`. Unchanged readers: `ui/lib/runtime/transport/env_io.dart`, `ui/macos/Runner/KernelSupervisor.swift`.
- **Done when:** A test sets only `INTOCHAT_HOME` to a temporary folder, boots, stores a secret, a memory, a chat and a CAS blob, and finds the vault, CAS, mesh store, graphs, grain database and backups under it and nothing new under the default home. The root key is under the home on Linux, a DPAPI blob under the home on Windows, and in the Keychain on macOS. Through `IntoChat.OS --headless` the kernel's environment holds `IntoChatOS__Home`, and a unit fact shows Flutter's start information does too. With the amnesic token nothing is written outside the RAM root: no presence file, no vault file, no folder named after the token. The architecture fact is green. The chat and grain database part of the first test is added when A6 lands.

#### A7a Move homes that sit in an old location
- **When:** M1 · **Size:** M · **Needs:** A7 · **Proof:** auto
- **Change:** Add a one-time check at start, in the supervisor and in a bare kernel. It runs only when neither `IntoChatOS:Home` nor `INTOCHAT_HOME` is set. An explicit home is a choice: nothing is moved into it and it never refuses. Otherwise a test or a second kernel with an empty home would take a person's real data. Tests pass the old paths in through a seam.
  - If the resolved home is empty and exactly one old location holds data (`/var/lib/intochat`, or the key folder `FileRootKeyStore` used by default, on Linux `~/.local/share/IntoChat/custody`), move it into the resolved home. The vault and its key move together: copy, check that a secret opens, then remove the old copy. Leave a marker so the check runs once. The resolved home itself never counts as an old location.
  - The old key folder alone is never a conflict: if the resolved home has no key file, move the key in; if it has one, leave the old folder and log one line. An amnesic run can write a key there today. Otherwise, if the resolved home and an old location both hold data, refuse to start. The message names both paths and the setting that selects one (`IntoChatOS:Home`). Delete nothing.
  - On macOS do not touch the Keychain item.

  Not here: the move on the cluster's head box is F18's runbook. The move of the vault and the `brains/owner` folder to the new brain id is E2's and runs after this one.
- **Files:** `sdk/IntoChat.Sdk.Sandbox/Hosting/SovereignHome.cs` or a small sibling type; `os/IntoChat.OS/Program.cs`; `os/IntoChat.OS/Boot/KernelBootstrapHosting.cs`.
- **Done when:** With data in an old location and an empty resolved home, after start a stored secret decrypts, the other files are there and the marker exists (the chat check is added when A6 lands). With data in both places, the process exits non-zero naming both paths and both folders are unchanged. A second start after a move does nothing.

#### A8 Memory graph and vector index rebuilt from the ledger
- **When:** M2 · **Size:** M · **Needs:** A5 (#1133, #1143 decided), A6, C-A4, C-A5, C-A5a, D9 (built with Memory M2 items 1 to 3) · **Proof:** auto
- **Change:** `BrainMemory.cs` is edited in the order C-A4, C-A5, D9, A8, G2a, G3, G8. The rest of Memory M2, which turns the app Ready, comes after this step and G2a. This step owns only the index rebuild after a restart. The memory ledger in grain state is the truth; the link graph and the vector index are caches. On activation `BrainMemory`:
  - replays into the link graph only the entries the singleton graph does not hold: nodes, plus the supersedes link each record carries;
  - embeds only the ids missing from the singleton vector index, from a grain timer, in small batches, so `Search` is not blocked;
  - does no embedding work when the embedder reports no model; text search covers the gap;
  - replays only what the ledger still holds, so an item removed by D9's Forget does not come back.

  Write under the per-brain key that C-A5 defines and add no key. Add no vector table and no SDK method. The rebuild runs at each process start, not when a grain wakes after idling. Vectors stay 256-D.
- **Files:** `software/intochat/memory/Internal/BrainMemory.cs`; `software/intochat/memory/Internal/PgVectorHybridStore.cs` (one internal "has this id" check, or the one C-A5 adds); `software/intochat/memory/Specs/*`. Copy the activation override at `software/intochat/chat/Internal/Conversation.cs:146-148`.
- **Done when:** A spec remembers three items, one superseding another, restarts the silo with fresh indexes, and gets the superseded neighbour and vector hits. Waking the grain without a process restart embeds nothing (a counter). With no model, activation embeds nothing and text search answers. A search during the rebuild returns without waiting. A forgotten item is absent from neighbours and search after a restart.

#### A10 Native mesh library in every desktop package and both kernel tarballs
- **When:** M1 · **Size:** M · **Needs:** A4, A6, F2 (glibc version and CPU features of the head box) · **Proof:** auto
- **Change:** E10 is the review of this step. It is not needed to start; the two close together.
  1. Add one cached `cargo build --release` step to `package-desktop`, before packaging. Do not adopt #1121 here. Change no Rust source.
  2. Stage one copy, beside the kernel. Remove the copy under `runtime/bin`.
  3. Packaging always fails without the library beside the kernel. Today's strict check needs `DistributionOptions.StrictBundle`, which no workflow sets; do not depend on it.
  4. At start the kernel tries to load it and puts "mesh native: loaded" or "missing" in the status record.
  5. The tarball job builds `libintochat_net.so` for linux-x64 and linux-arm64, each beside its kernel. The mesh project copies the host's `target/release` today; copy from a folder per runtime identifier. A release publish fails when it is empty; developer builds keep "copy if present".
  6. State one glibc floor in the workflow, the head box's version, and fail above it. Build arm64 for the plain baseline. If F2 is late, use the oldest base the runners offer; F18 confirms.
  7. Run `cargo test` and `cargo deny` for every target. Policy: `native/intochat_net/deny.toml`.
- **Files:** `.github/workflows/_release-clients.yaml`; `.github/workflows/_release-packages.yaml:27,37-49` (one x64 runner today; use an arm64 runner or a cross target for arm64); `software/intochat/mesh/IntoChat.Software.Mesh.csproj:38-54`; `tools/IntoChat.Release/Distribution/OsBundleStage.cs:116-133`; `tools/IntoChat.Release/Distribution/MsixDistributionPackager.cs:54-85`; `tests/IntoChat.Tests.Unit/Release/MsixDistributionPackagerFacts.cs`; the kernel start code that fills the status record.
- **Done when:** A manual release run with `skip_containers` set and no tag gives four desktop artifacts and two tarballs, each with the library beside the kernel and no second copy. The job checks that each tarball library has the tarball's architecture and prints its highest glibc symbol version. The arm64 library needs no CPU feature that F2's record does not list. A throwaway branch built above the floor turns red. `cargo test` and `cargo deny` ran for every target. A unit fact shows packaging throws without the library, and a release publish with no staged library fails. A packaged kernel reports "mesh native: loaded". E10's review is recorded.

#### A11 Boot check in every release and a nightly rehearsal
- **When:** M2 · **Size:** L · **Needs:** A3 (#1119), A6, A6a, A10, D2 (deletes the browser test folder) · **Proof:** auto
- **Change:**
  1. In `package-desktop`, after packaging, start the staged bundle with `IntoChat.OS --headless --urls=http://127.0.0.1:<port>`, a temporary home and basic credentials from the environment. Wait for `/health`.
  2. Point the existing kernel process harness (`INTOCHATOS__AOT_KERNEL_BINARY`), which writes its own presence file, at the packaged kernel: write a setting and a chat message, kill, restart, read both. Assert a durable engine and "mesh native: loaded".
  3. Run the same write, kill and read check on the bare kernel from each Linux tarball, on a runner of its architecture, with no supervisor.
  4. Each desktop bundle must hold Inter, Plus Jakarta Sans, Newsreader and JetBrains Mono, with every file in its font manifest present. First find where each bundle format keeps the manifest.
  5. Replace the contents of `nightly-e2e.yaml` with a nightly run that packages all four targets and both tarballs with no tag and with containers skipped. Publish nothing. Keep the file name: `master` already has a workflow of that name, so the new one can be started by hand on the branch.
  6. On the macOS runner use a configured root key (`IntoChatOS:MasterKey`), not the Keychain.
  7. Do not trust exit codes; the supervisor returns 0 when the kernel is missing or the lock is held.
  8. D2 has deleted `tests/IntoChat.Tests.E2E/Browser/`. Delete what it leaves behind: the `Microsoft.Playwright` reference and version, the `IntoChat.Tests.Browser` entries in two `InternalsVisibleTo` lists, and the `tier=nightly` filter if no test uses it.
- **Files:** `.github/workflows/_release-clients.yaml`; `.github/workflows/_release-packages.yaml`; `.github/workflows/nightly-e2e.yaml`; `.github/workflows/_ci-dotnet.yaml:236`; `tests/IntoChat.Tests.E2E/Support/KernelProcessHarness.cs:126-136`; `tests/IntoChat.Tests.E2E/IntoChat.Tests.E2E.csproj:15`; `Directory.Packages.props:70`; `os/IntoChat.OS/IntoChat.OS.csproj:83`; `os/IntoChat.Kernel/IntoChat.Kernel.csproj:155`; leftover Playwright install in `.devcontainer/Dockerfile:46` and prune line in `.github/workflows/_ci-dotnet.yaml:92`.
- **Done when:** The nightly run shows four green package-and-boot jobs and a green check of each tarball. A release run shows the same checks. Three throwaway branches each turn it red: library renamed, storage broken, one family taken out of `ui/pubspec.yaml`. Each desktop job prints the four families it found. No project or props file references `Microsoft.Playwright`; the architecture tests that forbid it stay.

#### A12a A backup archive that holds the right things
- **When:** M2 · **Size:** M · **Needs:** A6, A7, E2 · **Proof:** auto
- **Change:** Move the archive reader and writer to `sdk/IntoChat.Sdk.Storage`. What an archive holds follows R12. The Export and Verify rows in Settings stay hidden until A12b; the tests go through the worker.
  - **Format:** versioned, AES-GCM per chunk with a counter nonce, streamed to disk. The clear header holds only a format mark, format version, key-derivation id and cost, salt and chunk size. Until A12b the id names the existing local key file.
  - **Allow-list; the caller can leave an entry out:** a grain database snapshot (`VACUUM INTO` or the backup API, through an interface in the SQLite package); `<home>/state/cas`, no file cap; `<home>/state/graphs`, through one in the graph package (first find out whether open files can be copied); the knowledge registry, installed packs and shelf content.
  - **Never-list, checked by the writer:** device signing key record, Iroh seed record, root key files, peer store folder (E2a adds its path in M3).
  - Leave out `<home>/cas` and raw vault files. Until A12b an archive holds no secret.
  - Delete the Postgres row-count export; on Postgres, the worker reports that the database is not in this backup, and A12b's row shows that text.
  - Correct the size figures in the Storage pane (wrong folder today).
- **Files:** `sdk/IntoChat.Sdk.Storage/`; `software/intochat/settings/Internal/Storage/BackupExportWorker.cs`; `software/intochat/settings/Internal/SettingsScreen.cs:520-562,629-634`; `software/intochat/settings/Internal/Panes/SettingsVaultAndAccessPanes.cs:169-178` (the description names a Postgres/pgrust snapshot); `software/sqlite/sqlite/`; `software/relatedb/relate/`; `tests/IntoChat.Architecture.Tests.Unit/WaveBPersistenceAndVectorRatchetFacts.cs:94-103` (expects `AesGcm` in `BackupExportWorker.cs`; point it at the new place); `tests/IntoChat.Tests.E2E/Kernel/Stage09RelateGraphBackupAndStorageUxE2EFacts.cs:73-90`.
- **Done when:** A test home with more than 256 user blobs exports, and every blob, the database snapshot and the graph files are in the archive, with no vault file; verify accepts it. Unit facts show that the writer holds at most one chunk in memory, the header holds only the named fields, and the writer refuses a never-list path (both device records and a root key file). On Postgres, the worker's result states the limit. Settings shows no Export or Verify row.

#### A12b Passphrase, the keys that follow the brain, and an offline restore
- **When:** M2 · **Size:** L · **Needs:** A12a, E2, E4b, C-S1 · **Proof:** auto, second machine
- **Change:** H reuses this format unchanged. Contents and defaults follow R12 and Decision 1.20.
  - **Key:** PBKDF2-HMAC-SHA256, 600,000 iterations, cost in the header; the reader refuses a lower cost. Passphrase of at least 12 characters. The derived key wraps a random per-archive key that encrypts the chunks. Remove the key file beside the data.
  - **Passphrase** travels only in the submit signal: never in screen state, logs or the archive.
  - **Records:** brain key and publisher key, through E2's seam.
  - **Vault entry:** values opened through custody and written inside the archive, in by default for a local file. Exporting with it is person-only: E4b's presence check in the handler, plus C-S1's mark. The root key never travels.
  - **Restore:** `IntoChat.OS --restore <archive>`, kernel stopped, passphrase from a prompt or standard input. It calls E4b's library check first and prints that a restore is a move, not a copy: stop using the old machine as that brain. Into an empty home: a new device that pairs again. Over a home with data: typed confirmation. Check the whole archive first, then move what it replaces to a dated folder beside the home, which stays until the person deletes it. Only the brain's data and two key records are replaced; device key, Iroh seed, peer store and root key stay. Vault values are sealed under this machine's root key and the archive's brain id.
  - **Settings row:** the Export and Verify rows, hidden until now, appear. Export has the passphrase, the vault switch labelled "Include keys and passwords in this file" (on), the archive path in the backups folder, the move sentence and the command. On Postgres it says that the database is not in this backup. No file chooser, no restore control, no route or Assistant tool. H3's switch for backups sent to another machine is a separate one, off by default.
- **Files:** `sdk/IntoChat.Sdk.Storage/`; `software/intochat/settings/Internal/Storage/BackupExportWorker.cs`; `software/intochat/settings/Internal/SettingsScreen.cs`; `software/intochat/settings/Internal/Panes/SettingsVaultAndAccessPanes.cs`; `os/IntoChat.OS/Program.cs`; `os/IntoChat.OS/Custody/Identity/Vault/VaultNeuron.cs` (a clear-value read only the export path can reach); E2's key store seam. The supervisor may not reference software packages, Npgsql or SQLite (`tests/IntoChat.Architecture.Tests.Unit/NamespacePurityFacts.cs:244-275`).
- **Done when:**
  - Round trip: export with the vault entry, delete the home and the root key, restore, boot. The chat, memory, secret and blob are there, with the same brain id and publisher public key and a new device id.
  - The archive holds no device key, Iroh seed, peer store or root key. With the vault entry off, chats return and secrets show as not set.
  - A wrong passphrase writes nothing. A short passphrase and a header below the cost floor are refused. The passphrase is found in no database, log or archive.
  - Restore over data is refused without the confirmation or by E4b's check. With both, the device id, device key and Iroh seed are unchanged. The peer store line is proven in E2a (M3).
  - Export with secrets is refused without the presence token; export without them is not.
  - A spec finds the Export and Verify rows, the switch label, the move sentence and the command; the command prints the sentence before asking for the passphrase.
  - The Linux leg runs in CI. A person runs the macOS leg on a second Mac or under a separate macOS user, never under the daily one: all homes of a user share that Keychain item.

#### A13 Stop saying "signed"; sign on macOS when credentials exist
- **When:** M1 (wording); the signing half in no milestone, when credentials exist · **Size:** S, then M · **Needs:** A4; signing half: Apple secrets and A11 · **Proof:** auto, credentials
- **Change:**
  - **Wording, before A16a.** Remove "signed" from the three update strings in Settings and from the winget template comment. Make the packager print SIGNED or UNSIGNED for each artifact in the job summary, where today it skips quietly. C's lane reviews the Settings edits.
  - **Signing, when the owner adds the Apple secrets.** The keychain import step and the signer (codesign, notarytool, stapler) already exist, and the signer already walks nested binaries. What is not known is whether the kernel, the sandbox runner and the local model server run under the hardened runtime with the Runner's entitlements. So the nightly rehearsal boots the signed build and runs one sandboxed package. If A16 shows that an unsigned Mac build loses access to its stored secret after an update, bring this half forward.
- **Files:** `software/intochat/settings/Internal/Panes/GeneralSettingsScreen.cs:120,271,273`; `eng/release/winget/IntoChat.yaml:3`; `tools/IntoChat.Release/Distribution/DesktopDistributionPackager.PlatformSigners.cs:42-43,94,101`; `ui/macos/Runner/Release.entitlements`.
- **Done when:** A search for "signed" over the Settings package and `eng/release/winget` finds no claim of signed updates; its output is recorded. "Import Signed Offline Bundle" (`AiProvidersScreen.cs:616`) is not an update claim and stays. The job summary states the signing state of each artifact. With credentials: `spctl -a -vv` reports a notarised Developer ID in the rehearsal job, and the signed build boots there and runs one sandboxed package.

#### A14 One kernel launcher on macOS
- **When:** M2 · **Size:** M · **Needs:** A4, A7, B8 part 1 · **Proof:** auto, Mac screen
- **Change:** Remove the kernel-launching half of the Swift supervisor. It looks for a binary named `IntoChat.OS.Kernel`, while the packager writes `IntoChat.Kernel`, so it cannot start a kernel in a packaged build. Meanwhile it leaves the base URL at a fixed local port and the presence token empty, while the real kernel listens on a dynamic port. Keep a small reader of the values `IntoChat.OS` already sets for the Flutter process: `INTOCHATOS_UI_BASE`, `INTOCHAT_PRESENCE_TOKEN` and `IntoChatOS__Home`. Point every caller at that reader. The PIN vault helper in the same file (lines 121-155) is not part of the launcher and stays. If the Runner is started without those values, show one clear message and not a dead window. Workstream B owns `ui/macos/Runner`. Make this as one separate change, reviewed by B8's owner. It lands after B8 part 1 and B13, and before B8 parts 2 to 5, S7 and E12.
- **Files:** `ui/macos/Runner/KernelSupervisor.swift:14-120,159-409` (launcher, lock, keychain and presence helpers that lose their callers); `ui/macos/Runner/AppDelegate.swift:218,322,895,1383`; `ui/macos/Runner/MainFlutterWindow.swift:59-64`; `ui/macos/Runner/MenuBarController.swift:322`.
- **Done when:** In a packaged Mac build a deep link reaches the live kernel and the request is in the kernel log; a person checks this and attaches a screenshot or log excerpt. No reference to `IntoChat.OS.Kernel` remains under `ui/macos`. Flutter tests and the macOS package job are green.

#### A15 Document corrections, one pass
- **When:** M4 · **Size:** M · **Needs:** A6, G13, S1, every workstream's and every app's correction lines · **Proof:** auto, owner
- **Change:** Apply every line in the corrections issue and close it. This workstream's own:
  1. The frozen kernel is 13 files, 539 lines and two Orleans package references, not "11 files, 307 LOC, 0 NuGet deps". Add a fact on file count and references.
  2. There is no `Entity<TState>`; the base class is `Neuron<TState>`.
  3. A package is one project with `Contracts`, `Internal`, `Specs` folders; there is no `*.Contracts` project.
  4. The mesh transport is the Rust library `native/intochat_net` through P/Invoke (ADR-0009).
  5. Vectors are 256-D; 384-D is a target.
  6. User blobs are in `<home>/state/cas`; `<home>/cas` is installed software.
  7. ADR-0002 and the SQLite project description note SQLite in the kernel. Accepted ADRs get dated notes only.
  8. The launch checklist names commands and a winget file that exist.
  9. The product spec describes Notes and Spaces as they were built, and `GEMINI.md` no longer mentions Gallery.
  10. Add one page on how an app exposes tools to the Assistant, as S1 built it (R14).

  `VISION.md` and `docs/v2/README.md` state only what was built (candidates: device identity, pairing without a server, access per scope, the tunnel and its limits, cluster inference, encrypted backup to a home box, signed knowledge files) and what does not exist, such as routing by synapses between apps.
- **Files:** `AGENTS.md:15,28`; `README.md:68,80`; `VISION.md:17,29-30`; `CONTRIBUTING.md:17`; `GEMINI.md:11,18,28`; `docs/adr/0001-frozen-digitalbrain-kernel.md:1,11`; `docs/adr/README.md:7`; `docs/adr/0002-dockerless-desktop-default.md`; `docs/specs/product-spec.md`; `docs/specs/software-sdk-standard.md`; the new tools page in `docs/guides/`; `docs/specs/digitalbrain-spec.md:11`; `docs/v2/memory-and-mesh.md:52,65,69`; `docs/v2/README.md`; `docs/guides/launch-checklist.md:6,13`; `software/sqlite/sqlite/Sqlite.Software.Sqlite.csproj:6`; `.agents/skills/intochat-loop/SKILL.md:37`; `tests/IntoChat.Architecture.Tests.Unit/IdealArchitectureRatchetFacts.cs:10-31`; files named in the issue.
- **Done when:** Each listed line matches the code. The new architecture fact is green. Every path in the launch checklist exists. The tools page names only tools, files and rules that exist. The issue has no open line. The vision documents claim nothing that was cut. `git log` shows no edit to `VISION.md`, `AGENTS.md` or an accepted ADR by another step, apart from E1's new ADR-0009 and its index row.

#### A16 Second pre-release and a real upgrade proof
- **When:** M4 · **Size:** L · **Needs:** A16a, A11, A13 (wording), F18 · **Proof:** second machine, cluster
- **Change:**
  1. Land the branch on `master` on the owner's word, then cut a second pre-release from that commit under A16a's gating. A11's boot check runs inside it.
  2. Two Macs on the preview channel, in use on an earlier pre-release, update in place. Record the version before and after. Check that a chat, a setting **and a stored secret** made earlier are still readable. Update in place of an unsigned Mac app has never been shown, and the Keychain may refuse the updated binary. If the secret check fails, bring the signing half of A13 forward.
  3. A person updates the cluster's one kernel, on the head box, with F18's pinned script. A setting made before the update must be there after it. No self-update is attempted and the unit is not changed.
  4. Write the transcript to `docs/reports`, with channel, versions and checks. Name machines by role only.

  If the update path needs no code, this step is M.
- **Files:** one transcript in `docs/reports/`; workflow files only if this run shows a fault in A16a's gating. Read: `os/IntoChat.OS/Updates/VelopackAppUpdater.cs:298-305,336-345`; `eng/verify-macos-update.sh`.
- **Done when:** Both Macs run the second pre-release after updating in place and still show the earlier chat, setting and secret. The cluster's kernel runs it and still shows the earlier setting. The transcript is in the repository. No release appeared in the cloud repository, the `:latest` tag did not move and no NuGet package was pushed.

#### A16a First pre-release, on a preview channel
- **When:** M1 (last step) · **Size:** M · **Needs:** A4, A6, A6a, A6b, A6c, A7, A7a, A10, A13 (wording), C-S6, D2, D2a, D4, E2, S3, S4, the M1 list of every app card · **Proof:** Mac screen, owner
- **Change:**
  1. For a pre-release, three things must not happen: the `:latest` container tag, the NuGet push, and the trigger of the cloud repository. Add an output to the release gate that says whether the release is a pre-release. Read it from the release itself, so a manual re-run with `release_tag` is gated too. Attaching the kernel tarballs and pushing NuGet packages sit in one job, so gate the push step and not the job. The tarballs and their checksum file are still attached, because the cluster installs from them (F18). Skip the mobile jobs for a pre-release too: today every published release also builds and attaches Android and iOS packages. Test all three gates before anything is published.
  2. Write a short note on how to put a Mac on the preview channel. The updater asks for pre-releases only when the channel is not `stable`, and `stable` is the default.
  3. When all needed steps are in, not on a date, land the branch on `master` through the one pull request and wait for green `ci` there. Then tag that `master` commit and publish the pre-release. Landing and publishing each need the owner's word (Decision 1.7).
  4. Check by hand, because A11 does not exist yet: install on a Mac, write a chat, quit, start, find the chat; read the status record and the brain id; unpack the linux-arm64 tarball. Before anyone else gets the preview, install a second build over the first on that Mac and read a secret stored by the first. The Keychain may ask about, or refuse, the changed unsigned app, and then the vault cannot open. If that happens, bring the signing half of A13 forward.
- **Files:** `.github/workflows/release.yaml:104-135`; `.github/workflows/_release-containers.yaml:156`; `.github/workflows/_release-packages.yaml:83,122,135`; `.github/actions/release-gate/action.yaml:10-19`; `docs/guides/getting-started.md`.
- **Done when:** The pre-release is tagged on a `master` commit with green `ci`. It carries four desktop artifacts, both kernel tarballs and the checksum file. No release appeared in the cloud repository, `:latest` did not move and no NuGet package was pushed; the run is linked. On a preview-channel Mac the chat survives a restart, the status shows a durable engine and "mesh native: loaded", and the brain id is not `owner` (note or screenshot). A Mac on `stable` is not offered it. The linux-arm64 tarball matches its checksum and holds `libintochat_net.so` for arm64.

**Ids that are not steps here:**

- **A9:** means F18, which installs the bare kernel from the linux-arm64 tarball under systemd and has the one-home move in its runbook.
- **A9a:** no step. Nothing starts the supervisor with a bind on every interface. Known limit: whoever runs `IntoChat.OS --headless` that way meets a failing health wait.
- **A12:** means both A12a and A12b.

### B. UI kit and shell

Fix the shared causes of poor layout, a theme that never reaches the client, server-side platform text, macOS shell defects, and design tokens that disagree. Each is fixed once, in the kit and the Flutter host, so existing screens improve without a redesign. Add a picture loop that shows every visual change, and one native "pick file / save file" control for C# screens.

**Rules for this workstream:**

- No change in `framework/src`. No new layout node. No redesign of any app screen here.
- Change defaults in the Flutter host, not at the C# call sites.
- Dart nodes and parsers are written by hand, and the wire check compares only node kind names. Every new wire field gets its own C#-to-Dart round-trip test.
- A change to a screen that has a fixture refreshes the fixture and its goldens in the same commit. Goldens are blessed on Linux only, in the two default themes, at comfortable density. Never merge PNG files: take either side and bless again.
- A Hidden or deleted screen has no fixture. The step that hides or deletes it removes the fixture; the step that lists it again adds one.
- One view is shared by all clients of a brain. The server sends neutral tokens, Flutter resolves them, and the client never reports its operating system.
- The native title bar is the only title bar. Closing the primary macOS window hides it, so the kernel stays up.
- B owns `ui/macos/Runner`. Edits there by A14, S7, E5, E6 and E7 are made by their own workstream and ordered by B8's owner: B6, B8 part 1, B13, A14, B8 parts 2 to 5, S7, E6, E5, E7.
- B makes its own small edits in files owned by C (`ChatScreen.cs`, Settings package) and D (the two Files builders); the owning lane reviews them.
- macOS work cannot be proven in Linux CI. Keep screenshots with the change. If nobody checked Windows or Linux, say so; that line stays open.

#### B1 View fixtures from the existing specs
- **When:** M1 · **Size:** L · **Needs:** A1 to A4; Setup M1 items 1, 2, 4, 5 and 6 before the onboarding and vault-prompt fixtures · **Proof:** auto
- **Change:** Add `ViewFixture.Match(name, bundle)` to `IntoChat.Testing`. With `INTOCHAT_UPDATE_VIEW_FIXTURES=1` it writes `ui/test/fixtures/views/<name>.json`. Otherwise it compares, and on a difference fails the spec and prints the JSON diff. Normalise line endings first (repo `.json` is CRLF). A bundle holds app id, default and minimum window size from the screen attribute, the root view, and child views by path (Settings panes need these). Every calling spec uses a fixed `TimeProvider` through the harness service hook, and has no OS-chosen text, machine name, core count or OS description. The spec passes its screen's random id patterns (a fixed prefix plus random characters); the helper replaces matches with placeholders numbered by first appearance. First list: settings-appearance, settings-ai-providers, onboarding, vault-prompt, calculator, notes (needs a new minimal open step). Setup M1 item 3 refreshes the onboarding fixture once. E7 adds Devices, F14 its cluster card and H its own rows with this helper. By the end of M2 every Ready or Preview screen has two fixtures, filled and empty; the step that sets a screen Ready or Preview adds them. Make the empty one with `Screen.Preview(state)` (`sdk/IntoChat.Sdk.UI/Screens/Screen.cs:104`). A test compares the listed screens with the fixture folder. Record each bundle's node count and bytes in a committed baseline, next to the limits of 512 nodes and 1 MiB (`sdk/IntoChat.Sdk.UI/ViewValidation.cs:148, 213`). A folder README states the format, rules, update command, and each excluded screen with the rule it breaks.
- **Files:** `sdk/IntoChat.Testing/ViewFixture.cs` (new); `software/intochat/{settings,calculator,notes}/Specs/`; `ui/test/fixtures/views/`. Reuse `SoftwareTestHarness`, `ViewValidation.Serialize` (`sdk/IntoChat.Sdk.UI/ViewValidation.cs`) and the pattern in `software/intochat/tasks/Specs/TasksSteps.cs`.
- **Done when:** One bundle is committed for each screen on the first list. Two runs give zero diff. macOS and Linux runs give the same bytes after line-ending normalisation. Changing a screen's `Render` without its fixture fails the spec and prints the diff. The node and byte baseline is committed. The folder test fails for a Ready or Preview screen that has no filled and empty fixture and is not named in the README; at the end of M2 the README names only screens that break a fixture rule. The README is complete.

#### B1a Client shortcut labels; fixtures for Chat and Command Center
- **When:** M1 · **Size:** M · **Needs:** B1 · **Proof:** auto
- **Change:** Add C# `ClientText` with constants that produce neutral tokens for four shortcuts: Command Center, New Chat, Settings, Save. One table of (node kind, property) pairs may carry a token: `trailingBadge` on list items and command catalogue rows, `shortcutHint` on the search box and command palette, `label` of `KeyCap`. Keep it in C# and Dart. Add one Dart shortcut registry: id, key per platform, label per platform. The host resolves tokens only where a listed property is rendered; never in `value`, `text`, `code`, `key`, `args`, titles or subtitles. Encoding rejects nothing; an unknown token shows as written. Labels start as the strings Chat and the Command Center print today (Settings spelling differs). Replace the server OS text at `ChatScreen.cs:1135` and `CommandCenterScreen.cs:111-113` and its uses; the Command Center view title loses the key. Then capture both fixtures. The chat fixture holds one assistant reply with a model label and one failed send whose bubble has actions. If a failed send breaks B1's rules, leave it out and say so in the README.
- **Files:** `sdk/IntoChat.Sdk.UI/ClientText.cs` (new); `ui/lib/shell/` (registry); `ui/lib/runtime/host/*.dart`; `software/intochat/chat/Internal/ChatScreen.cs`; `software/intochat/ui/Internal/Shell/CommandCenterScreen.cs` (D1 edits it too; the second to land refreshes the fixture); `software/intochat/chat/Specs/Steps/`; `software/intochat/ui/Specs/`.
- **Done when:** A Flutter test finds the Mac label on macOS and the Ctrl label on Windows. Both fixtures hold tokens, no key glyphs, and the same bytes on macOS and Linux. A text box value and a chat bubble that contain literal token text are unchanged on screen and in the submitted command. An unknown token publishes and shows as written. A parity test fails when a token or table entry exists on one side only, and proves every `ClientText` token is in the Dart registry.

#### B2 Flutter goldens of the fixtures
- **When:** M1 · **Size:** L · **Needs:** B1, B1a (chat and command-center goldens) · **Proof:** auto, plus one container run on a Mac
- **Change:** Put `flutter_test_config.dart` in `ui/test/goldens/` only, so other tests keep their text sizes. It loads the four bundled font families and the icon font. One test tagged `golden` reads every bundle in `ui/test/fixtures/views/` and renders it in WarmPaperLight and WarmInkDark at the default window size, plus the minimum size for settings and chat (and for Tasks once it has a fixture). Parse with `UiNode.parse`; pump through `NeuronWindowScreen` with reduced motion and a fake repository that serves child views by path; assert zero Flutter errors and `matchesGoldenFile`. The same test also pumps every bundle at its minimum window size and fails on overflow; that check stores no picture. Add one kit-sheet golden from the existing all-nodes tree. CI: run `flutter test --tags golden` on the Linux job, upload failure and diff images, and raise the 10-minute limit. The step only reports until B3, B4 and B5 have landed; then a small change makes it a gate. CI has no container today: it installs Flutter 3.47.6 on `ubuntu-latest` or a self-hosted x64 runner. Pin one linux/amd64 image with that Flutter version and run the CI golden step in it. Bless with a documented command that runs the same image (main way), or a manual workflow with `contents: write` that commits to the branch. That push starts no new checks, so re-run them or push an empty commit. GitHub can start that workflow by hand only once its file is on `master`; until then use the container command.
- **Files:** `ui/test/goldens/` (config, test, README with the rebase rule, PNGs); `.github/workflows/_ci-flutter.yaml` and one new manual workflow (A's lane reviews both). The Flutter version is set in `.github/actions/setup-toolchain`. Reuse the pump pattern of the all-nodes test in `ui/test/neuron_ui/`, the file that Gallery M1 item 3 renamed.
- **Done when:** PNGs are committed per bundle and theme, with the minimum-size ones and the kit sheet. A bundle that overflows at its minimum window size fails the test. Two runs without a change give identical bytes. Non-golden Flutter tests give the same results as before. In report mode a padding change uploads diffs and stays green; as a gate it fails. A person on a Mac runs the container command and gets CI's bytes. The change that adds the chat golden states whether the failed send's actions and the reply's model label are drawn; B7 and G3 read that.

#### B3 Row default: text fields fill the line
- **When:** M1 · **Size:** M · **Needs:** B2 · **Proof:** auto
- **Change:** One host function decides how to draw a row with no `Extents` and no `Justify`, by node kind and arithmetic. No measuring, no new render object, no C# call site edited. Fill kinds: `TextBox`, `SearchBox`, `PasswordBox`, `TextArea`, `TagInput`, `Column`. Compact kinds: `Button`, `IconButton`, `Select`, `Toggle`, `Badge`, `StatusPill`, `KeyCap`, `BrandIcon`, and a nested `Row` with no fill child. Draw a Flutter `Row` with fill children expanded only when it has at least one fill child, all others are compact, the width is bounded, and the width is at least fill count × minimum fill width + compact count × nominal compact width + gaps. Keep both numbers in one commented place. In every other case keep today's `Wrap` unchanged. A row whose `Extents` count differs from its child count keeps the wrap, with a debug assertion; a spec-time check fails, and the live encode path does not throw. If overflow appears, fall back to `Wrap` with a computed width for fill children.
- **Files:** `ui/lib/runtime/host/ic_view_host.dart` (Row branch, lines 230-264); `sdk/IntoChat.Sdk.UI/ViewValidation.cs`; `ui/test/controls/`.
- **Done when:** In a widget test on a hand-built row, a text box, a select and a button share one line at a default window width and wrap when the width is below the estimate. Goldens of screens whose rows have no fill child are byte-identical. Widget tests cover: no fill child, one fill child, below the estimate, unbounded width, nested row with a fill child, non-compact child. No overflow at default or minimum size. The change lists the rows that moved, recounted from the fixtures.

#### B4 Page frame, dialogs over the window, grid floor, remove `Column.Extents`
- **When:** M1 · **Size:** M · **Needs:** B2, B3, D1 · **Proof:** auto
- **Change:** (a) Roots that are not full-viewport nodes get padding from the density `sheetPad` token instead of the fixed 20 px, in both the plain and the overlay path. (b) Those roots are capped at 1200 px and centred. A root `Column` overrides this with `MaxWidth`: a positive value is its cap, zero means full width. The overlay path carries `maxWidth` to the column it rebuilds. Lift `ModalOverlay`, `Drawer` and `ContentDialog` to the window over any root, full-viewport ones included; today only the first two are lifted, and only under a `Column` root, while `ContentDialog` is drawn inline. A full-viewport root stays full-window when a dialog or drawer opens, and is never capped at 1200 px. (c) Add optional `MinItemWidth` to `Grid` in C# and Dart. Unset: keep the declared column count while each item is at least about 72 px wide, otherwise use as many columns as fit. This replaces the single 520 px breakpoint. Set: the most columns that fit at that width, up to the declared count. Set it nowhere unless a golden needs it. (d) Delete `Column.Extents` in C#, the Dart node and the parser; name it in the commit as a breaking change of a packable SDK. Add nothing to `ScreenAttribute`.
- **Files:** `ui/lib/shell/neuron_window_screen.dart` (lines 199-243); `ui/lib/controls/layout/ic_panel.dart`; `sdk/IntoChat.Sdk.UI/Controls/Layout.cs`; `ui/lib/wire/parsers/ui_node_parser.dart`; `ui/lib/wire/nodes/ui_node.dart`.
- **Done when:** Widget tests show: at 1440 px content is capped and centred; `MaxWidth` zero fills; a drawer and a `ContentDialog` on a `Column` root cover the window while content stays capped; the same two over a full-viewport root cover the window while that root keeps its full size; a hand-built three-column board keeps three columns at 680 px. Once Calculator M1 has landed (batch 10), its golden at 380 by 540 shows a 4-column keypad; Calculator M2 removes the keypad. A round-trip test covers `MinItemWidth`. A search for `Extents` on `Column` finds nothing. `dart run tool/generate_wire.dart --verify` (in `ui/`) and the architecture tests pass.

#### B5 Kit rules enforced in one place
- **When:** M1 · **Size:** M · **Needs:** B2 · **Proof:** auto, plus Mac screen for one glyph check
- **Change:** (a) One border per level: `IcPanel` reads its nesting depth from an inherited widget. A panel inside a panel draws no border and no shadow and uses the alternate surface tone. The framed shell panes of `SplitPane` (`ic_panel.dart:113-138`) count as a border level. (b) Monospace only for code, key caps and numeric readouts; `StatusPill` and `TreeView` stop using the code style. (c) Type floor: replace the 22 literal font sizes from 9 to 11 in `ui/lib` with tokens. The guardrail test gets a committed baseline of literal font sizes that may only fall, starting at what remains of today's 49. Heading 3 and panel titles use the 16/24 token. An architecture test holds the same kind of falling baseline for raw gap, padding and text-size numbers in C# screen code (about 31 today). (d) One `fontFamilyFallback` list per platform in the base text style, with a unit test per platform. Add one golden line with Latin, Cyrillic and key glyphs. No golden claims Chinese, Japanese or Korean, because no bundled font covers them.
- **Files:** `ui/lib/controls/layout/ic_panel.dart`; `ui/lib/controls/display/ic_status_pill.dart`; `ui/lib/controls/navigation/ic_tree_view.dart`; `ui/lib/theme/ic_typography.dart`; `ui/test/architecture/design_system_guardrails_test.dart`; `tests/IntoChat.Architecture.Tests.Unit/` (raw number baseline); the controls with the 22 literals.
- **Done when:** The kit-sheet golden shows a nested panel with one border, a panel inside a framed split pane without a second border, and panel titles at 16/24. Status pills and tree rows render in Inter. The guardrail test fails on a new literal size and on a count above the baseline. The architecture test fails when a screen adds a raw gap, padding or text-size number. The fallback test passes for each platform. On a Mac, Chinese, Japanese and Korean text shows glyphs, not empty boxes; record whether Windows and Linux were checked.

#### B5a Read the Windows and Linux runners
- **When:** M0 · **Size:** S · **Needs:** none · **Proof:** auto (reading only)
- **Change:** Changes no code. Read the three runner files. For each runner record with path and line: how a window gets its title; what close does and whether the kernel stays up; local and global shortcuts and default keys; how the title bar gets its light or dark look; launch arguments of a new window; whether file dialogs exist; how secure and secondary windows are created. Write a table below this card in `docs/plans/VISION-AND-PLAN.md`, correct the cards B6, B8 and B13, and list what only a Windows or Linux machine can confirm. Known already: Windows has `pickFiles` and `pickSaveFile` (`flutter_window.cpp:416`, `:465`), Linux has neither and answers "not implemented" (`my_application.cc:1152-1153`). Both handle `setWindowTitle` and `closeNativeWindow`, and both open a window as a new process with `--into-window-*` arguments (`flutter_window.cpp:1345-1377`, `my_application.cc:782-809`). Windows sets the dark title bar from the system value only (`win32_window.cpp:48`, `:580`).
- **Files:** read `ui/windows/runner/flutter_window.cpp`, `ui/windows/runner/win32_window.cpp`, `ui/linux/runner/my_application.cc`; edit `docs/plans/VISION-AND-PLAN.md`.
- **Done when:** Every table cell holds a path and line or "not present", and B6, B8 and B13 are corrected where the reading contradicts them.

**What the runners do today** (read at commit `8a027c45`). `flutter_window.cpp`, `win32_window.cpp`, `main.cpp` and `window_geometry_persistence.h` are in `ui/windows/runner/`; `my_application.cc` is in `ui/linux/runner/`. In the Linux column a bare `:line` is `my_application.cc`. "Not present" means a search of the runner found nothing. Files that start with `engine:` belong to Flutter, under `engine/src/flutter/shell/platform/`, read in 3.47.8; the files cited are the same in 3.47.6, which `ci` pins.

| Question | Windows | Linux |
| :--- | :--- | :--- |
| Title of a new window | `--into-window-title=`, else "IntoChat" (`main.cpp:53-54`, `:120-121`), passed to `CreateWindow` (`win32_window.cpp:231-232`) | Same argument (`:1321-1334`). With a GTK header bar only the bar gets it (`:1383-1389`); without one the window does (`:1391`) |
| Titles fixed in the runner | "Ino", "Command Center", "IntoChat Tray" (`main.cpp:38-46`); "IntoChat Settings" from the tray menu (`flutter_window.cpp:1876`) | "Ino", "IntoChat Console" (`:1334`) |
| Title changed later | `setWindowTitle` (`flutter_window.cpp:744-758`, `win32_window.cpp:418-422`) | `setWindowTitle` sets bar and window (`:995-1014`) |
| Closing the primary window | Hides it (`main.cpp:200`, `win32_window.cpp:450-454`). The tray icon brings it back (`flutter_window.cpp:1834-1842`); tray Quit ends the process (`:1878-1884`) | Saves the position (`:218-247`, `:1403-1404`). Then the Flutter engine stops the close, asks Dart, and quits the application when Dart agrees (`engine:linux/fl_view.cc:95-99`, `engine:linux/fl_platform_handler.cc:123-149`, `engine:linux/fl_platform_handler.cc:119`). The app ends and stops its child windows (`:1494-1504`) |
| Kernel after that close | Stays up, because the UI process lives on. Kernel code in the runner: not present. The launcher stops the kernel when the UI process ends (`os/IntoChat.OS/Program.cs:217-222`, `:238`) | Stops, because the UI process ends. Kernel code in the runner: not present. Same launcher (`os/IntoChat.OS/Program.cs:217-222`, `:238`) |
| Closing any other app window | Ends that window's process (`main.cpp:173-174`, `win32_window.cpp:457-463`) and the windows it started (`flutter_window.cpp:328-335`, `:1672-1691`) | Ends that window's process and the windows it started (`:1403-1404`, `:1494-1504`) |
| Command Center window | Hides on close (`main.cpp:137-138`) and when it loses focus (`flutter_window.cpp:1747-1752`) | Hides when it loses focus (`:306-313`, `:1369-1370`) |
| `closeNativeWindow` | Asks a window to close, only if this process started it (`flutter_window.cpp:550-563`, `:1399-1416`) | Sends `SIGTERM`, only to a window this process started (`:871-902`) |
| Telling Dart that a window closes | In the runner: not present. The engine does it: before the last window of a process closes or hides, it sends `System.requestAppExit` and waits for the answer (`flutter_window.cpp:1698-1704`, `engine:windows/windows_lifecycle_manager.cc:41-63`). Listener in `ui/lib`: not present, so Flutter answers "exit". Not sent when a window ends its child windows (`flutter_window.cpp:1672-1691`) or on tray Quit (`:1878-1884`) | In the runner: not present. The engine sends the same request (`engine:linux/fl_view.cc:95-99`). Listener in `ui/lib`: not present. Not sent on `SIGTERM`, which `closeNativeWindow` and a closing parent use (`:892`, `:123`) |
| Local shortcuts | Not present. Flutter binds Ctrl+K, Ctrl+/, Ctrl+comma and Ctrl+N (`ui/lib/shell/intochat_app.dart:551-577`) | Not present. Same Flutter bindings (`ui/lib/shell/intochat_app.dart:551-577`) |
| Global shortcut, default | Ctrl+/, then Ctrl+Shift+Space, then Alt+Shift+Space (`flutter_window.cpp:1049-1060`). Primary window only (`:303-307`). Opens the separate Command Center window (`:1708-1713`, `:1130-1162`) | Ctrl+/, primary window only (`:1448-1452`). If the desktop portal answers, the code reports success and binds no key (`:395-413`). Otherwise an X11 grab: Ctrl+/, then Alt+Space, then Ctrl+Shift+Space (`:414-454`) |
| Changing it, and its label | `setGlobalHotkey` (`flutter_window.cpp:820-837`); `getHotkeyLabel` (`:411-414`) | `setGlobalHotkey` (`:1065-1076`); `getHotkeyLabel`: not present |
| Title bar light or dark, at start | From the system value `AppsUseLightTheme` (`win32_window.cpp:46-48`, `:570-583`), at creation (`:212`, `:244`, `:348`) | Not present. GTK draws the bar only on GNOME Shell or outside X11; on other X11 desktops the window manager does (`:1373-1392`) |
| The same, while open | Read again on `WM_DWMCOLORIZATIONCOLORCHANGED` (`win32_window.cpp:507-509`). A call from Dart: not present | Not present |
| Arguments of a new app window | `--into-window-` with `app`, `title`, `kind=secure`, `w`, `h`, `min-w`, `min-h`, `place`, `uri`; then `--into-parent-hwnd` and `--presence-token` (`flutter_window.cpp:1345-1369`, `:1233-1264`). Read in `main.cpp:34-96`, except `--presence-token`: the runner passes all arguments on (`main.cpp:117`) and Dart reads that one (`ui/lib/runtime/transport/host_env.dart:14`) | `--into-window-` with `app`, `title`, `uri`, `w`, `h`, `min-w`, `min-h`, `place` (`:781-822`). Read in `:1313-1330` and `:1394-1401`; reading `place`: not present |
| Arguments of the Command Center and companion windows | `--into-window-kind=console` (`flutter_window.cpp:1147-1148`); `--into-window-kind=orb --background` (`:1442-1444`) | `--into-window-kind=console` (`:259-260`); `--into-window-kind=orb`, with `--background` when hidden (`:679-686`) |
| Dialog to open files | `pickFiles` (`flutter_window.cpp:416-463`) | Not present; answers "not implemented" (`:1152-1153`) |
| Dialog to save a file | `pickSaveFile` (`flutter_window.cpp:465-509`) | Not present; answers "not implemented" (`:1152-1153`) |
| Cancelled or failed | Same answer for both: an empty list (`flutter_window.cpp:445-461`) or an empty string (`:503-507`) | Not present. Dart turns "not implemented" into an empty answer (`ui/lib/runtime/window/desktop_window_service.dart:322-326`, `:349-353`) |
| How a secondary window is created | A new process (`flutter_window.cpp:1371-1383`), which builds its window in `main.cpp:147-174` | A new process (`:824-833`), which builds its window in `:1372-1405` |
| How open windows are found again | By app id and document (`flutter_window.cpp:1318-1338`); focus and close look by app id only (`:1387`, `:1400`) | By app id only (`:763-778`, `:831`). A found window is not brought forward (`:768-770`) |
| Secure window | `secure` or app id `vault-prompt` (`flutter_window.cpp:385-386`) gives `--into-window-kind=secure` (`:1348-1350`, `main.cpp:47-49`); hidden from capture at creation (`flutter_window.cpp:298-300`) | Not present. `secure` is not read and a plain window opens (`:743-757`) |
| Capture guard switched later | `setWindowSecure` (`flutter_window.cpp:402-409`) | Not present (`:1152-1153`) |
| Where window positions are kept | `%LOCALAPPDATA%\IntoChat\window-geometry.txt` (`window_geometry_persistence.h:44-56`) | `window-geometry.ini` in the user's config folder (`:131-134`) |

Only a Windows machine can confirm:

1. The title bar of an open window repaints when the dark attribute changes, on Windows 10 and on Windows 11.
2. Switching Windows between light and dark sends the one message the runner listens for (`win32_window.cpp:507`).
3. Which of the three global keys gets registered, and what Ctrl+/ opens while IntoChat is in front: the separate window or the one inside the app. The key is a fixed position (`VK_OEM_2`), so check a keyboard that is not US.
4. The kernel answers while the primary window is hidden, the tray icon brings the window back, and tray Quit stops the kernel.
5. The secret prompt is black in a screen capture, as a sheet and as a window.
6. Both file dialogs open over a secondary window; a cancel, and a selection too long for the buffer (`flutter_window.cpp:435-442`), give the answers in the table.
7. The title bar button of an app window, and of the primary window, makes the engine send `System.requestAppExit` to Dart. The engine sends it only when it counts one top-level window in the process (`engine:windows/windows_lifecycle_manager.cc:56`).

Only a Linux desktop can confirm (GNOME and one other, Wayland and X11):

1. Who draws the title bar, whether it follows GTK's dark preference, and which title the task switcher shows when only the header bar has one.
2. Closing the primary window sends `System.requestAppExit` to Dart, then ends the app and the kernel. Closing an app window sends it too.
3. A window that was closed can be opened again. The runner never collects an ended child process, so `kill(pid, 0)` should still find it and the runner then answers "opened" without opening anything (`my_application.cc:763-778`, `:826-833`).
4. Whether any global key works where the desktop portal answers; on X11, whether the grab works with Num Lock on, and what happens when another program holds the key (`my_application.cc:383-389`).
5. Whether the tray icon appears. After a start with `--background` the window stays hidden, and the tray icon is the runner's own way to show it (`my_application.cc:1161-1163`, `:1218-1223`).
6. GTK's file chooser over the primary and a secondary window, once B13 adds it.
7. No black flash before the first frame (`my_application.cc:1412-1415`).

#### B6 Appearance reaches Flutter and the native title bar
- **When:** M1 · **Size:** L · **Needs:** B5a; C-S1 before the Appearance rows · **Proof:** Mac screen (Windows and Linux title bars need those machines)
- **Change:** Server: add `ThemeMode` (default `auto`, serializer id 15; 9 is a retired gap) to `DesktopShellProjection`. Client: `fetchDesktopProjection` parses theme mode, style preset and reduced motion; `_bootstrapSession` applies them in every engine. Density is not wired and its projection field stays. First frame: runners pass the current values as launch arguments beside `--into-window-app`, and remember the last values next to the saved window geometry for the next start. On Windows and Linux each window is its own process, and the Command Center window is started in another place than app windows: pass the values in both. Take them from the values in force, not from the process's own start arguments, which is what `BuildForwardedLaunchArgs` copies (`flutter_window.cpp:1248-1264`). Linux has no such helper, and its argument arrays have fixed sizes (`my_application.cc:259`, `:811`): enlarge them. On Windows remember the values in a file of their own, because `window-geometry.txt` is rewritten whole and loses lines it does not know (`window_geometry_persistence.h:83-96`, `:267-281`). On Linux use a group of their own in `window-geometry.ini`. Live: a pump in the workspace event stream re-reads settings on `UserSettingsChanged` and sends `appearance-changed` only when values differ from the last sent. The route `/brains/{brainId}/workspace/events` takes a filter so secondary windows start only this pump; the main window keeps the full stream; all engines except the orb subscribe. After a reconnect the client re-reads the projection. Title bar: one host call `setWindowAppearance(light | dark | auto)` for every window at start and on change (macOS window appearance, Windows dark title attribute, Linux GTK dark preference), sending the resolved brightness when a preset forces one, otherwise the mode. On Windows and Linux the call reaches only the window of the calling process, so every engine makes it for itself. Windows sets the attribute from the system value at creation and again on a system colour change (`win32_window.cpp:212`, `:244`, `:348`, `:507-509`): keep the chosen mode in the runner and let `UpdateTheme` obey it, or the system value comes back. Linux sets nothing today. GTK's preference colours the bar only where GTK draws it; on X11 desktops other than GNOME Shell the window manager draws it and decides (`my_application.cc:1373-1392`). Command Center: delete the Dark Mode toggle, handler and state field (reserve its serializer id); searching "dark", "theme" or "appearance" shows a row that opens Settings at Appearance. Delete `toggleTheme`, `toggle-theme` and `_toggleTheme`. Appearance pane: keep mode, palettes and Reduce Motion, remove density, and note that `warm-ink` is always dark.
- **Files:** `software/intochat/ui/Contracts/DesktopShellProjection.cs`; `software/intochat/ui/Internal/Shell/Shared/{WorkspaceProjectionEndpoints,WorkspaceEventStream}.cs`; `software/intochat/ui/Internal/Shell/{UiShellJsonContext,CommandCenterScreen}.cs`; `software/intochat/settings/Internal/Panes/AppearanceScreen.cs`; `software/intochat/ui/Specs/command_center.feature` and `CommandCenterSteps.cs` (they assert `toggle:dark-mode`; rewrite that scenario); `ui/lib/runtime/transport/{kernel_client,host_env}.dart`; `ui/lib/shell/intochat_app.dart`; `ui/lib/runtime/window/desktop_window_service.dart`; the three runners: `ui/macos/Runner/`, `ui/windows/runner/{flutter_window,win32_window,main}.cpp` with their headers, `ui/linux/runner/my_application.cc`.
- **Done when:** C# tests: the projection returns the saved mode; an appearance patch sends exactly one event, a display-name patch none; a filtered subscription gets no file or companion events. Flutter tests: the event changes the palette, a repeat changes nothing, a reconnect causes one projection read. On a Mac with the system in Light, choosing Dark turns the open main and secondary windows dark, title bars included, without a restart; a new window is dark from its first frame; a restart shows no light frame; a change still arrives after a minute of sleep. The Command Center has no toggle and its search row opens Settings at Appearance. A settings spec shows the pane with mode, palettes and Reduce Motion, without density, and with the `warm-ink` note; the settings-appearance fixture is refreshed. Title bars on Windows and Linux follow the mode, or the line stays open; for Linux, record the desktop and who drew the bar.

#### B7 Device names, remaining platform text, bubble actions slot
- **When:** M2 · **Size:** M · **Needs:** B1a, B2, C-S1, D4, E2 · **Proof:** auto, plus Mac screen for the ArtCraft hint
- **Change:** Add a this-device token to `ClientText`, only for labels about the machine where the person sits. Extend B1a's table with button `label`, `tooltip`, `placeholder` and setting row `description`. Label the local mount in Files with the kernel host's display name from E2; if E2 slipped, use a neutral label that names no OS. Replace the OS checks below. Headings, subtitles, row titles, status pills (ArtCraft hub) and the Files custody text cannot carry a token: reword them without a key. Key caps carry it. The Settings keyboard description reads the same everywhere. The ArtCraft HTML page picks its hint in its own script. Add an architecture fact that forbids `OperatingSystem.Is*` in files that build views (include `FilesCatalogBuilder.cs`, not `AppVisibilityPolicy.cs`). Add a C# function that turns tokens into neutral words ("the Command Center shortcut", "this device"); C-A3b calls it. In the Flutter bubble, draw the actions slot on assistant replies as the user branch does, if B2's chat golden shows it missing. Add no action to any screen.
- **Files:** `sdk/IntoChat.Sdk.UI/ClientText.cs`; `ui/lib/shell/`; `software/intochat/settings/Internal/Panes/SettingsWorkspaceAndSystemPanes.cs:289-305`; `.../Panes/CompanionSettingsScreen.cs:37,57`; `software/intochat/files/Internal/FilesViewBuilder.cs:125-126`; `.../FilesCatalogBuilder.cs:414,422`; `software/intochat/files/Specs/FilesPickerAndOpenIntentFacts.cs:26` (asserts the OS label); `software/artcraft/suite/Internal/ArtCraftHubScreen.cs:101`; `.../ArtCraftWebEndpoints.cs:749`; `ui/lib/controls/display/ic_chat_bubble.dart`; `tests/IntoChat.Architecture.Tests.Unit/`.
- **Done when:** The new fact passes and fails when an OS check is added. A widget test finds the right, different device name on macOS, Windows and Linux. The served ArtCraft HTML has no platform key text and has the script; a person checks the hint on a Mac. The neutral-words function replaces every `ClientText` token. A widget test draws an assistant bubble with one action and a model label, and pressing the action sends its command once. Fixtures hold no key glyphs.

#### B8 Shell fixes, mostly macOS, in five parts
- **When:** M2 (part 5 as soon as F7 asks, which may be M1) · **Size:** L · **Needs:** B5a, B1a, B2; part 2 after Setup M1 item 5, D2, C-S1 and C-S1a, and before Setup M2 item 3; part 5 takes its wording from F7 · **Proof:** Mac screen (the Windows and Linux lines of parts 1 to 3 need those machines)
- **Change:** Five commits. Parts 4 and 5 are macOS only. **1 Titles:** window and docked-surface titles use the tile title (app name only on the primary window). Pass Pop Out on desktop, not web (reversed today). Add a test that an untitled chat header says "New chat"; Chat M1 item 1 sets that text. The load error names the tile title, not the app id (`neuron_window_screen.dart:173`). Add one golden each for the shared loading state and the shared error state. Delete the inner web header that is never shown (`showHeader`, lines 28, 99-127, 139-151). `design/DESIGN.md` gains: the screen name lives in the window chrome only; a header inside shows context and actions. Windows and Linux take the title of a new window from `--into-window-title`, so the Dart change reaches them. Three runner edits remain: the tray menu opens Settings with the fixed title "IntoChat Settings" (`flutter_window.cpp:1876`); Linux sets the title on the header bar but not on the window (`my_application.cc:1383-1389`); Linux must collect ended child processes, or opening a closed window again, Pop Out included, should report success and show nothing (`my_application.cc:763-778`). **2 Vault prompt:** Cancel stays a server command that clears the staged secret, then asks the host to close (the sheet, or the native close call in the secure window); a button cannot carry both a command and an intent. Close button, Escape and outside click send the same clear. Opening and saving also clear. On Windows and Linux `closeNativeWindow` closes only windows that the calling process started, so the secure window cannot close itself (`flutter_window.cpp:1399-1403`, `my_application.cc:884-899`): a runner that is asked for its own app id closes its own window. The title bar button can send the clear there too: the runners have no call for it, but the Flutter engine sends `System.requestAppExit` before the window closes, and no Dart code listens today (see the table below B5a). Listen with `AppLifecycleListener.onExitRequested` wherever the prompt is shown: send the clear, wait for it up to a short time limit so that a silent kernel cannot hold the window open, then answer "exit". On Windows the same request comes when the primary window only hides and the kernel stays up, so close the sheet there as well. The clear on opening is the fallback, because no request comes when the process is ended from outside, when its parent window closes, or on tray Quit. Today nothing opens the secure window: an app window passes every open request to the main window, which shows the sheet (`intochat_app.dart:336-358`, `:439-440`). Give it an opener or take it out of the check below. The root becomes plain content; the capture guard moves to the host frame and the window stays secure. Linux has no capture guard, neither at creation nor through `setWindowSecure`: the prompt is unprotected there, and the change says so. Say "Vault" in the four places below. In the same line of `design/DESIGN.md`, "Console" becomes "Command Center" and "Notes & Recorder" becomes "Notes". Do not touch C-S1a's check, `[OwnerSurface]`, the refused-write message or C-S1's mark. **3 Shortcuts:** the Dart registry is the source for labels and Flutter bindings. On Mac the Swift monitor keeps Cmd+K and Cmd+comma; Dart stops binding them, with a comment naming the Swift file. Match each label to the key really bound. The Windows and Linux runners have no local shortcuts, so Dart keeps all its bindings there. Their global key is a separate matter: Windows tries Ctrl+/, which Flutter binds too, and then two others (`flutter_window.cpp:1049-1060`). Read the real one with `getHotkeyLabel`, which no Dart code calls today, and add that call to the Linux runner. Ask in the main window: only that process registers the key, and in an app window the call answers with the fixed default (`flutter_window.h:137`). On Linux the portal branch reports success without binding a key (`my_application.cc:395-413`): bind the key there, or skip the branch and show no label. While a runner holds Ctrl+/ as the global key, the press never reaches Flutter: from any window it opens the separate Command Center window (`flutter_window.cpp:1708-1713`, `my_application.cc:341-353`). The Flutter binding of Ctrl+/ therefore counts only where the runner holds another key or none. In an app window the Flutter bindings of Ctrl+K and Ctrl+/ do nothing, and Ctrl+comma opens a Settings window that belongs to that window and closes with it (`intochat_app.dart:552-575`, `flutter_window.cpp:1672-1691`): send Ctrl+K and Ctrl+comma to the main window, as macOS does, and Ctrl+/ too where Flutter receives it. Do not add a second handler for Ctrl+/ where the runner holds it. **4 Primary window only:** `canBecomeMain`, `hidesOnDeactivate = false`, `isExcludedFromWindowsMenu = false`; or a plain window subclass, keeping the panel for orb, console and tray. **5** `NSLocalNetworkUsageDescription`, naming only this build's use (finding and reaching the team's cluster); `NSBonjourServices` only if F7 shows the need.
- **Files:** `ui/lib/shell/{intochat_app,surface_host,neuron_window_screen}.dart`; `ui/test/goldens/`; `ui/lib/runtime/window/desktop_window_service.dart` (native close, `:292-301`); `software/intochat/chat/Specs/` (header test); `software/intochat/settings/Internal/SecureVaultWindowScreen.cs`; `ui/macos/Runner/{MainFlutterWindow,MenuBarController}.swift`; `ui/macos/Runner/Info.plist`; `ui/windows/runner/flutter_window.cpp`; `ui/linux/runner/my_application.cc`. "Vault" wording: `intochat_app.dart:332`, `ui/lib/controls/overlays/ic_provider_model_picker.dart:285`, `MenuBarController.swift:95`, `design/DESIGN.md:55`.
- **Done when:** 1: tests prove a tile title that differs from the app id (for example "Command Center"), Pop Out on desktop only, "New chat", and the tile title in the load error; the loading and error goldens are committed; a search for `showHeader` finds nothing; on a Mac, one title per window and Pop Out opens a native window. 2: the fixture has no `ModalOverlay` root; cancel leaves no staged value and emits the close request; Escape and outside click send cancel; a widget test delivers `System.requestAppExit` and sees the cancel sent before the answer "exit", and the answer also comes when the kernel is silent; C-S1a's refused-caller spec is unchanged; no "PIN-Vault" or "Secret Vault" in the four places, and no "Console" or "Recorder" in that `design/DESIGN.md` line; on a Mac, both the sheet and the secure window show one frame, close, reopen empty and stay protected from capture. 3: each Flutter-bound entry has a matching label; Cmd+K and Cmd+comma act once from main and secondary windows. 4: the primary window can be main, is in the Window menu, takes part in cycling and stays visible when another app is active; orb and console are unchanged. 5: a test finds the key with text, the packaged bundle holds it, and the system prompt shows it. Windows and Linux, parts 1 to 3: each line of B5a's two lists that these parts touch is checked on such a machine, or recorded as open.

#### B9 JSON and Dart tokens agree, with a value gate
- **When:** M2 · **Size:** S · **Needs:** none · **Proof:** auto
- **Change:** Needs no design tool. Delete the two duplicate token copies in `design/exports`; exports go straight to the two consumed paths, so rewrite `design/EXPORT.md` section 2.A and the two `exports/` mentions in `design/README.md`. Make the colour cells of `figcraft_variables.json` equal to the values in `figcraft_tokens.g.dart`, which are what the app ships and what the contrast test reads. Regenerate the C# token file from the JSON. Extend `ui/tool/sync_tokens.dart --verify`, which today checks only class names in the Dart file and that the C# file matches the JSON. New rule: every colour, size and type value in the JSON must equal the constant in the Dart file. Replace the "zero hand-edits" wording in `design/EXPORT.md` section 3 with what is true: there is one copy of each file, and the git diff is the review.
- **Files:** `sdk/IntoChat.Sdk.UI/Theme/figcraft_variables.json`; `sdk/IntoChat.Sdk.UI/Theme/DesignTokens.g.cs`; `ui/tool/sync_tokens.dart`; `design/EXPORT.md`; `design/README.md`; delete `design/exports/figcraft_tokens.g.dart` and `design/exports/figcraft_variables.json`.
- **Done when:** `--verify` fails when one colour is changed by hand in either file and passes when they agree. `ui/test/design/palette_contrast_test.dart` gives the same result as before. No golden changes. `design/exports` holds no token copy.

#### B9a Bring the design file up to the shipped values (optional)
- **When:** M2 · **Size:** M · **Needs:** B9, Decision 1.22 · **Proof:** owner (FigCraft running with `--dev`)
- **Change:** In one FigCraft MCP session, with the design file not dirty, set the IcSemantic colour variables to the shipped values (about 75 cells in 12 modes) and export Dart and JSON. This first export must change nothing. Then raise the micro, group and overline sizes to 12 in Default and Comfortable, give the second "border/specular" variable its own name, and export again. Leave Compact sizes alone, because density is retired. Watch two side effects: the focus ring is an alias of the primary accent, so a re-export could move its WarmInk Dark value; and the generated name `borderSpecular2` is used at `ui/lib/controls/layout/ic_panel.dart:33`. Bulk variable editing through the MCP is not confirmed; without it, this is manual work for a person in FigCraft.
- **Files:** `design/IntoChat.figcraft` (through the MCP only; Git LFS binary); `ui/lib/theme/figcraft_tokens.g.dart`; `sdk/IntoChat.Sdk.UI/Theme/figcraft_variables.json`; `design/EXPORT.md`.
- **Done when:** The first export has no diff. The second differs only in the intended type sizes and the renamed variable. The contrast test and `sync_tokens.dart --verify` pass. Goldens change only where the type floor applies.

#### B10 Reference pictures from the design file (optional)
- **When:** M2 · **Size:** S · **Needs:** B9a · **Proof:** Mac screen (FigCraft running with `--dev`)
- **Change:** During B9a's session, export one PNG per reference frame through the FigCraft MCP. Cover the screens with a token-bound light and dark frame (Chat, Command Center, Settings panes, Notes, Tasks) and Onboarding. Export none for Spaces. File names carry the screen and the mode. Git ignores `design/exports/previews/` today (`.gitignore:75`); remove that line or the pictures cannot be committed. Add the refresh steps to `design/EXPORT.md`, and list screens without a frame there as "no design reference; the golden is the baseline". Build no index file, contact sheet, CI artifact or automated pixel comparison; a person compares design with app.
- **Files:** `design/exports/previews/` (new); `.gitignore`; `design/EXPORT.md` (export call in section 2.D).
- **Done when:** The PNG files are committed. No script in the repository opens the `.figcraft` archive.

#### B11 Copy check for C# screens, on one shared scanner
- **When:** M2 · **Size:** S · **Needs:** none for the scanner; B1 for the fixture scan · **Proof:** auto
- **Change:** One helper in the architecture test project reads C# string literals, not whole files. The caller passes a term list, a file scope, literal kinds to skip, and a baseline file. A baseline entry holds path, term, count and an optional reason. The check fails only when a count rises; a fall prints a message. This step's list covers hand-written `.cs` files under `software/` that use `IntoChat.Sdk.UI.Controls`, also through a project-level `<Using>` (the `ui` and `marketplace` packages). Exempt devtools and the telemetry probe. Skip arguments of neuron ids, attributes and exceptions. Terms: Orleans, grain, silo, Ring-0, PIN-Vault, neuron (as a word), pgvector, MRL, OpenMLS, SFrame, FastCDC, Iroh, QUIC, "UI v5", HardDenyList, OwnerTrusted, names matching `\bI[A-Z][a-z]\w+`, raw IPv4 addresses, Windows drive paths. Land the scanner with this list first. Then apply the list to every string in B1's fixtures. The fixture scan also fails on a command control without a key and a label, and counts primary buttons per screen against a baseline that may only fall. D4a runs D4's list, which reads attribute arguments, on this scanner with its own baseline; C-S6's check uses it too. Do not run that list here.
- **Files:** `tests/IntoChat.Architecture.Tests.Unit/` (scanner helper, facts file, baseline). Reuse the file enumeration in `ArchitectureSourceScanner.cs`. Keep `ui/test/architecture/ui_copy_and_error_hygiene_test.dart` for Dart.
- **Done when:** The check passes with its committed baseline. Adding "Orleans" to a screen string fails it. Removing a hit passes and prints the message. A scanner test registers a second two-term list with its own file set, skip rule, baseline and one reasoned entry, with no scanner change. A listed term in a fixture fails unless the baseline allows it; the cluster address in the Settings and Setup fixtures is such an entry, with its reason. A fixture with a command control that lacks a key or label fails, and so does one primary button more than the baseline.

#### B12 Write down the screen rules and how the apple-design rubric applies
- **When:** M2 · **Size:** S · **Needs:** Decisions 1.23 and 2.3 · **Proof:** auto
- **Change:** Two parts. **1 The apple-design section:** a short section in `design/DESIGN.md` and one line at the top of the skill file. Authority: `design/DESIGN.md` and the exported tokens win; the skill's seven rules are a review checklist; its 562-line reference file is background only. Type: nothing a person must read is under 12 px, with no exception because density is retired. Accent: one action accent for actions, selection and focus. `AccentToken` names are category colours for things a person labels, such as notebooks and tags, never for buttons, status or decoration. Status uses the four status tokens with an icon. Borders: controls keep firm visible borders; containers get one border per level; inside a panel, group by spacing, a hairline or a sunk surface. **2 One page of screen rules** in `design/DESIGN.md`, built only from existing controls (`DockPanel`, `SplitPane`, `HeaderBar`, `Drawer`, `EmptyState`, `SettingRow`). It states the ten rules of R15 and names the control to use for each. The rule against LAN addresses has one exception: the cluster's address in Settings and Setup, which F10 and F14 show so that a person can confirm it.
- **Files:** `design/DESIGN.md`; `.agents/skills/apple-design/SKILL.md`.
- **Done when:** Both files state the order of authority and the three rules (type, accent, borders) in under 30 lines in total. The page of screen rules is in `design/DESIGN.md`, holds all ten rules of R15 with the one exception, and names only controls that exist. `DocHygieneFacts` passes.

#### B13 Native "pick file" and "save file" from a C# screen
- **When:** M2 (can be built earlier if C-C2 needs attach) · **Size:** L · **Needs:** B5a, E2; A7 if the content store is a folder · **Proof:** Mac screen (plus a Linux desktop and a Windows machine)
- **Change:** Add one wire record `FileDialog`: kind (open or save), accepted extensions, several files or one, suggested save name, size limit, and for save a reference to kernel-held content. `Button`, `FileDropZone` (browse) and `ChatComposer` (attach) carry it as an optional property; no new node kind. The host opens the dialog on the machine where the person pressed, then sends the control's command with the result: picked, saved, cancelled, unavailable, or failed with a reason. Content moves, never a path: open uploads in chunks and returns name, size and a reference; save downloads and writes. Two kernel routes use the owner check (`BrainRouteGroups.Decide`), take the brain id from the session with no fallback to `owner`, check no caller address, and declare no tunnel scope. They enforce the size limit and a total cap set from the largest consumer (8 MB for C-C2, 1 MiB for G6 and G7). A reference works once, only for the brain and session that created it; unclaimed content expires after a short time. Dart reports "not available" separately from "cancelled"; today it turns both into an empty answer (`desktop_window_service.dart:322-326`, `:349-353`). Windows gives the same empty answer for a cancel and a failure, for example a selection too long for its buffer (`flutter_window.cpp:435-461`, `:503-507`): read `CommDlgExtendedError` and answer with an error. Windows uses a filter only when it gets both a name and a pattern such as `*.png;*.jpg` (`flutter_window.cpp:423`, `:473`), so the host builds both from the accepted extensions. Add both calls to the Linux runner with GTK's native chooser, with the same arguments and answers as Windows. On web the control is disabled with a hint. Do not use the workspace "request native file dialog" signal. Leave the ArtCraft and Files pickers alone. Not person-only; C-A3c makes the Assistant refuse these controls.
- **Files:** `sdk/IntoChat.Sdk.UI/Controls/{Inputs,Actions}.cs` and a screen-side helper; `ui/lib/wire/{nodes,parsers}/`; `ui/lib/runtime/host/control_view_host.dart`; `ui/lib/runtime/window/desktop_window_service.dart`; `ui/lib/runtime/transport/kernel_client.dart`; `software/intochat/ui/` (two routes, reviewed by E's lane); `ui/windows/runner/flutter_window.cpp`; `ui/linux/runner/my_application.cc`. Reuse `sdk/IntoChat.Sdk.Storage/StorageUploadSessions.cs` (256 KiB chunks, 10 minute life) if the UI host can; only a test constructs it today and it writes into an `IStorage`. Otherwise use a folder under A7's home.
- **Done when:** A round-trip test covers all three controls and every field. Widget tests cover picked (upload, command sent once), cancelled, unavailable and over the limit (no upload). Kernel tests: same bytes come back; refused are a second open, another session's reference, an oversize upload, a caller with no standing and a request without a brain; content expires under a fake clock. A sample-screen spec reads a picked file, and a client test saves the same bytes. By hand: pick and save on a Mac, on Linux and on Windows, recording which were done. E4a later proves that tunnel requests are refused.

**Limits of this workstream:**

- Optional, and first to cut: B9a and B10. B9 and B12 are not optional.
- Work that belongs to another step: Dock order and its uniqueness test (D1, D2); the Devices fixture (E7); the list of untrue claims and its run (D4, D4a; B11 supplies only the scanner); the caller check on the secret prompt (C-S1a, on E4b's check); the "New chat" header text (Chat M1); the "Worked" button (G3, in the slot B7 draws); the "Local network access is off" status and later changes to the usage text (E6).
- Not built: a `Layout.Page` helper, a custom flow-row render object, a theme switch in Command Center, a design contact sheet, density wiring, collapsing the Dart string helpers, a transparent title bar.

### C. Daily loop: Chat, Settings and the Assistant made true

A person picks a model, attaches a file, dictates, gets an answer, and approves or denies what tools do; the next conversation finds what was said. Settings shows only controls that do something. This workstream wires what exists and deletes what is fake. It builds no new product.

**Rules for this workstream:**

- No change to `framework/src`, no legacy config key, no Flutter feature screen, no change to wire types in `sdk/IntoChat.Sdk.Cloud` or `sdk/IntoChat.Sdk.Connectors`.
- Nothing was run when this was planned. Every step starts with a failing scenario that shows the defect.
- A signal does not reach another neuron. One app calls another through its typed contract.
- New fields on saved types are optional and take the next free serializer id. Ids of removed fields stay reserved and are never reused.
- **The person-only check is step E4b's**, called inside the handler that does the thing. "In person" means the caller holds the kernel's presence token. A process that only connects on the loopback address is an agent, and so are the Assistant and any MCP client. C builds no check of its own. A handler must not rely on the person-only attribute alone: its caller test also says yes to a kernel caller.
- **Controls that carry the person-only mark (final list, R6 and Decision 1.13):** open a pairing window or confirm a pairing; change or revoke a peer's scopes; consent to a bundle import, trust in its publisher included; answer the secret prompt; export an archive that includes vault secrets; choose where backups go; include keys and passwords in backups sent to another machine; delete a backup held on another machine; publish to a shelf; answer a question from a task (D6a); mark a reply "Worked" (G3); export a pack draft (G6); finish setup or change folder access (S9). Nothing else carries it. The controls of Calls, Browser and the meeting import, the cluster address, "Back up now", listing and checking backups, and the daily backup switch are ordinary actions. Restore has no control in the app; it is an offline command (A12b). The mark is a reserved key prefix (C-S1). It only keeps the Assistant's screen tool away and is never the check.
- The Assistant gets at most twelve tools per turn. Up to three are fixed: search, `screen_read`, `screen_act`. It never gets a "call any neuron" tool.
- Proofs inside one package live in its `Specs/`. Proofs that cross packages live in the integration host (C-A0a).
- **File order.**
  - `software/intochat/memory/Internal/BrainMemory.cs`: C-A4, C-A5, D9, A8, G2a, G3, G8.
  - `software/intochat/settings/Internal/SecureVaultWindowScreen.cs`: Setup M1 item 5, D2, C-S1, C-S1a, B8 part 2, Setup M2 item 3.
  - `software/intochat/assistant/Internal/ModelRegistry.cs`: C-A7a, F7, F6, F10, S3, S4.
  - `software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs`: C-A7a, D1a, C-A2, C-A3a, C-A3b, S2, S8.
  - `software/intochat/assistant/Internal/TurnPipeline.cs`: S4, ArtCraft M1, C-A0, G1 part A, C-A1, C-A2, G1 part B, C-A3b, C-C2, F12a, C-A3c, S2, C-A9, S8, G1 part C, G9. C-A0, C-A1, C-C2 and C-A9 edit the same lines; the later one builds on the earlier.
  - G's other edits to `TurnPipeline.cs`, `ChatScreen.cs` and `MemoryContextProvider.cs` come after C's M2 steps.
- C owns `ChatScreen.cs` and the Settings package. A, B, D, E, F, H, S and the app cards make their own edits there, on top of C's latest state.
- In M2 start the memory steps (C-A4, C-A5, C-A5a) first; they do not wait for approvals. C-A0 and C-A0a can be built while E4b is.
- If time is short, the M4 steps C-A6, C-A7b, C-A7c, C-A8 and C-A1a are cut as one group (Decision 1.23).
- C-A1 and C-S1a never land before E4b: without it a local process counts as the owner.
- A15 documents what C leaves behind: apps call each other by typed contract; the Assistant has three fixed tools and a screen list; two approval mechanisms remain (tool cards and the confirmation inbox).

#### C-C1 Manage AI Providers opens Settings on the AI pane
- **When:** M1 · **Size:** S · **Needs:** none · **Proof:** auto, Mac screen
- **Change:** The model picker's manage action is a command aimed at `app.settings`, which the chat screen treats as an unknown child. Replace it with a chat signal handled in the chat screen. The handler closes the popover and asks for the Settings window on pane `ai`. Reuse the open-settings intent the quota buttons use (`ChatScreen.cs:1544`), the window-open signal as `software/intochat/files/Internal/FilesScreen.cs:629` emits it, and the Flutter opener for `settings/<pane>` (`ui/lib/shell/intochat_app.dart:238`). Make no wire change and add no intent to the picker control.
- **Files:** `software/intochat/chat/Internal/ChatScreen.cs` (`:1491`, new handler beside `:639`)
- **Done when:** A chat spec dispatches the manage action, gets success and not a conflict, and observes a settings-open for pane `ai`. By hand: pressing Manage AI Providers opens Settings on AI & Providers.

#### C-C3 Dictation lands in the composer for review
- **When:** M1 · **Size:** S · **Needs:** none · **Proof:** auto, Mac screen
- **Change:** Flutter sends the transcript straight to the send signal. Add a chat signal that appends text to the composer draft and raises the draft revision, using the draft fields already used when a failed message is edited. Make the dictation code dispatch that signal. The transcription endpoint stays as it is. Nothing is posted until the person sends.
- **Files:** `software/intochat/chat/Internal/ChatScreen.cs` (signal beside `:97`, handler beside `:1650`); `ui/lib/runtime/media/call_media_controller.dart:475-480`
- **Done when:** A chat spec shows the dictated signal changes the composer value and posts no message. By hand: speak, stop, the text is in the box, nothing is sent until Enter.

#### C-C5 Thread delete asks first
- **When:** M1 · **Size:** S · **Needs:** B4 (draws the dialog over the window) · **Proof:** auto
- **Change:** The trailing delete action deletes a thread at once. Make the first press set a pending-delete id in the screen state and show the SDK's `ContentDialog` (`sdk/IntoChat.Sdk.UI/Controls/Overlays.cs:30`) with the thread's title and the buttons Delete and Cancel. Only Delete calls the history contract. Both buttons clear the pending id. C-A4 makes Delete also forget the thread's episodes.
- **Files:** `software/intochat/chat/Internal/ChatScreen.cs` (`:558-575`, `:1123`)
- **Done when:** A chat spec shows that the delete signal alone leaves the thread in history and shows the dialog; Delete removes it; Cancel keeps it.

#### C-S1 Settings: every pane reachable, every toggle real, one pane structure
- **When:** M1 · **Size:** M · **Needs:** Setup M1 item 5, D2 and D2a (file order), Decision 1.5 · **Proof:** auto
- **Change:**
  1. Show `ICompanionSettingsScreen` under Appearance. Delete its "Minimize to Tray" toggle.
  2. Show contributed rows only when they have a working control: Apps rows in the Vault pane, ArtCraft rows in the Files pane.
  3. Delete the render functions for apps, ArtCraft and notifications, and the 19 or so toggles that only change screen state. Keep `files.lease-downloads` and `voice.caramel2-mlx`. Appearance rows are B6's.
  4. Delete Reset Cache and Delete Account. Take Connections, People and Danger out of the sidebar and out of `NormalizePane`, and delete the pane code that nothing then reaches. Keep the Connections screen; C-S4 brings that pane back. Delete the three facts in `software/intochat/settings/Specs/TeamInviteFacts.cs` that open People (29, 82 and 125, the last as D2a left it); keep the HTTP client fact. Update `SettingsSteps.cs:25` and `settings.feature:21`.
  5. Rename labels to what remains ("Shortcuts & Alerts" loses "Alerts"). Fix the package description that says 14 sections. In the Settings package, call the vault "Vault" everywhere.
  6. Storage pane (section `files`): delete the pgAdmin row with its signal, handler and line 100 of `Stage09RelateGraphBackupAndStorageUxE2EFacts.cs`, and the SQLite import row if still present (D2a removes it). Rename headings to match. Storage status text comes from A6a.
  7. Write a package note on pane structure. A pane holds built-in content, rows contributed for its section, or a child screen. Define the person-only mark as a reserved key prefix. A secret typed into a row travels only in the action's value and never in screen state.
  8. Publish the list of Settings pages (id and title) in the Settings SDK. The sidebar reads it, and the Command Center lists the same pages in M2.
- **Files:** `software/intochat/settings/Internal/SettingsScreen.cs`; `software/intochat/settings/Internal/Panes/SettingsVaultAndAccessPanes.cs`, `SettingsWorkspaceAndSystemPanes.cs`, `CompanionSettingsScreen.cs`; `software/intochat/settings/Internal/SecureVaultWindowScreen.cs` (labels only); contract `sdk/IntoChat.Sdk.Settings/ISettingsContributor.cs`; a new page list beside it
- **Done when:** A settings spec shows that every id `NormalizePane` can return renders a distinct pane, that Connections, People and Danger are not among those ids, and that the published page list matches the sidebar. Appearance shows the mascot control, and changing it changes the companion contract. A test over the rendered tree finds no toggle that only changes screen state. No label names removed content, and no Storage row only prints a message. The package note exists. The commit message lists every deleted settings key, for D14 to compare.

#### C-S2 A text field that saves on Enter gets a visible Save
- **When:** M1 · **Size:** S · **Needs:** none · **Proof:** auto, Mac screen
- **Change:** The API key, endpoint address, assistant name and MCP address fields save only on Enter. Fix it once in the shared Flutter text box. When a field has a submit command and its text differs from the server value, show a Save control that dispatches the same command. Not on search boxes, and not on fields that send while typing (`LiveChange`). Follow the dirty-and-save behaviour of `ui/lib/controls/inputs/ic_inline_save.dart`. Use design tokens only. Remove "press Enter" from the placeholders.
- **Files:** `ui/lib/controls/inputs/ic_text_box.dart`; `ui/lib/runtime/host/control_view_host.dart:120-150`; `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs` (`:453`, `:606`, `:618`, `:1046`)
- **Done when:** A Flutter widget test shows that typing in a secret box shows Save, and tapping it dispatches the submit command with the value. By hand: paste a key, press Save, the provider row updates.

#### C-S5 Billing in one place; the Usage app and its meter removed
- **When:** M1 · **Size:** S · **Needs:** lands in one change with D2, Decision 1.5 · **Proof:** auto
- **Change:** Make this part of the one joint change with D2 and the Gallery, Spaces and Mesh Devices cards. D2 makes the edits to the app visibility list and the shared end-to-end tests. Delete the Usage app, the `ICompute` contract, its change signal, and the kernel's own route `/brains/{brainId}/compute` with its handler, response record and JSON context line. Point "Manage spend cap" at the billing portal action already in Settings. Remove "Raise cap" from the chat quota banner. Delete or move the tests that name the deleted types, and regenerate the API description in the same change. Do not touch the routes under a `/compute/` prefix in `sdk/IntoChat.Sdk.Cloud/Devices/DeviceWire.cs:43-46`. Use of the cluster, counted per device, is F13 and F14.
- **Files:** Delete `software/intochat/ui/Runtime/Shell/Usage/UsageApp.cs` and `UsageApp.spec.md`, `software/intochat/ui/Contracts/ICompute.cs`, `software/intochat/ui/Specs/UsageCloudBillingFacts.cs`. Edit `software/intochat/ui/UiHostPackage.cs` (`:11`, `:61-62`); `software/intochat/ui/Internal/Shell/Shared/WorkspaceProjectionEndpoints.cs:30-44`, `ShellUiModels.cs:25-38` (same folder); `software/intochat/ui/Internal/Shell/UiShellJsonContext.cs:36-37`; `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs:1630`; `software/intochat/chat/Internal/ChatScreen.cs:1553-1558`; `software/intochat/marketplace/Runtime/Workspace/Apps/AppVisibilityPolicy.cs:16` (by D2); `tests/IntoChat.Tests.Unit/ComputeQuotaPropagationFacts.cs` (`:15`, `:160`, `:185`, `:219-243`, `:275`); `openapi/openapi.json`
- **Done when:** The Release build and architecture tests show no reference to the compute contract or the Usage app. No button opens a window called "usage". The API description has no `/brains/{brainId}/compute` path. The plan panel in Settings still renders from the billing client.

#### C-S6 AI pane, onboarding and chat text cleanup
- **When:** M1 · **Size:** S · **Needs:** D4 (its list of untrue claims) · **Proof:** auto
- **Change:** Remove the Engine Backing control; Intelligence Mode already sets the same routing profile. Delete the Automatic Model Routing and Live Thinking switches with their signals and handlers: they write `ai.auto-route` and `ai.live-thinking`, which nothing reads. Keep the serializer ids of the three state fields (66, 0 and 12) reserved. Replace the private-range address in Settings placeholders and the error message with a neutral example. Make the onboarding text about local access depend on the operating system, and name no Windows drive letters. Remove or reword the statements on D4's list that sit in C's files and that no test proves, if still present (Setup M1 removes some first): five in `OnboardingViewBuilder.cs` (for example "100% private"), two in `ChatHistory.cs`, and the "Enable E2EE Rooms" row in `ChatSettingsContributor.cs`. That option (`ChatOptions.EnableE2eeRooms`) encrypts nothing: it only allows creating friend threads and shared rooms. The row and the error text say only that. Build no scanner and keep no second list; the scanner is B11's (M2).
- **Files:** `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs` (switches: `:98`, `:134`, `:518-526`, `:1315`, `:1363`), `OnboardingViewBuilder.cs` (`:60`, `:107`, `:169`, `:266`, `:312`), `OnboardingScreen.cs:434`; `software/intochat/chat/Internal/ChatSettingsContributor.cs:19`; `software/intochat/chat/Internal/ChatHistory.cs:109-135`
- **Done when:** A search for private-range address literals under `software/intochat/settings` returns nothing. A search for each string on D4's list finds none in the settings and chat packages, or the test that proves it is named; record the output. A settings spec shows no drive letters in onboarding on a host that is not Windows. The AI pane has one control that sets the routing profile. The Automatic Model Routing and Live Thinking switches are gone. In M2, D4a's scanner run agrees.

#### C-A7a Subscription models: routing fix and an honest picker
- **When:** M1 · **Size:** S · **Needs:** Decision 2.6 · **Proof:** auto
- **Change:**
  1. Give every command-line model card, the three Antigravity cards included, an id with its own prefix, and route by that prefix. Today the card ids are bare, and `claude-sonnet-4-6` is also the Anthropic key client's id. So `claude...`, `gpt...` and `gemini...` cards reach the key clients, and `codex-cli/...` goes to OpenRouter. Saved choices with an old id must still resolve.
  2. Do not show a model card that has no client: Claude Code and Codex until C-A7b and C-A7c land. Delete the Gemini cards and provider row.
  3. Remove the Tools ability from every command-line model card, and skip tool selection for a model without that ability.
  4. Label the one working bridge (Antigravity) "Text only, no attachments".
  5. Run that bridge in an empty working folder.
  6. Add one switch in `AssistantOptions` that turns command-line providers off. F18 sets it on the cluster, because those tools may run only on the signed-in person's own machine.
  7. Stop listing the two invented Ollama models when none is found.
- **Files:** `software/intochat/assistant/Internal/Providers/ProviderHttpClients.cs:419-439`, `AntigravityCliChatClient.cs`; `software/intochat/assistant/Internal/ModelRegistry.cs` (`:78-82`, `:437-439`, `:791-795`); `sdk/IntoChat.Sdk.AI/Models/KnownModels.cs` (`:69-77`, `:194-202`), `ProviderTable.cs:26-29`; `software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs:65-73`; `software/intochat/assistant/Contracts/AssistantOptions.cs`
- **Done when:** An assistant spec shows: no picker entry resolves to another provider's client; a model without the Tools ability gets no tools; with the switch off no command-line provider is listed; with no Ollama model found, none is listed; the bridge starts in an empty folder; its subtitle reads "Text only, no attachments".

#### C-A0 Prove and fix agent session reuse across turns
- **When:** M2 · **Size:** M · **Needs:** none · **Proof:** auto
- **Change:** The saved agent session is thrown away on every turn after the first, and pending approvals and discovered tools go with it. The cause: the history fingerprint is computed before the current prompt and stored before the run. First write the failing two-turn spec. Then store a fingerprint that describes the history as it stands after the turn, so the next turn's incoming fingerprint matches. Editing or regenerating an earlier message must still discard the session. The reply text that chat stores can differ from what the pipeline saw, so build the fingerprint from something both sides hold identically; the builder chooses what. The spec must fail loudly when a session is dropped.
- **Files:** `software/intochat/assistant/Internal/TurnPipeline.cs` (`:220-229`, `:477-570`, `LoadOrCreateSessionAsync`, `ComputeHistoryFingerprint`); `software/intochat/assistant/Internal/Sessions/OrleansChatHistoryProvider.cs`
- **Done when:** An assistant spec with `ScriptedChatClient` shows: the second turn restores the session the first saved; a tool found by search in turn 1 is on the belt in turn 2 with no new search; after an earlier message is edited, the session is not restored.

#### C-A0a An integration test host for the daily loop
- **When:** M1 (first used in M2) · **Size:** M · **Needs:** none · **Proof:** auto
- **Change:** Build one test fixture that starts a real kernel with chat, assistant, memory, ui and settings loaded, the real access filter and a scripted model. It offers four callers: the owner in person, who holds the presence token; a turn running on the owner's behalf; a kernel caller; and a local process on the loopback address without the token, which is what an MCP agent is. Until E4b lands, that fourth caller is treated as a person; the host only has to offer it. Reuse `tests/IntoChat.Tests.Integration/Security/EdgeKernelHarness.cs` and the scripted and recording chat clients in `tests/IntoChat.Tests.Support/Fakes/AI/`. The cross-package scenarios of C-A1, C-A1a, C-A2, C-A3b, C-A3c, C-A4, C-C2 and C-S1a live here.
- **Files:** new files under `tests/IntoChat.Tests.Integration/`
- **Done when:** One scenario sends a chat message as the owner in person and reads the scripted reply, with no fake in place of the access filter. A second issues one request as each of the four callers and records the caller the conversation sees.

#### C-A1 Close the tool approval loop, for the owner in person only
- **When:** M2 · **Size:** L · **Needs:** C-A0, C-A0a, E4b, A6 (restart line) · **Proof:** auto, Mac screen
- **Change:**
  1. An approval request becomes an approval card in the conversation with "Allow once" and "Deny" only.
  2. First record in the host which caller chat and the conversation see for five cases: a press in the app, the screen act tool, a kernel caller, an MCP agent, a direct contract call by a turn. Then check twice with E4b's check: in the chat screen's approve and deny handlers, and in the conversation's `AnswerCardAsync`. Mark the chat screen as an owner surface, as Settings is, so a press keeps its mark on the way. Move the check if the recording differs.
  3. One answered card dispatches one continuation turn on the same session, with the answer as an approval response in one optional field on the turn request.
  4. A card becomes Expired, with no buttons, on a new user message, an edit or regenerate, or when the session no longer holds the request. Show several requests one at a time. Approve a request for a tool that needs no approval inside the pipeline and never show it.
  5. Delete the unused approval gate, its policy grain, interfaces, registration and specs. Keep the confirmation inbox as a separate mechanism.
  6. Prove in the host that an approved `settings_update` really saves. `UserSettings.RequestOrApplyPatch` parks a change whose caller is not a person; if this one is parked, make it apply.
- **Files:** `sdk/IntoChat.Sdk.AI/Agents/AiAgentContracts.cs:137-148`; `software/intochat/assistant/Internal/TurnPipeline.cs` (`:236-266`, `:295-312`); `software/intochat/chat/Internal/Conversation.cs`, `Conversation.CardsAndEdits.cs`, `ChatScreen.cs` (`:121-123`, `:639-643`, `:1422-1436`); `software/intochat/settings/Internal/Preferences/UserSettings.cs:39-62`. Delete `software/intochat/assistant/Internal/Tools/ToolExecutionGate.cs`, `ToolApprovalPolicy.cs`; `sdk/IntoChat.Sdk.Tools/IToolExecutionGate.cs`, `sdk/IntoChat.Sdk.Tools/Agents/IToolApprovalPolicy.cs`; the registrations in `software/intochat/assistant/AssistantSoftware.cs` (`:57`, `:216-219`) and the names in `software/intochat/assistant/package.manifest.json`; `software/intochat/assistant/Specs/ToolSafetyGate.feature` with its generated file, `Specs/Steps/ToolSafetySteps.cs`, and the helper at `Specs/AssistantWorld.cs:115-116`
- **Done when:** In the host: `settings_update` stops with a card; the owner's approve runs the tool and the reply completes; deny yields a reply that says it was declined. An approve is refused from the screen act tool, a kernel caller, a direct contract call by a turn, and a local process without the token (on the screen and on the contract). A new message, an edit and a kernel restart each expire the card, and the tool does not run. A tool that needs no approval never shows a card. Answering twice dispatches one continuation. By hand: "switch to dark mode" shows the card and Allow once saves it.

#### C-A2 The approval flag is honoured
- **When:** M2 · **Size:** S · **Needs:** C-A0a, C-A1 · **Proof:** auto
- **Change:** No code reads the approval flag on contributed tools. Wrap a contributed tool in the approval wrapper when its descriptor's flag is true (`sdk/IntoChat.Sdk.Tools/ISoftwareToolContributor.cs:8`). When a turn has no reply sink (a background task step or an agent ask), leave every approval-needing tool off the belt, so it cannot wait for nobody. A tool added later that runs shell commands must set the flag. No delete or overwrite tool is on the Assistant's belt before this step. ArtCraft M1 takes `artcraft_save`, `gridcraft_calculate_and_save_xlsx` and `gridcraft_open_and_recalculate_xlsx` off it; `artcraft_document_save` returns after this step. Prove the flag with a fake delete tool that exists only in the test host. The first real delete tool that ships repeats the proof. S1's conformance test checks that every tool in the approval categories sets the flag.
- **Files:** `software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs:207-285`; `software/intochat/assistant/Internal/TurnPipeline.cs:153-172`; the fake tool in C-A0a's test host
- **Done when:** In the host: the fake flagged delete tool surfaces an approval request and runs only after Allow once, and a turn with no sink never receives an approval-wrapped tool.

#### C-A3a Tool belt rules: search is always there
- **When:** M2 · **Size:** S · **Needs:** C-A0, C-A7a · **Proof:** auto
- **Change:** Attach the search tool on every owner-trusted turn that has at least one meaningful word, for a model with the Tools ability. Remove the rule that attaches it only after another tool matched. The limit stays at twelve: matched tools take only the slots the fixed tools leave. A greeting still gets no tools, because the existing stop-word filter in `software/intochat/assistant/Internal/Capabilities/CapabilityIndex.cs:21-26` drops it. Delete the two raw neuron tool functions, which only a spec builds, and the spec lines that build them. Ranking and example phrases are S2's; change neither here.
- **Files:** `software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs:141-205`; `software/intochat/assistant/Internal/Tools/DigitalBrainToolFunctions.cs:49-96`; `software/intochat/assistant/Specs/V110ToolSchemaAndRoutingFacts.cs:31-32`
- **Done when:** An assistant spec shows: "hello" gets no tools; a prompt that matches nothing gets the search tool; no turn gets more than twelve; a turn that is not owner-trusted gets none; a model without the Tools ability gets none.

#### C-A3b Screen read
- **When:** M2 · **Size:** M · **Needs:** C-A3a, C-A0a, B7, D1a, Decision 1.11 · **Proof:** auto
- **Change:** Add one tool, `screen_read`. With no app it lists the open screens. With an app it returns the title, the view generation and a capped list of controls (key, kind, label, value). It never returns the whole view or the value of a secret field. Shortcut and device names come back as words, through B7's function for neutral tokens. It reads only apps on the screen tool list, and only open screens. `IScreenDirectory.Read` opens a closed app by itself, so call `List` first, keep entries with `OpenInWorkspace`, and refuse the rest before `Read`. A Hidden screen resolves as not loaded (D1a). The list is an option in `AssistantOptions`, default `settings` and `calculator`. Pass the registered contract dispatcher into the pipeline, and make the dispatcher restrict the surface to the ambient caller before it calls. The tool is offered on the same turns as search.
- **Files:** a new tool file under `software/intochat/assistant/Internal/Tools/`; `software/intochat/assistant/Internal/TurnPipeline.cs`; `software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs:275-281`; `software/intochat/assistant/Contracts/AssistantOptions.cs`; `os/IntoChat.OS/Custody/Host/Http/Surface/NeuronSurfaceContractDispatcher.cs` (restriction in `NeuronSurface.cs:74-89`); `software/intochat/ui/Contracts/IScreenDirectory.cs` (reuse)
- **Done when:** In the host, with the real filter: reading Settings returns controls with keys and labels; a key field's value is absent; an app off the list is refused; an app that is not open says so and stays closed; output stays under the cap for the largest listed screen; a caller who may not call the screen directory is refused by the dispatcher. A test fails when a control on a listed screen has no key or no real label.

#### C-A3c Screen act, with approval and the person-only rule
- **When:** M2 · **Size:** M · **Needs:** C-A1, C-A2, C-A3b, C-S1, B13 (file dialog line), Decision 1.11 · **Proof:** auto, Mac screen
- **Change:** Add one tool, `screen_act`: app, control key, optional value, view generation. Every call needs approval. The card names the app, the control's label and the value. Before it dispatches anything, the tool refuses:
  1. an app not on the screen tool list;
  2. an app on a fixed never list that no option can widen: chat, the confirmation inbox, the secret prompt, Devices, the marketplace and its import screens, onboarding;
  3. on any screen: an approval card, a secret field, a control that carries B13's file dialog record, and a control with the person-only mark;
  4. a control that only carries an intent, because such a press does nothing. The answer points to `window_open`.

  These refusals are not the person-only check; each handler makes that with E4b. Unmarked backup actions are treated like any other control. `Act` also opens a closed app, so make C-A3b's open-screen check first. `settings` and `calculator` are on the list from the start. Another app joins when its card sets it Ready after its M2 rebuild. A Hidden app and the Command Center never join.
- **Files:** the tool file from C-A3b; `software/intochat/assistant/Contracts/AssistantOptions.cs`; reuse `Act` in `software/intochat/ui/Internal/Shell/Screens/ScreenDirectory.cs:120-160`
- **Done when:** In the host: acting on a Settings control shows a card, and after Allow once the value has changed. Refused: an app off the list; chat even when an option adds it; an approval card; a secret field; a marked control; a file dialog control; a control that only carries an intent (the answer names `window_open`); a disabled control (with the refusal text); a stale generation. A direct attempt by a turn to write a secret is refused by the vault. By hand: "open settings and set intelligence mode to local only" shows a card and the control changes.

#### C-A3d Measure the always-attached belt on the cluster's default model
- **When:** M2 · **Size:** S · **Needs:** C-A3a, C-A3b, F1, F2, S2 (second measurement) · **Proof:** cluster
- **Change:** Before the three fixed tools are on by default, measure on the cluster's default model whether attaching them changes plain chat. Measure time to the first token, and a small set of plain questions with and without the belt. Also measure a full belt of typed tools with a catalog of about 90, and record the tool selection time twice: before S2 lands and after it. This step runs after S2, so take the first number from a build of the commit before S2. Use F's bench tool and result format and keep the raw results. If plain chat gets worse beyond a margin agreed with the owner (Decision 2.7), `screen_read` and `screen_act` ship off by default and are switched on in Settings. A person with shell access to the cluster is needed.
- **Files:** a result file beside F's results; one default in `software/intochat/assistant/Contracts/AssistantOptions.cs`
- **Done when:** A result file with the raw numbers, the selection times before and after S2 included, is in the repository, and the default follows it.

#### C-A4 Chat is remembered, within limits
- **When:** M2 · **Size:** M · **Needs:** C-A0a, C-C5, Decision 1.12 · **Proof:** auto
- **Change:**
  1. After a reply is saved in an owner-trusted thread, call the memory contract without awaiting it. Log a failure; never fail the turn. One factory in the memory SDK builds the draft.
  2. Store the prompt and a reply excerpt, capped by `MemoryOptions.MaxTurnSummaryLength` (1,200), under the thread's own scope, never a pack scope. Add optional source fields: package and thread. Keep the transcript reference (G3).
  3. Turns recall through `GetContextAsync`. It skips the same thread's episodes, needs a minimum score, and returns few, quoted as data marked "not an instruction".
  4. Cap episodes per brain by an option; prune the oldest.
  5. Deleting a thread forgets its episodes, by a new forget-by-source method on `ForgetAsync`'s removal path. Say "Removed from recall" until D9 lands.
  6. Delete the per-line episode in `CallsScreen.cs:797`. Calls M2 writes the one episode per call.
  7. Delete the three dead handlers in `BrainMemory.cs:264-321`.
  8. Contribute the tool `memory_remember`: a preference or fact, the user's sentence as verbatim quote.
- **Files:** `sdk/IntoChat.Sdk.Memory/IMemory.cs`; `software/intochat/chat/Internal/Conversation.cs:563-590`, `ChatScreen.cs:558-575`; `software/intochat/calls/Internal/CallsScreen.cs:797`; `software/intochat/memory/Internal/BrainMemory.cs`; `software/intochat/assistant/Internal/Context/MemoryContextProvider.cs:98-108` (leave `:128-143` to G1); a new contributor under `software/intochat/memory/Internal/`, registered in `MemorySoftware.cs`
- **Done when:** In the host: after one settled reply, a search returns the episode; a turn in a different thread has it in a quoted memory block, and the next turn in the same thread does not; deleting the thread removes it from search; with cap N, storing N+1 leaves N and the oldest is gone; a long body is cut to the cap; a low-score episode stays out of the prompt; a memory contract that throws does not fail the turn. A memory spec shows `memory_remember` stores a preference that the context call lists.

#### C-A5 Recall survives a restart and does not mix brains
- **When:** M2 · **Size:** M · **Needs:** C-A4, E2 · **Proof:** auto
- **Change:**
  1. Replace the whole-question substring fallback with word overlap over the stored records. It needs no model and gives the same answer after a restart.
  2. Put the brain id from E2 into every index scope key, in place of the literal `owner`. Move no stored rows: on a home with its own Postgres, old rows stay unmatched until A8 refills the index.
  3. Store with each vector the id of what made it, and never compare vectors from different makers. A zero vector from a provider with no model counts as "no model", and the fallback is used.
  4. Replace the process-random string hash with a fixed hash, or remove it if word overlap alone passes the tests.
  5. Give A8 what it needs: a clear "no model" answer from the embedder, and a way to ask whether a record has a vector from the current maker.

  Do not rebuild the index or the link graph here; that is A8.
- **Files:** `software/intochat/memory/Internal/BrainMemory.cs`, `PgVectorHybridStore.cs`; `software/intochat/memory/MemorySoftware.cs`
- **Done when:** A memory spec shows: remember a record, deactivate the grain, recreate the in-memory stores, and a one-word search of the body still finds it; with two brains in one process, neither returns nor is crowded out by the other's records; with no model, a normal question that shares words finds the record; after the maker changes, old and new vectors are not compared and the record is still found.

#### C-A5a The default embedding model is found, fetched on first use, and not required
- **When:** M2 · **Size:** M · **Needs:** C-A5, A7, Decision 2.6 · **Proof:** auto, Mac screen
- **Change:** The default is the model the repository already declares (two files, about 311 MB and 17 MB).
  1. First write a spec that records whether the provider finds a downloaded model. Today it looks in `<home>/models/perception` while the downloader writes to `<home>/models/cache/<model id>`.
  2. Make both use one folder under the home A7 resolves.
  3. Let the provider pick up a model that arrives while the kernel runs.
  4. The first request for an embedding starts one transfer when the model is absent. Word overlap answers until it arrives.
  5. Add one row in Settings, AI & Providers: installed, not installed or downloading, with one control that restarts a failed transfer.
  6. Expose one readable fact, "semantic recall is on", for tool selection, memory, F and G. When it is off, the row says so.
- **Files:** `software/intochat/perception/Internal/ArcticEmbedOnnxProvider.cs`, `OnnxCpuSessionFactory.cs`; `software/intochat/assistant/Internal/Provisioning/ResumableCasDownloader.cs`, `ModelTransfer.cs` (reuse); `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs`
- **Done when:** A spec with a test encoder shows: after a transfer the provider reports a real model with no restart; with no model file, memory search and tool scoring use word overlap and the row reads "not installed" or "downloading"; a second request during a transfer starts no other; with the model, a question that shares meaning but no words finds the record. By hand on a packaged Mac build with no model: send a first message, and the row reads "downloading", later "installed".

#### C-A9 A chat longer than the model can read is trimmed, or the person is told
- **When:** M2 · **Size:** M · **Needs:** C-A0, F6, C-A1 (approval line) · **Proof:** auto
- **Change:** Start with a failing spec: a small context size and a longer thread.
  1. Get the context size by model id, from the model the client factory returned (F6 supplies it). With no value, use 32,768.
  2. Estimate from character counts: instructions, tool descriptions, memory block, history, prompt and attachments, plus a reserve for the reply. Ratio and reserve are options of the assistant package. Add no tokenizer.
  3. Over the size, drop the oldest exchanges first, each whole: user message with reply, tool call with result. Never drop the current prompt, or a pending approval request with its call. Cover both the first-turn replay and the restored session. The stored thread is unchanged. The reply notes that earlier messages were left out for this model.
  4. If the prompt with its attachments does not fit alone, send nothing. Reply that the message is too long and name the model.
  5. Build C-A0's fingerprint from the thread, not from what was sent. The 40-message limit stays as a second bound.
  6. Cap the requested output tokens (8,192 today) at the maximum F6 reports for the model.
- **Files:** `software/intochat/assistant/Internal/TurnPipeline.cs` (`:51`, `:149`, `:234-265`); `software/intochat/assistant/Internal/Sessions/OrleansChatHistoryProvider.cs`; `software/intochat/assistant/Contracts/AssistantOptions.cs`; a spec in `software/intochat/assistant/Specs/`
- **Done when:** An assistant spec shows: the request fits the size, holds the prompt and the newest exchanges, and splits none; the reply has the note and the thread is unchanged; the next turn restores the trimmed turn's session; an oversized prompt reaches no provider and the reply names the model; a pending approval and its call are sent; a thread that fits is sent whole with no note; the requested output tokens never exceed the model's reported maximum.

#### C-S3 A saved key is tested before it says Connected
- **When:** M2 · **Size:** M · **Needs:** C-S2 · **Proof:** auto
- **Change:** Saving a key shows Connected with no call, and the Test button ignores the provider. Build a small table: provider, one cheap request that fails on a bad key, a short timeout. "List models" is not such a request everywhere; one provider's model list is public. Filling the table is the first task. List every provider that has a key slot but no registered client (xAI today), and do not show it as connectable. `SaveProviderKey` ignores the vault's answer; a refused write must read as a failure. Build the test as one call, so the key sheet's Save can use it. After a save, run the probe and show "Testing" for at most the timeout. Show Connected only on success. Otherwise, also when offline, show "Saved, not verified" with the provider's error. Show Test for every provider.
- **Files:** `software/intochat/assistant/Internal/ModelRegistry.cs:326-360` (`ProbeAsync`); `software/intochat/assistant/AssistantSoftware.cs:117-171` (clients, reuse); `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs` (`:430-454`, `:1027-1047`, `:1368-1440`)
- **Done when:** An assistant spec with a stub HTTP handler shows for each provider: a refusal yields "failed" and names the provider, success yields "ok", no answer in time yields "not verified". A settings spec shows that a key that fails the probe does not render the Connected badge.

#### C-S4 Connections: real status, Probe and Disconnect bound, Connect hidden
- **When:** M2 · **Size:** M · **Needs:** C-S1 (for the sidebar entry only) · **Proof:** auto
- **Change:** First write a spec that the offers list returns rows. The pane resolves its contract by the neuron type `connections.requests`, while the contract's type is `integrations.accounts`, and it swallows the error. Resolve by the contract's default type and `IConnectionRequests.Key(brain)`. Fill the list from `ListConnections` and `ListOffers`: real status, account, last probe. Probe and Disconnect call `IConnection` on the listed neuron. Hide Connect in this iteration. Remove "Sync now" (`IConnection` has no sync method), the toggles that only change screen state (`artcraft`, `oauth`, `loopback`), and the "Add Remote MCP Server" panel unless it is bound. Put the Connections pane back in the sidebar, in `NormalizePane` and in the page list. A nearly empty pane is an honest result.
- **Files:** `software/intochat/settings/Internal/Panes/ConnectionsScreen.cs:85-241`; `software/intochat/settings/Internal/SettingsScreen.cs` and the page list from C-S1; `sdk/IntoChat.Sdk.Connectors/Connections/IConnectionRequests.cs`, `IConnection.cs` (use only, no change)
- **Done when:** A settings spec with a fake connection shows that Probe and Disconnect reach the contract and the row shows the returned status. No handler in the file only sets a status line. No Connect button is rendered. The offers list is not empty. The sidebar opens the Connections pane.

#### C-S1a The secret prompt answers only to the person
- **When:** M2 · **Size:** S · **Needs:** E4b, C-A0a, C-S1, Setup M1 item 5 · **Proof:** auto
- **Change:**
  1. The two handlers that take and save the typed value call E4b's check before they read it. A caller that fails gets a refusal, any staged value is cleared, and no vault call is made.
  2. The refusal says that only the person at this machine can save a secret. Today's text names a PIN vault and the Assistant.
  3. Setup M1 item 5 makes a missing vault an error in the save handler. Add only the test: with the vault port absent or the screen not attached, the prompt reads as a failure.
  4. Do not change the handlers that open or prepare the prompt or set the secret's name; none carries a secret, and Settings uses one for a rotation.

  The prompt's frame and Cancel are B8's, which lands after this.
- **Files:** `software/intochat/settings/Internal/SecureVaultWindowScreen.cs:140-222`; `software/intochat/settings/Specs/SettingsSteps.cs:199-204` and `OnboardingScreenFacts.cs:331`, which must now act as the person; one scenario in the integration host
- **Done when:** In the host: a save by the owner in person stores the secret and shows its masked tail. A stage or a save is refused from a turn on the owner's behalf, a kernel caller, and a local process without the token; after each refusal the vault holds no new value and the screen no staged value. A settings spec shows that with no vault port the prompt does not read "Saved".

#### C-C2 Attach: the composer uses the pick-file control and chat keeps the content
- **When:** M2 · **Size:** M · **Needs:** B13, C-A0a · **Proof:** auto, Mac screen
- **Change:** Build no picker, plugin or lease.
  1. Chat M1 hides attach. Put `OnAttach` back on the composer with B13's file dialog record: open, several files, limits 8 MB for images and PDF and 32 KB for inline text.
  2. On a picked result, open each reference once and put the bytes in the content store the conversation uses for transcripts. Show a chip with name and size. On cancelled, do nothing. On unavailable or failed, show a note with the reason. Refuse an attach signal with no value or with a bare disk path.
  3. Add one optional field for stored references to each of `ChatMessageDto`, `PostMessageCommand` and `AgentTurnRequested`. Keep the path fields so old messages load. The pipeline reads attachments from the store, so a retry reads the same bytes.
  4. For disk paths that still arrive, ask the lease broker (`AuthorizePathAsync`) about each before reading. A refused path becomes a visible note in the turn.
- **Files:** `software/intochat/chat/Internal/ChatScreen.cs` (`:97-98`, `:341-346`, `:1503`, `:1637-1647`), `Conversation.cs` (`:267`, `:309`, `:566-578`); `software/intochat/chat/Contracts/ChatTypes.cs` (`:69`, `:127`); `sdk/IntoChat.Sdk.AI/Agents/AiAgentContracts.cs:137-148`; `software/intochat/assistant/Internal/TurnPipeline.cs` (`:237`, `:257-262`, `:654-715`)
- **Done when:** A chat spec covers picked, cancelled, unavailable, failed, no value and bare path, and "Ready to attach files" never appears. In the host: an attached text file reaches the scripted model, and again on retry; with the access scope set to selected folders, a path outside the roots is not read and the reply says so; `screen_act` cannot attach. By hand on macOS: the plus button opens the dialog, the chip appears, and the model answers about the content.

#### C-C4 The timeline follows new messages
- **When:** M2 · **Size:** S · **Needs:** none · **Proof:** auto, Mac screen
- **Change:** Add a "stick to the end" flag to the SDK's `ScrollViewer` record and set it on the chat timeline. Flutter keeps the view at the end while content grows, unless the person has scrolled up. The Flutter control becomes stateful with a scroll controller. Put the thread id in the timeline's key, so switching threads resets the pin. Other screens can opt in. A client that receives the old shape with no flag behaves as today.
- **Files:** `sdk/IntoChat.Sdk.UI/Controls/Layout.cs:197`; `ui/lib/wire/nodes/layout_nodes.dart`; `ui/lib/wire/parsers/layout_node_parser.dart`; `ui/lib/controls/layout/ic_scroll_viewer.dart`; `ui/lib/runtime/host/layout_view_host.dart:78`; `software/intochat/chat/Internal/ChatScreen.cs:1041`
- **Done when:** `dart run tool/generate_wire.dart --verify` reports no drift. A Flutter widget test shows the view at the end after content is appended, unmoved when the person has scrolled up, and reset after the key changes. By hand: a streaming reply stays in view.

#### C-A6 Background tasks: pause, cancel and resume are real
- **When:** M4 · **Size:** M · **Needs:** C-A1, A6 (real restart) · **Proof:** auto
- **Change:** Make the run grain the single source. Steer calls the run grain and mirrors the result to the index. The worker reads the run grain before each step and stops on Paused or Cancelled; its checkpoint never overwrites a steering phase. Cancel also cancels the step in flight, through one cancellation source per run held by the queue. Resume puts the run back on the queue from the first step not completed; finished steps return their stored answers. Store the request that started the run (model, tool sources, specialist) as added fields in the run grain's state. The queue tracks live run ids, so a run is queued once however often the index is read. After a restart, a run marked Running with no live worker is queued again the first time the index is read. Add no watchdog reminder.
- **Files:** `software/intochat/assistant/Internal/Work/Orchestrator.cs:86-124`, `OrchestrationExecutionWorker.cs:13-95`, `OrchestrationRun.cs:52-105`
- **Done when:** An assistant spec with a slow scripted model shows: pause after step 1 of 3 leaves step 2 not started and the phase Paused; resume finishes steps 2 and 3 without rerunning step 1; cancel ends Cancelled, stops the step in flight and sends no Completed notice; a new worker picks up a Running run when the index is read, with its stored model and tool sources; reading the index twice queues it once.

#### C-A7b A bridge for Claude Code
- **When:** M4 · **Size:** M · **Needs:** C-A7a, Decision 2.6 (including a check of the vendor's terms) · **Proof:** auto, credentials
- **Change:** Turn the existing command-line client into one bridge class driven by a small profile per vendor: program name, arguments, a parser for its output lines, and a sign-in probe. Add the profile for Claude Code. It must switch off the tool's own file and shell tools, its user settings and its MCP servers, and start it in an empty folder; otherwise "text only" is not true. First check the flags against the installed version. The current parser reads top-level keys only, so this tool's typed messages need their own. Discovery also looks in the usual install folders, because a Mac app started from the Finder does not inherit the shell's search path.
- **Files:** `software/intochat/assistant/Internal/Providers/AntigravityCliChatClient.cs`, `AntigravityCliDiscovery.cs`, `ProviderHttpClients.cs`; `sdk/IntoChat.Sdk.AI/Models/KnownModels.cs`
- **Done when:** An assistant spec with a fake program on the search path shows: text and reasoning stream from a recorded output file; the arguments include the ones that disable tools, settings and MCP servers; the working folder is empty; with the program missing, the provider reads "not installed" and its models cannot be picked. By hand, on a Mac where the tool is signed in, a chat turn answers through the subscription.

#### C-A7c A bridge for Codex
- **When:** M4 · **Size:** M · **Needs:** C-A7b, Decision 2.6 (including a check of the vendor's terms) · **Proof:** auto, credentials
- **Change:** Add a Codex profile to the bridge class from C-A7b, under the same rules: the tool's own tools, user settings and MCP servers off, an empty working folder, text only. Nobody has checked its arguments or output format. The first task is to read them from the installed tool and record an output file for the spec. Show the Codex model cards in the picker only when this client exists.
- **Files:** a profile beside the one from C-A7b in `software/intochat/assistant/Internal/Providers/`; `sdk/IntoChat.Sdk.AI/Models/KnownModels.cs`
- **Done when:** The same spec lines and the same hand check as C-A7b pass for this profile.

#### C-A8 Skills as specialists: the Assistant's side only
- **When:** M4 · **Size:** S · **Needs:** S2; G7 to be useful · **Proof:** auto
- **Change:** G7 owns the one import pipeline and stores what it imports as memory text. This step adds two calls to it: when a pack that holds an instruction skill reaches `installed`, upsert it as a specialist in the agent directory (`UpsertAsync`); when the pack is removed or its publisher revoked, delete it (`DeleteAsync`). Build no second import and no tool that reads a `SKILL.md`. Prove that a specialist stored with instructions is listed by the list tool, found by the search tool, and that delegating to it runs a turn whose system instructions contain the specialist's. The search tool cannot find one today, because it scores only its own tool catalog. Read specialists from the agent directory and score them with the static scoring that S2 keeps. Fix whatever else the proof shows broken.
- **Files:** `software/intochat/assistant/Internal/Agents/AgentDirectory.cs`; `software/intochat/assistant/Internal/Tools/DigitalBrainToolFunctions.cs` (`:447`, `:464`, `:488`); `software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs:317-340`; `software/intochat/assistant/Internal/Capabilities/CapabilityIndex.cs` (reuse the static scoring); G7's importer class in `software/intochat/marketplace/Runtime/Workspace/Marketplace/`; a spec in `software/intochat/assistant/Specs/`
- **Done when:** An assistant spec shows: after an upsert, the list tool returns the handle and description and search finds it; the model call of a delegated turn carries the instructions as system instructions; after a delete the handle is gone.

#### C-A1a "Allow for this chat" (optional)
- **When:** M4 · **Size:** M · **Needs:** C-A3c; only if the owner picks it under Decision 1.11 · **Proof:** auto
- **Change:** Add a third button to the approval card of `screen_act`: allow this app for the rest of this chat. The agent framework's standing rules match a whole tool or exact arguments only, so add a rule of our own, keyed on the tool and the app argument and stored in the session. Never offer it for Settings, and never apply it to a control under the person-only rule. Granting it is itself an approval answer and passes the same E4b check as C-A1.
- **Files:** `software/intochat/assistant/Internal/TurnPipeline.cs`; `software/intochat/chat/Internal/ChatScreen.cs:1422-1436`; `software/intochat/chat/Internal/Conversation.CardsAndEdits.cs`
- **Done when:** In the host: after the grant on the calculator, a second act there in the same chat runs with no card; an act on Settings still shows a card; a new chat shows a card again; an edit that discards the session removes the grant.

#### C-V1 Daily-loop acceptance pass
- **When:** M4 (first pass at M1, second at M2) · **Size:** S · **Needs:** the steps of the milestone being accepted; A6 (restart lines); A16a (first build) · **Proof:** Mac screen
- **Change:** Write one checklist, run by a person on a packaged macOS build. Windows and Linux are not covered. Each line names its spec and milestone. Lines: first launch and onboarding; add a key and see it tested; pick a model; send; attach; dictate; approve a tool; deny a tool; delete a thread; restart the app; history and memory still there; start and pause a background task. Pass 1 at M1: onboarding, pick a model, send, dictate, delete a thread, history after a restart. Pass 2 at M2: key test, attach, approve, deny, memory after a restart. Pass 3 at M4: the background task line and the whole list again; strike that line if C-A6 is cut. Pass 1 also quits and reopens the app: chats, the picked model and the confirmed cluster are still there, and the next turn asks for no new confirmation. A failure becomes an issue, not a quiet fix.
- **Files:** one checklist under `docs/guides/`; no code
- **Done when:** At each pass, every line that belongs to it holds a pass or an issue link.

**Done elsewhere, or not built:**

- **C-A3** means C-A3a to C-A3d. **C-A7** means C-A7a, C-A7b and C-A7c.
- **Memory screen and the list of memories:** the Memory card (D9 is its M2 items 1 to 3). **Filling the index again after a restart:** A8.
- **Native file picker:** B13. **Skill import:** G7; a skill is instruction text only.
- **One episode per call:** Calls M2. **A cap on what tools return:** S1.
- **Not built:** tools for subscription models, a Gemini bridge, C# script skills, a restore screen.

### D. Honest apps

Goal: every package is in exactly one declared state (R8): **Ready** (bound to its real backend), **Preview** (does something real, is marked, makes no false claim), **Hidden** (unlisted, and every way of opening it is refused) or **Deleted**. No listed screen says anything untrue, and a check keeps it so. This workstream builds the shared mechanism, applies the states, deletes dead files and sweeps false claims. Each app's own rebuild is in that app's card. Eight packages were not assessed and keep today's state: `intochat/perception`, `livekit/livekit`, `searxng/searxng`, `flutter/flutter`, `microsoft/aspire`, `microsoft/orleans`, `relatedb/relate`, `artcraft/docker`. D3 still checks their manifests.

**Rules for this workstream:**

- App states follow the app cards (Decision 1.3). A state is one attribute value, so changing one later is a one-line edit.
- There is one mechanism: `Stage` on `[Screen]`, which sets the existing `Headless` flag. A package without a screen is on or off by its `Enabled` key. No stage on `SoftwareDescriptor`, no `ShowHiddenApps` switch, no "Preview" suffix in a title.
- D5 to D13 are not separate work. Each is done inside its app card's M1 or M2 list. The table after D4a says which.
- Order: D1, D1a, D2, D2a, D3, D3a, D3b, D4, D14. D4a follows in M2.
- A step that changes a screen with a B1 view fixture (for example Calculator or Notes) updates the fixture and its golden in the same change.
- A bound screen keeps no backend rows in screen state and ignores rows stored by the old screen. It reloads on first window attach, after its own actions and on a Refresh command. The attach hook `OnViewObserverSubscribedAsync` runs only for the first observer. The open screen also updates live through a grain observer, as Chat does (`ChatScreen.cs:195-206, 747-793`): renew it on a timer, join bursts into one update, and keep Refresh as the fallback.
- A test or spec that passes by finding demo text is rewritten or deleted in the change that removes the text. Do not lose a test that also covers a real backend.
- Edit order in shared files:
  - `software/intochat/memory/Internal/BrainMemory.cs`: C-A4, C-A5, D9, A8, G2a, G3, G8.
  - `software/intochat/settings/Internal/SecureVaultWindowScreen.cs`: Setup M1 item 5, D2, C-S1, C-S1a, B8 part 2, Setup M2 item 3.
  - `software/intochat/marketplace/Internal/MarketplaceScreen.cs`: Marketplace M1, D11, then G1 part B and G4a; G owns it from G6.
  - `software/intochat/marketplace/Internal/MarketplaceStoreCatalog.cs`: in M1 only the Marketplace lane edits it. D11 deletes it.
  - `sdk/IntoChat.Sdk.Storage/FileAssociationCatalog.cs` and `software/intochat/chat/Internal/ChatScreen.cs`: in the D steps, D2a comes first.
- Not touched here: `framework/src`; any type in `sdk/IntoChat.Sdk.Cloud` or `sdk/IntoChat.Sdk.Connectors`; cloud-topology defaults; files under `software/intochat/knowledge/` (G1, G13 own them); documents (send corrections to A15).
- Connector HTTP clients stay, but no connector write tool is made real in this plan.

#### D1 Readiness as one declared property
- **When:** M1 · **Size:** M · **Needs:** none · **Proof:** auto
- **Change:** Add an enum `Ready`, `Preview`, `Hidden` and a `Stage` property on `ScreenAttribute`; default `Ready`. In `SoftwareAppPackage.FromScreenAttribute`, Hidden sets `Headless = true`. Add one Preview marker to `SoftwareScreenSpec` (next free id 16) and `AppTile` (next free id 13), omitted from JSON when false. Write one tile filter in the SDK beside `ScreenPackageRegistry` and call it from all three tile lists: `InstalledAppCatalog`, the fallback tiles in `WorkspaceProjectionEndpoints`, and `CommandCenterScreen`. It covers registered screens and `RegisteredTiles`. It must still add skipped names to the "seen" set, or the runtime-app pass lists them again. Show Preview as the Command Center row subtitle and as a badge on the tray flyout tile. Set the marker by hand on the ArtCraft studio tiles (17 today, 15 after ArtCraft M1). In `AppVisibilityPolicy`, remove `gallery` and `uikit` from the developer list; keep `usage` folded until C-S5; remove `vault` and `friends` only with a test that no tile can carry that id. Add an architecture test that Dock indices are unique, ceiling 2 (Notes/Browser and Tasks/Gallery collide). This step owns the removal of `gallery` and `uikit` from that policy; no app card repeats it.
- **Files:** `sdk/IntoChat.Sdk.UI/Screens/ScreenAttribute.cs`; `sdk/IntoChat.Sdk.Sandbox/Apps/SoftwareScreenSpec.cs`, `SoftwareAppPackage.cs` and a new filter file there; `sdk/IntoChat.Sdk.Sandbox/Catalog/IInstalledApps.cs`; `software/intochat/marketplace/Runtime/Workspace/Apps/InstalledAppCatalog.cs`, `AppVisibilityPolicy.cs`; `software/intochat/ui/Internal/Shell/Shared/WorkspaceProjectionEndpoints.cs`; `software/intochat/ui/Internal/Shell/CommandCenterScreen.cs`; `software/artcraft/suite/ArtCraftSuiteSoftware.cs` (156-177); `ui/lib/runtime/transport/kernel_client.dart`; `ui/lib/shell/tray_flyout_screen.dart`; `ui/lib/controls/overlays/ic_system_tray_flyout.dart`; `tests/IntoChat.Architecture.Tests.Unit/`; `ui/test/`
- **Done when:** A unit test shows a Hidden screen has `Headless` true and is absent from all three lists, also when a stored runtime app has the same name. A Preview screen carries the marker in all three; a Ready tile's JSON has no such field. One test gives the three lists the same default device configuration and gets the same ids. A Dart test parses tiles with and without the marker and finds the badge (the wire check does not cover tiles). The Dock test fails on a third pair. `git grep ShowHiddenApps` finds nothing.

#### D1a A hidden or missing screen is refused by every opener
- **When:** M1 · **Size:** M · **Needs:** D1 · **Proof:** auto
- **Change:** At the top of `ScreenViewResolver.ResolveAsync`, a screen whose declared stage is Hidden resolves as "not loaded". That function serves view reads, view streams, screen actions and the first step of `ScreenDirectory.Read`. After a "not loaded", `Read` goes on to its own fallbacks (stored view, unit view, pending install, auto-open): for a Hidden or deleted id it must stop instead. `ScreenDirectory.List` (`screen_list`) is built from `IAppStore.List` and open views, not from D1's tile lists: leave Hidden ids out there too. In `WorkspaceEventStream`, drop a `WindowOpenRequested` for a Hidden id before it reaches the client. `window_open` answers "not available" and publishes nothing. It checks after it has resolved a file path to an app, and normalises the id with `AppAliases.Normalize` and `ScreenAlias`, because the model sends `app.notes`, `chat` and studio ids. Refuse an app id that has no screen in the same way (`gallery`, `uikit`, `spaces`, `mesh` after their deletion). Installed runtime apps and studio tiles are not in the screen list but must still open; so must `onboarding:complete`, which is not an app. Read the declared stage of the registered screen type, never `Headless`: onboarding and the vault sheet are unlisted and must open. Do not call `IInstalledApps.List()` here; it throws for a caller from another brain.
- **Files:** `software/intochat/ui/Internal/Shell/Screens/ScreenViewResolver.cs`, `ScreenDirectory.cs`, `ScreenDirectory.Helpers.cs`, `ScreenDirectory.ReadHelpers.cs`; `software/intochat/ui/Internal/Shell/Shared/WorkspaceEventStream.cs`; `sdk/IntoChat.Sdk.Sandbox/Apps/ScreenPackageRegistry.cs`; `software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs` (370-432); `software/intochat/ui/Specs/`; `software/intochat/assistant/Specs/`
- **Done when:** Tests through the real endpoints show view read, view stream, screen action, `IScreenDirectory.Read` and `Act` all answer "not available" for a Hidden screen and succeed for onboarding and the vault sheet, and `screen_list` holds no Hidden id. Publishing `WindowOpenRequested` for a Hidden id and for `files` delivers only `files`. A spec through the Assistant's real caller pipeline calls `window_open` with a Hidden id, its `app.` form, an alias and a deleted id: each is refused with no signal; `files`, a studio id and an installed runtime app each publish one. The commit message says what the Flutter host shows for a refused view; it must not be an empty window.

#### D2 One joint change: app states, deleted screens and the shared tests
- **When:** M1 · **Size:** L · **Needs:** D1, D1a, E1, Decisions 1.2, 1.3 and 1.5 · **Proof:** auto
- **Change:** One change holds this card, C-S5, and the M1 lists of Gallery, Spaces and Mesh Devices. Those cards say what to delete in their own packages. This card owns every shared file and every shared test, for all apps that are hidden or deleted in M1. No app card edits them in M1, except one line for Memory (item 6), the Data Studio steps of item 5 (gone in batch 4) and, outside this change, an app's own part of a shared Flutter test (item 8). The app cards add their own entry back in M2. Line numbers are from commit `2253ef5130`.
  1. **First, delete `tests/IntoChat.Tests.E2E/Browser/**`** (six helper files that hold no test). If pull request #1138 already did it, skip this. A11 later removes what is left: the Playwright package reference, two `InternalsVisibleTo` entries and the old nightly workflow.
  2. **Set the states.**
     - **Ready:** Chat, Settings, Setup and the Add a key sheet (both unlisted), Command Center, Files, Calculator.
     - **Preview:** Notes, ArtCraft hub and its studio tiles, DevTools.
     - **Hidden:** Tasks, Memory, Calls, Browser, Markdraw, Marketplace, Data Studio. Only the state changes here; their M1 lists do the rest.
     - **Deleted:** Gallery (the whole package), the Spaces window, the Mesh Devices screen, the Usage app (C-S5). The Spaces and Mesh packages stay loaded.
     - Setup and the key sheet pass `headless: true` and are not Hidden; leave that.
     - In `AppVisibilityPolicy.cs` remove `usage` from the folded list (16).
     - Once Gallery is gone, only Notes and Browser share a Dock value (7). Give Browser a free one and set D1's ceiling to 0.
  3. **Packages off by default.** Add to `OsTopologyDefaults.LocalOptInSoftware`: `intochat/cloud`, `google/gmail`, `github/github`, `linear/linear`, `salesforce/crm`, `1password/connect`, `vaultwarden/server`, `clickhouse/clickhouse`. Before you switch each one off, check that nothing resolves its grains without asking: the kernel's OAuth bridge, the Connections pane, the Marketplace connector cards. Drop the two Gmail scopes and the word "Gmail" from the shared Google connection and its Settings row.
  4. **Developer mode.** Unset `IntoChatOS:DeveloperMode`, or no configuration, means off. The source launcher sets it to true on its direct and `--dev` paths. A person's value wins, also from the environment (an argument would override it). Add the key to `ForwardedKernelKeys`, or the Aspire host drops it.
  5. **`KernelFullSystemDurabilityFacts.cs`, one edit for all apps.**
     - Rename `All18AppScreens` (10, 51, 56) to a name without a number, for example `ListedAppScreens`.
     - The list becomes `ino`, `console`, `settings`, `files`, `artcraft`, `notes`, `calculator`, `devtools`. Out go `marketplace`, `tasks`, `spaces`, `markdraw`, `data-studio`, `memory`, `calls`, `browser`, `gallery`, `mesh`.
     - The `emptyState` rule (61-64): delete the assert that fails on an `emptyState`. An empty app shows one. Keep the check that the view is not blank.
     - The Data Studio steps (75-79, 108-111) went with Data Studio M1 item 1. Delete the Mesh steps (81-83, 112-115). Keep the Calculator and Notes steps.
     - Set `IntoChatOS:DeveloperMode` to `true` in its configuration (24-32), because `devtools` stays in the list.
  6. **The other end-to-end files.**

     | File in `tests/IntoChat.Tests.E2E/` | Edit |
     |---|---|
     | `Kernel/McpScreenUserJourneysFacts.cs` | Delete the Gallery read (91-92), the Marketplace read (97-98) and the test `Marketplace_InstallsCreativeStudioExperience` (162-215). Keep the DevTools, Settings and Chat reads. Memory M1 edits line 112 |
     | `Kernel/KernelProcessFixture.cs` | Set `IntoChatOS:DeveloperMode` to `true` (21-24), because the file above reads `devtools` |
     | `Kernel/Stage07PlatformAcceleratorsAndWaveACapstoneE2EFacts.cs` | Delete the Marketplace parts (57-75, 98-102, 148-166). Keep the Settings checks. Rename the two tests, whose names say "Zone C" and "Marketplace" |
     | `Kernel/Stage10IrohQuicAndMlsTransportE2EFacts.cs` | Delete the file (Mesh only) |
     | `Kernel/Stage11MultiDeviceSyncE2eeSpacesAndP2pSharingE2EFacts.cs` | Delete the file (Spaces only) |
     | `Kernel/Stage12E2eeCallsMeshUxAndCapstoneE2EFacts.cs` | Cut the Calls half (36-48, 79-81) and the Mesh half (50-59, 83-91), and both apps at 143. Nothing is left to test, so delete the file. The durability test already covers kill and restart |
     | `Support/KernelProcessHarness.cs` | Delete the mesh option block (527-530) |

  7. **Eval cases** in `golden_50_eval_cases.json`. Keep 50 cases, distinct ids, and each case's category (the fixture test counts them: 15, 10, 10, 10, 5).

     | Id | Opens today | New prompt | Expected |
     |---|---|---|---|
     | `tc_03` | Tasks | "Open ArtCraft so I can get back to my poster." | `artcraft`, "ArtCraft" |
     | `tc_05` | Data Studio | "Open the Command Center to look for an app." | `console`, "Command Center" |
     | `tc_06` | Gallery | "Open Files to browse my exported renders." | `files`, "Files" |
     | `jc_06` | Markdraw | "Launch ArtCraft for a quick architecture sketch." | `open_app`, tools required (unchanged) |

  8. **Flutter tests and fixtures.** In `slice10_apps_v5_test.dart` remove the `gallery` view (101-125) and the `mesh` view (148-166), and both names from the test title (24). In `productivity_v5_suite_test.dart` Spaces is only in a test title (116); remove the name. Calculator and Markdraw (M1), and Notes, Tasks, Calls, Browser and DevTools (M2), change their own parts of these two files in their own steps. Remove any Spaces or Gallery view fixture made by B1.
  9. **Not here:** the Settings row "24h Friend Invite Code" (D2a) and the "Allow Room-Safe AI in Shared Spaces" switch (Spaces M1, after C-S1).
- **Files:** each package's screen file; `software/intochat/settings/Internal/Panes/OnboardingScreen.cs`, `ConnectionsScreen.cs` (54, 150: "Drive & Gmail"), `software/intochat/settings/Internal/SecureVaultWindowScreen.cs`; `os/IntoChat.OS/Boot/OsTopologyDefaults.cs` (12-17), `IntoChatLauncher.cs` (72-84), `LauncherCommand.cs` (52); `tools/IntoChat.Aspire/AppHost/Hosting/Composition/KernelEndpointHosting.cs` (16-25); `software/intochat/marketplace/Runtime/Workspace/Apps/AppVisibilityPolicy.cs` (16, 40); `software/google/drive/Internal/GoogleConnection.cs` (35, 47-50); `tests/IntoChat.Tests.Unit/LocalSetup/LauncherCommandFacts.cs` (30-46 assert exact argument arrays); `tests/IntoChat.Tests.Unit/AspireHosting/DeploymentProfileFacts.cs` (88-102, uses "github disabled" as its example); `tests/IntoChat.Tests.E2E/Browser/**` (delete); in `tests/IntoChat.Tests.E2E/Kernel/`: `KernelFullSystemDurabilityFacts.cs` and the files in the table above; `tests/IntoChat.Tests.E2E/Support/KernelProcessHarness.cs`; `tests/IntoChat.AI.Eval.Tests.Unit/Fixtures/golden_50_eval_cases.json`; `ui/test/slice10_apps_v5_test.dart`, `ui/test/productivity_v5_suite_test.dart`, `ui/test/fixtures/views/`; plus the files named by C-S5 and the Gallery, Spaces and Mesh Devices cards
- **Done when:** A test calls `IInstalledApps.List()` on a default device configuration with the developer key unset and gets exactly Chat, Command Center, Files, Settings, Calculator, Notes (Preview), ArtCraft (Preview) and its studio tiles (Preview). With the key true, DevTools (Preview) is added. A launcher test finds `IntoChatOS:DeveloperMode=true` on both paths and a person's value kept; a hosting test finds the key in the kernel's environment under Aspire. The eight packages are absent from active modules, one returns with `Enabled=true`, and Settings shows no rows from them. The Google connection and Settings have no Gmail scope or name. The Dock test runs at ceiling 0. The durability test passes against Postgres (A6c later makes SQLite the tested default). The eval fixture test passes with 50 cases. No file in `tests/IntoChat.Tests.E2E/` opens a hidden or deleted app, except in D1a's refusal tests. The M1 "Done when" lines of C-S5, Gallery, Spaces and Mesh Devices hold, except those that wait for D2a, D3 or C-S1.

#### D2a Remove the openers of hidden and deleted screens
- **When:** M1 · **Size:** S · **Needs:** D2 · **Proof:** auto
- **Change:** Search every `Intent(IntentKind.OpenWindow, ...)`, every `WindowOpenRequested` and every button that sends its own signal for hidden and deleted ids, and remove or repoint each. This step owns the ones below; no app card repeats them.
  - **Settings, "24h Friend Invite Code"** (it says "for E2EE DMs and Spaces" and opens Mesh Devices): delete the row and put nothing in its place. The local invite fallback in `SettingsScreen.cs` (around 990-1010) says "Invites are not available on this install yet." and prints no link. Correct the other texts that promise a 24h code (122, 156, 167, 232 in the pane file) and delete the "Generated 24h Friend Invite Code" panel (206-212). Rewrite `TeamInviteFacts.cs:114-134`, which asserts the code, the link and the "Open Mesh Devices" button.
  - **Settings, "Import .sqlite in DataStudio":** delete the button, `ImportSqliteToDataStudioSignal` and its handler, and reserve state id 39. Delete line 101 of `Stage09RelateGraphBackupAndStorageUxE2EFacts.cs`.
  - **Chat:** delete the "Call {assistant}" button (`ChatScreen.cs` 1081-1086) and the two "Import meeting history" buttons (1032-1037, 1206-1211).
  - **File types:** delete the Markdraw type and `.sql`, `.sqlite`, `.db` (`FileAssociationCatalog.cs` 72-73).
  - **Files, "New" menu:** Files M1 deletes the whole menu. If Files M1 has not landed, remove only the Markdraw entry (`FilesViewBuilder.cs` 230).
  - Marketplace cards of hidden apps need no edit: the screen is Hidden and D11 deletes the catalog. C-S5 removes the openers of Usage.

  When the workspace is projected, leave out saved pins and restored tabs whose id is Hidden or, after alias lookup, has no screen. A button returns when its app returns.
- **Files:** `software/intochat/settings/Internal/Panes/SettingsWorkspaceAndSystemPanes.cs` (122, 156, 167, 175-179), `SettingsVaultAndAccessPanes.cs` (185-188); `software/intochat/settings/Internal/SettingsScreen.cs` (137, 602-613, 990-1010); `software/intochat/settings/Specs/TeamInviteFacts.cs` (114-134); `software/intochat/chat/Internal/ChatScreen.cs`; `software/intochat/files/Internal/FilesViewBuilder.cs`; `sdk/IntoChat.Sdk.Storage/FileAssociationCatalog.cs`; `software/intochat/ui/Internal/Shell/Shared/WorkspaceProjectionEndpoints.cs` (236-249); `tests/IntoChat.Tests.E2E/Kernel/Stage09RelateGraphBackupAndStorageUxE2EFacts.cs` (101)
- **Done when:** A screen test finds no Settings pane with a control that opens `mesh` or with the text "E2EE", and the local invite fallback shows its sentence and no link. Opening a `.sqlite` or `.markdraw` file asks for no hidden window. A test projects stored pins and tabs that include `spaces`, `mesh` and `gallery`; none appears. `git grep ImportSqliteToDataStudio` finds nothing. The commit message lists every hit of the search and what was done with it.

#### D3 Delete dead files and make manifests match the code
- **When:** M1 · **Size:** M · **Needs:** D2 · **Proof:** auto
- **Change:** Delete every remaining `software.json` file (15, once D2 has deleted Gallery; nothing reads them, and the cloud one holds a retired configuration key) and the folder `software/intochat/engineering`. Regenerate `package.manifest.json` from the C# descriptor with `SoftwareManifestCodec.SerializeDescriptor`. Missing scripts: tasks, calculator, markdraw, spaces, data-studio, github, linear. Wrong isolation: `zaneris/passenger`, `1password/connect`, `vaultwarden/server`, `clickhouse/clickhouse`, `intochat/settings`; also fix any other package the new test flags. This step owns this work for every package. A card that changes a descriptor later regenerates its own manifest. Do not add an MCP entry to the Passenger manifest: `McpClientPool` starts any package with an active MCP entry and could start Passenger twice. Delete `ICloudIntegrationBroker`, its grain, and the spec line and step that read it. In the Assistant spec fixture, replace seven invented tools with real ones, in one edit: `qdrant_list_collections` (57), `gallery_filter_photos` and `gallery_export_album` (62-63), `notes_create_notebook` (64), `spaces_post_announcement` and `spaces_invite_member` (68-69), `calculator_convert_units` (71). The spec needs at least 40 tools. The other invented names are test data only; leave them. Keep `MasterDetail`, because Tasks will use it. Keep `PostgresTable` and the public type `ISqlTable`: the private cloud repository may use them (R13). Leave the pack list, presets and trust edges to G1. Send document lines that name deleted things to A15.
- **Files:** `software/**/software.json`; the manifests named above; `sdk/IntoChat/Software/SoftwareContracts.cs` (277, the codec; reuse); `software/intochat/cloud/Contracts/CloudContracts.cs` (28), `software/intochat/cloud/Internal/CloudDriveStorage.cs` (120-121), `software/intochat/cloud/Specs/CloudDriveSteps.cs` (42-45), `software/intochat/cloud/Specs/cloud-drive.feature` (6); `software/intochat/assistant/Specs/Steps/SemanticToolBeltSteps.cs` (57-71); a new test in `tests/IntoChat.Architecture.Tests.Unit/`
- **Done when:** `git ls-files 'software/**/software.json'` returns nothing and `git grep ICloudIntegrationBroker` finds nothing. The Assistant spec passes with at least 40 tools and none of the seven names. A new architecture test checks, for every package with a project file and a manifest, that id, isolation (ignoring case) and neuron aliases match the descriptor and that every listed script is on disk. The Passenger manifest has no MCP entry. Release build, architecture tests and the Native AOT publish of the Kernel succeed.

#### D3a Delete Qdrant everywhere
- **When:** M1 · **Size:** M · **Needs:** D2, D3, Decision 1.5 · **Proof:** auto
- **Change:** Remove `software/qdrant/qdrant/` and every reference: the solution entry; the Kernel project reference; the Aspire host's resource class, optional container and wiring; the AppHost reference facts, the zero-trash fact and the deployment profile assertion; the Kernel Dockerfile comment; Data Studio's source entry, description, tree and combo entries, and its spec and fake databases that name `qdrant`; the DevTools icon mapping; four image assets and two resolver entries. Where Data Studio M1 has already removed the tab, only its spec and fakes remain. Not here: the two Qdrant lines in `MarketplaceStoreCatalog.cs` (473, 480), which Marketplace M1 removes, and the Assistant spec fixture, which D3 has changed. Memory keeps its pgvector store and in-memory graph. Do not edit `eng/spark/intochat-spark.service` line 27: F18 removes it. Send document lines to A15.
- **Files:** `IntoChat.slnx` (142-143); `os/IntoChat.Kernel/IntoChat.Kernel.csproj` (107); `os/IntoChat.Kernel/Dockerfile` (14); `tools/IntoChat.Aspire/AppHost/AppHost.cs` (11-60, 100-105), `tools/IntoChat.Aspire/AppHost/Hosting/Resources/QdrantResource.cs`; `tests/IntoChat.Tests.Unit/Hosting/QdrantAndLiveKitAppHostReferenceFacts.cs`, `tests/IntoChat.Tests.Unit/AspireHosting/DeploymentProfileFacts.cs` (74); `tests/IntoChat.Architecture.Tests.Unit/ZeroTrashArchitectureFacts.cs` (130); `software/intochat/data-studio/` (also `Specs/DataStudioSteps.cs` 128, `FakeDatabases.cs` 20, `data-studio.feature` 10, 34); `software/hanzhad/devtools/Internal/DevToolsScreen.cs` (258); `ui/lib/theme/ic_asset_resolver.dart` (33, 82); `ui/assets/icons/brands-svg/qdrant.svg`, `ui/assets/icons/brands/qdrant.png`, `ui/assets/icons/svg/qdrant.svg`; `design/assets/icons/brands-svg/qdrant.svg`
- **Done when:** `git grep -i qdrant` returns only documents, the one unit-file line and, until Marketplace M1 lands, its two catalog lines, and `git ls-files | grep -i qdrant` returns nothing (the text search misses the images). Release build, architecture tests, affected unit tests, the Kernel Native AOT publish, `flutter analyze` and `flutter test` succeed. Keep the LiveKit half of the AppHost reference facts.

#### D3b Delete connector tools that answer with canned text
- **When:** M1 · **Size:** M · **Needs:** D2, D3a, Decision 1.5 · **Proof:** auto
- **Change:** Delete the tool contributors of GitHub, Linear, Salesforce, Gmail, Google Drive and Google Calendar and their registrations. They answer "ready" or "auth required" without calling anything. Except for Drive, the same file also holds the connector descriptor and settings classes: delete only the `*ToolContributor` class there. Update the unit tests and connector specs that assert on them. The real HTTP clients and connection grains stay, and no type in `sdk/IntoChat.Sdk.Connectors` changes. This deletes `gmail_send_draft`, the only tool with the approval flag set. C-A2 proves approval with a fake delete tool in the test host, and no real delete tool may ship before C-A2.
- **Files:** `software/github/github/Internal/GitHubContributors.cs`; `software/linear/linear/Internal/LinearContributors.cs`; `software/salesforce/crm/Internal/SalesforceContributors.cs`; `software/google/gmail/Internal/GmailContributors.cs`; `software/google/drive/Internal/GoogleDriveToolContributor.cs`; `software/google/calendar/Internal/GoogleCalendarContributors.cs`; each package's `*Software.cs`; `tests/IntoChat.Tests.Unit/Stage08AuthAndMcpFacts.cs` (92-110), `CalendarAndMemoryImportFacts.cs` (52); the `Specs/` of the six packages
- **Done when:** A test builds the Assistant's tool list with all six packages switched on and finds no tool from any of them. No test or spec asserts a canned answer. Release build, architecture tests, affected unit tests and specs succeed.

#### D4 Remove untrue statements and commit the claims list
- **When:** M1 · **Size:** M · **Needs:** D2, Calls M1 (for the screen test) · **Proof:** auto
- **Change:** Remove or reword every string that claims what the code does not do. This step owns four things: the claims data file, the package descriptions, the descriptions of Hidden screens, and the Dart copy test.
  An app's own M1 list cleans its own screen. A description that such a list has already corrected stays as it is. In a screen or tool file, reword a line only if it is still present when this step lands. Controls, panels and counts are the app lists' work: the Files sidebar and its source chip (Files M1), the E2EE button, SFrame panel and key rotation (Calls M1), "All Apps (N)" (ArtCraft M1), the fixed "Active" texts and the pgrust label (DevTools M1). A line that only such a list can remove goes on the claims list with that list as the step that removes it. Keep the class `MlsSFrameKeyProvider`; a ratchet pins it. Hidden screens wait for their own rebuild; fix only their descriptions.
  Commit one data file beside the architecture tests: terms, files in scope, each remaining hit and its reason ("proven by test X", "screen is Hidden", or the step that removes it). Terms match string literals only: E2EE, SSRF, "Installed & verified", "Signed package", "verified package", "signed", "100%", "ryptograph", "tombston", "BDD Verified", "Venn-Abers", "Arc Browser", "Arc Spaces", "Encrypted ShardCid", "Encrypted Mesh", "PostgreSQL / pgrust", craft-web-host, WASM, rollback. Ban FastCDC only in labels. Build no scanner.
- **Files:**
  - Owned here: the new data file in `tests/IntoChat.Architecture.Tests.Unit/`; `ui/test/architecture/ui_copy_and_error_hygiene_test.dart`; the descriptions in the `*Software.cs` and `.csproj` of each app; the descriptions in `BrowserScreen.cs` (102), `DataStudioScreen.cs` (144), `TasksScreen.cs` (122), `MarkdrawScreen.cs` (87), `BrainMemoryScreen.cs` (108).
  - Only if still present: `software/intochat/files/Internal/FilesCatalogBuilder.cs` (423-425), `FilesViewBuilder.cs` (256, 311-320, 463-465), `FilesScreen.cs` (518-530); `software/intochat/calls/Internal/CallsScreen.cs` (125-132, 187, 245-269, 861-904); `ui/lib/runtime/media/call_media_controller.dart` (346, 359 "LiveKit E2EE"); `software/artcraft/suite/Internal/ArtCraftHubScreen.cs` (85, 109-120, 151), `ArtCraftLiveToolContributor.cs` (37 "FastCDC rollback"), `software/artcraft/suite/ArtCraftSuiteSoftware.cs` (101), `software/artcraft/suite/Specs/ArtCraftHostBridge.feature` (11), `ui/test/artcraft_hub_and_bridge_test.dart` (52, 60, 121); `software/intochat/calculator/Internal/CalculatorScreen.cs` (83, 86, 170); `software/intochat/notes/Internal/NotesScreen.cs` (147); `software/hanzhad/devtools/Internal/DevToolsScreen.cs` (170, 180, 189); `software/microsoft/orleans/Internal/OrleansContributors.cs` (13).
- **Done when:** A search for each term over the files in scope finds only the hits the list names; the output and count go in the commit message. Every hit that an app's M1 list will remove names that list, and that list deletes the entry when it lands. A screen test finds no E2EE or SFrame text in Calls. The Dart copy test fails if "LiveKit E2EE" returns. Files M1, not this step, proves that a Files sidebar with no cloud mounts has no IntoChat Cloud, Google Drive or Shared via Mesh row. Hits in C's files (C-S6: `OnboardingViewBuilder.cs`, `ChatHistory.cs`, `ChatSettingsContributor.cs`) and the three "Venn-Abers" hits in the knowledge package (G13, G1) are listed with their owner, not edited.

#### D4a The claims list runs in B's scanner
- **When:** M2 · **Size:** S · **Needs:** D4, B11 · **Proof:** auto
- **Change:** Feed D4's list to the scanner that B11 builds, as a second term list with its own baseline file, limited to D4's file set ("100%" in another package is not a finding). Where B11 also reads the B1 view fixtures, apply the list there too, because a fixture shows text built at run time. The baseline is the hits D4 kept, each with its reason. An entry "screen is Hidden" is removed when that screen is bound or rewritten. Write no second scanner: if B11's cannot limit a list to a file set, fix it there. Until this step lands, only screen tests, the Dart copy test and review keep a removed claim out.
- **Files:** the claims list and its baseline in `tests/IntoChat.Architecture.Tests.Unit/`; one test entry that uses B11's scanner
- **Done when:** The architecture tests run the list at its baseline. Putting "E2EE" back on the Calls screen fails the test. No baseline entry names a step that has landed. The repository holds one string-literal scanner for C# screens.

#### D5 to D13: done inside the app cards
These ids have no card of their own. They stay valid in "Needs" lines. The app card holds the work, its traps and its tests.

| Id | Where the work is |
|---|---|
| D5 | Calls card, M1 list |
| D6 | Tasks card, M2 list. Lands in one change with S5, and closes the Tasks entry on S1's exception list |
| D6a | Tasks card, M2 list: answer a waiting question from the screen. Optional; it stops if the person's press cannot be proven |
| D7 | Files card, M1 list |
| D8 | Calculator card, M1 list: the keypad fits its window |
| D9 | Memory card, M2 list, items 1 to 3. After C-A4, C-A5 and C-A5a; before A8 and G2a |
| D10 | Notes card, M1 list, and Browser card, M1 list |
| D11 | Marketplace card, M2 list. It deletes the typed catalog and `DefaultSources`; G1 part B and G4a follow |
| D12 | DevTools card, M2 list. Data Studio stays Hidden and is not part of it |
| D13 | Markdraw card, M2 list. Optional (Decision 1.1); if it is cut, the screen stays Hidden |

#### D14 Delete settings rows that nothing reads
- **When:** M1 · **Size:** M · **Needs:** D3, C-S1, Decision 1.5, and the M1 lists of the twelve apps named below · **Proof:** auto
- **Change:** Delete contributed settings fields whose value no code reads. Twelve app cards delete their own contributor and options in their M1 list: Files, Calculator, Tasks, Memory, Notes, Markdraw, Spaces, Data Studio, ArtCraft, Calls, Browser, DevTools. Gallery's went with its package. This step comes last. It does two things:
  1. **The packages with no app card.** Unread: the 1Password and Vaultwarden endpoint and zero-plaintext rows. Likely unread, trace first: `cloud.endpoint`, `cloud.cas_replication`, `gdrive.root_folder`, `gdrive.read_only`, SQLite `JournalMode`. Trace each key through its options class before deleting; a search by string key alone is not enough (57 `SettingField` entries exist under `software/`).
  2. **The full comparison.** Compare every `SettingField` that is left, the keys the app lists deleted, and C-S1's list of dead toggles. These keys must be gone: Spaces MaxChannelsPerSpace and MaxMembersPerSpace, Browser MaxSearchResults, Calls LiveTranscriptionDefaultOn and PreferredTransport, the two Files toggles, Data Studio Default Max Rows, four ArtCraft fields, the DevTools CI key. These rows are gone too, but the configuration value stays, because code reads it: Tasks Max Tasks Per Board, both Calculator rows, Memory "Require Verbatim Grounding", and Markdraw Max Nodes Per Board (read from Markdraw M2 on). Delete what a list missed.

  Not here: how Settings draws rows and the Chat, Settings and Assistant toggles (C), the knowledge fields (G1 part B), and the `nvidia/spark`, `apple/mlx`, `microsoft/foundry-local` rows (F).
- **Files:** `software/intochat/cloud/Internal/CloudDriveSettingsContributor.cs` (16-21), `software/google/drive/Internal/GoogleDriveSettingsContributor.cs` (20-25), `software/sqlite/sqlite/Internal/SqliteContributors.cs` (27); the contributors of `1password/connect` and `vaultwarden/server`; any contributor the comparison finds
- **Done when:** The commit message lists every deleted key and, for each key kept, the line that reads it, compared with C-S1's list and the app lists so none is missed or handled twice. D3's manifest test still holds.

#### D14a Passenger: one proof against the real binary (optional)
- **When:** M2 · **Size:** S · **Needs:** D3 · **Proof:** Mac screen
- **Change:** Start only if the owner picks it (Decision 1.23). Name the source and size and ask before the first download. Add one opt-in integration test that downloads the pinned Passenger release, checks its hash with the existing verify step and lists its tools over stdio. It is skipped in normal runs because it needs network access to a third-party release. Before writing it, read how `/mcp/passenger` has been served since commit `4657532f61` and confirm there is one launch path.
- **Files:** `software/zaneris/passenger/Specs/`; reuse `software/zaneris/passenger/Internal/PassengerBinary.cs` (9-11, 78, 106, 118-122)
- **Done when:** On a Mac with network the opt-in test shows at least one Passenger tool name, and normal test runs skip it.

**Not built in D:**

- No picture grid in place of Gallery. The Flutter grid draws only bundled assets and the kernel has no thumbnail route.
- No "Compute SHA-256" action in Files. No core job needs a hash.
- No Data Studio SQL connection while Data Studio is Hidden (Decision 1.4), and so no change to the Postgres or SQLite query engines.
- The Usage app is deleted by C-S5, in D2's change. The real Devices screen is E7.
- Knowledge package strings, packs and settings fields: G1, G13. The install-by-link handler goes with D11, or by G7.
- Waiting for an owner of the private cloud repository (R13), blocking nothing: the eight packages' default on cloud topology, deleting `ISqlTable` and `PostgresTable`, and a real upload behind the IntoChat Cloud drive.

### E. Networking spine

Give every install one durable identity, and let two installs pair inside the app. Each side keeps its own record of what the other may use. HTTP, server-sent events (SSE) and WebSocket traffic reach the kernel of a paired peer through one Iroh QUIC tunnel. At the end a Mac reaches the cluster's kernel with no typed address, and from outside the LAN where a relay is set up.

**Rules for this workstream:**

- **Order.** M0: E1. M1: E2, E10. M2: E4b, first in the milestone; it can be built beside M1. M3: E2a and E12, E3, E3a, E4, E6, E4a, E5, E7, E8, E7a and E6a, F15 part 1, E9, the rest of F15. E2a can be built in M2 if a lane is free. M4: E11. E2 must land before any build with A6's store is handed out (A16a). If it slips, preview data may be reset; no rows are ever migrated.
- **Three kinds of peer (R2).** *Own device*: the same person's second machine; full trust. *Shared box*: a headless machine such as the cluster; it gets nothing from the person's machine and is never a trusted publisher. *Another person*: nothing until each share is switched on with a limit.
- **Peers are keyed by device id (R5)**, never by brain id or Iroh node id. The peer directory file (E2a) is the one source of truth; the `IMesh` grain is a front over it.
- **Access is decided at the far end (R4)**, in managed code, from its own peer record. No signed grant, renewal or expiry on the tunnel. Rust moves bytes, hands over the authenticated node id and refuses unpaired node ids.
- **The tunnel ends only at the kernel's own loopback port (R3).** No generic TCP or UDP forwarding, no SSH, no device names or addresses. The near end opens no listening port, and a listener is not the fallback.
- **"In person" means the caller holds the kernel's presence token (R6)**: the desktop shell, or a command run by the kernel's operating-system user. A process that only connects on loopback is an agent. E4b's check is the only person-only check. The C-S1 mark only keeps the Assistant's screen tool away from a control and is never the check.
- **Configuration** sits under `IntoChatOS:Software:intochat:mesh` (`Enabled`, `LanDiscovery`, `RelayMode`, `IrohRelayUrl`).
- **Wire types** under `sdk/IntoChat.Sdk.Cloud/Mesh/` are kept (R13). New members are optional and additive. Types this repository stops filling are marked obsolete. If a mark would need a warning suppression, leave the type unmarked and list it in ADR-0009 as unused.
- **No change in `framework/src`.** The framework maps a key with no brain prefix to brain `owner`, so product code must always pass brain-qualified keys.
- **Shared files.** Edits in the assistant, settings or ui packages go on top of workstream C's latest wave and C's lane reviews them. Edits in `ui/macos/Runner` go through workstream B. Workstream F owns `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs`; no E step edits it. Steps that share a file land in this order: `MeshHttpEndpoints.cs` E3, E5, E7, E7a, then H1; `iroh_node.rs` E3, E4, E6, E6a; `SparkClusterStore.cs` E9, then the rest of F15.
- **Pinned test.** `tests/IntoChat.Architecture.Tests.Unit/WaveCMeshAndCryptoRatchetFacts.cs` pins files and strings that E3 and E5 delete. Update it in the same change as each deletion.
- **Mesh manifest.** `software/intochat/mesh/package.manifest.json` is never edited by hand. Change the C# descriptor in `MeshSoftware.cs` and write the manifest again from it with `SoftwareManifestCodec.SerializeDescriptor`.
- **Not in this iteration:** calls between the brains of two people, router port mapping (UPnP, NAT-PMP; with no relay, a manual forward to the fixed UDP port is the only way in), peer transfer of large model files, a phone client, an `intochat://` system link handler, a desktop attached to a kernel on another machine.
- Times in "Done when" are test thresholds, not promised speeds. "Record it" means in the step's commit message or step note.

#### E1 Record the transport decision (ADR-0009) and correct the mesh package's own text
- **When:** M0 · **Size:** S · **Needs:** none (Decision 1.14) · **Proof:** auto
- **Change:** Write ADR-0009. Iroh QUIC through the Rust library `native/intochat_net` is the mesh transport. There is one protocol, a stream tunnel that ends at the kernel, and access is decided at the far end from its own peer record. State that WireGuard, `System.Net.Quic`, `BlindMeshRelay`, the LAN beacon on port 41973 and the mTLS listener on port 7443 do not exist as working code and stay out. Reasons: the code exists; one MIT/Apache dependency brings QUIC, hole punching, a relay protocol and Ed25519 node identity; `System.Net.Quic` is outside Microsoft's macOS test matrix; WireGuard needs a TUN device or admin rights. Costs: a Rust toolchain in CI, one native library per platform, an FFI surface. In the mesh README remove options that do not exist (`EnableLanDiscovery`, `LanDiscoveryPort`, `StunServerUri`) and use section `IntoChatOS:Software:intochat:mesh`. In the C# descriptor in `MeshSoftware.cs` correct the description, then write `package.manifest.json` again from the descriptor. That also replaces the manifest's outdated environment keys with the descriptor's `IntoChatOS__Software__intochat__mesh__*` keys. The package title belongs to the Mesh Devices card. Send step A15 a written list of corrections, including `docs/v2/memory-and-mesh.md:65`; do not edit VISION, AGENTS or the v2 documents here.
- **Files:** `docs/adr/0009-iroh-native-mesh-transport.md` (new), `docs/adr/README.md`, `software/intochat/mesh/Runtime/Mesh/README.md`, `software/intochat/mesh/MeshSoftware.cs`, `software/intochat/mesh/package.manifest.json` (generated)
- **Done when:** The ADR is listed in the index. `git grep` for `WireGuard`, `BlindMeshRelay`, `41973` and `mesh__Options__` in the mesh README, descriptor and manifest returns nothing. The manifest equals what the descriptor produces. The list for A15 exists. The architecture tests pass.

#### E2 Identity: device id, one key store, unique brain id, display name
- **When:** M1 · **Size:** L · **Needs:** E1, A7, A7a; C-S1 for the display name row only · **Proof:** auto + Mac screen
- **Change:** Build six parts, in this order. They land before A6; only the display name row in Settings lands later, after C-S1 and C-S2.
  1. **Same custody root** for one home on every M1 launch path: boot manifest, kernel run directly, macOS Swift supervisor. F18 adds systemd.
  2. **Key store:** a folder under the home's `custody` folder with four separate custody-wrapped, owner-only records, made at first run: device signing key (P-256), Iroh seed (32 random bytes), brain key (today's signing and exchange pair), publisher key (Ed25519 seed). The device id derives from the device public key. The device key signs only pairing records and a device card {device id, node id, display name, publisher public key}. The SDK exposes a publisher signer for G5. Delete Rust's clock-derived seed. If a record cannot be opened, start fails, names the key store and makes no identity. An in-memory home gets a temporary identity, shown in status.
  3. **Display name:** asked once at desktop first run, default the computer's name; the existing setting. Headless: configuration under `IntoChatOS:Software:intochat:mesh`, else host name.
  4. **`BrainKeySigner`** uses the store.
  5. **Brain id** derives from the brain's signing public key. The login name stays `owner`. In an existing home move the vault, its sealed records and `brains/owner`, once. Vault values are sealed to the brain id, so open each one and seal it again under the new id. Write and check the new copy before removing the old one, so an interrupted move can run again. A vault file that cannot be read must give an error; today it reads as empty and the next save overwrites it.
  6. **Backup seam for A12a and A12b:** library calls that need no running kernel and export only the brain and publisher records. Import into an empty home makes a new device key and seed. Import over data replaces only those two records and re-signs the card.
- **Files:** `os/IntoChat.OS/Custody/Host/Custody/` (new store; interface in `sdk/IntoChat.Sdk.Secrets`), `os/IntoChat.OS/Custody/Host/Custody/CustodyHosting.cs`, `os/IntoChat.OS/Boot/KernelBootstrapHosting.cs`, `os/IntoChat.OS/Custody/Identity/Keys/BrainKeySigner.cs`, `os/IntoChat.OS/Custody/Identity/Accounts/AccountSession.cs` (`DefaultBrain` is the single resolver), `os/IntoChat.OS/Custody/Identity/Accounts/AccountServices.cs`, `os/IntoChat.OS/Custody/Host/Runtime/HostOperationsHosting.cs`, `sdk/IntoChat/Software/IntoChatOSNames.cs`, `sdk/IntoChat.Client/Brain.cs`, `sdk/IntoChat.Sdk.Connectors/Http/SoftwareHttpClientExtensions.cs`, `software/intochat/chat/Internal/Conversation.cs`, `software/intochat/mesh/Runtime/Mesh/Domain/DynamicMeshTrustStore.cs`, `software/intochat/mesh/Runtime/Mesh/Domain/DynamicMeshIdentityHelper.cs` (`DeriveGenesisBrainId` moves to where `os` can call it), `native/intochat_net/src/iroh_node.rs`, `software/intochat/settings/Internal/Panes/OnboardingScreen.cs`, `software/intochat/settings/Internal/Panes/GeneralSettingsScreen.cs`. Check every non-test hit of `git grep -n 'DefaultOwnerBrainId\|AccountSession.DefaultLogin\|"owner"'`: brain ids change, login names and memory scope names stay. Hits are also in `software/artcraft`, `software/google/drive`, `software/intochat/calls`, `os/IntoChat.OS/Provisioning/Mcp` and `os/IntoChat.Kernel/Mcp/Tools/LocalBrainToolAuth.cs`. The test hosts that use `owner` as the brain id must read the id from the running kernel: `tests/IntoChat.Tests.E2E/Support/KernelProcessHarness.cs:119`, `SovereignKernelTestHost.cs:232` (same folder), `tests/IntoChat.Tests.Integration/Security/EdgeKernelHarness.cs:116`.
- **Done when:**
  - Two starts on one home give the same device id, device public key, node id, brain id, brain public keys and publisher public key. Two fresh homes get different brain ids, neither `owner`.
  - One test per M1 launch path opens the same key store. A person runs the Keychain, DPAPI and Swift paths once where CI cannot, and the result is recorded.
  - A changed custody root makes start fail with an error naming the key store, and nothing new is written. Amnesic mode reports a temporary identity.
  - Rust: `ic_net_node_start` with an empty or malformed seed returns null. A card with an altered node id or publisher key fails verification.
  - The export cannot return the device key or Iroh seed records. Empty-home import: same brain id and publisher key, new device id and node id. Import over data: source brain id and publisher key, unchanged device id, device key and node id, custody root file not written. Both run with no kernel running.
  - The display name is asked once; changing it in Settings changes the card. A software package can read the device id and display name through the SDK.
  - A home from the previous build keeps its vault secret and folder content under the new id, and a second start moves nothing.
  - An architecture test fails on the literal `owner` used as a brain id outside the one-time move.

#### E2a File-backed peer directory, loaded at kernel start
- **When:** M3 (can be built in M2) · **Size:** M · **Needs:** E2; A12b for the last proof only · **Proof:** auto
- **Change:** Add one small owner-only file beside the key store. One record per paired device: device id (the key), display name, device public key, Iroh node id, publisher public key, relay address, last known direct addresses, relationship, scopes with limits, brain id and brain public keys it speaks for, paired time, last seen. The same store holds the mesh on/off switch, the node's fixed UDP port, and the brain key pins made at pairing. Load it before the node accepts a connection. `IMesh` keeps its public contract and its owner check, and reads and writes through this store; its own peer array stops being the source. Remove the trust store's cold hydration from a grain. An unreadable file stops the node from accepting tunnels, shows in status, and is never overwritten as empty. Packages read the directory through an SDK interface. The file is never in a backup: add its folder to A12a's never-list. It does not depend on grain storage.
- **Files:** `os/IntoChat.OS/Custody/Host/Mesh/` (store), `sdk/IntoChat.Sdk.Identity/Mesh/` (interface), `software/intochat/mesh/Runtime/Mesh/Neurons/MeshNeuron.cs`, `software/intochat/mesh/Runtime/Mesh/Domain/DynamicMeshTrustStore.cs`, `software/intochat/mesh/MeshSoftware.cs`, `os/IntoChat.OS/Bus/Relay/BrainRelayKeyDirectory.cs`
- **Done when:** A peer record and its pins survive a restart with grain storage set to memory. `IMesh.Status` returns the store's peers; `RegisterPeer` and `RevokePeer` write through it. Lookup by node id works, no lookup is by brain id alone, and two devices may name the same brain id. With a corrupt file the kernel starts, status says so, and the file is unchanged. On Linux and macOS only the owner can read the file. E2's import over a home with data leaves it byte for byte the same; A12b's "a restore over data keeps the peer store" proof runs here.

#### E3 A long-lived Iroh node with real addresses, a switch and a status route
- **When:** M3 · **Size:** M · **Needs:** E2, E2a, A10 · **Proof:** auto + Mac screen + cluster
- **Change:** Register one `IrohNodeHost` singleton owned by a hosted service and start it only when mesh is on (configuration, or the saved switch from E2a; a desktop starts off). Use E2's seed. Bind the saved fixed UDP port; if it is busy, bind another and say so in status. Replace `ic_net_node_bound_addr` with `ic_net_node_addr`, which returns the real direct and relay addresses as JSON. Add `ic_net_version` and check it at start. With a missing or mismatched library the kernel still starts and status says why the node is off. Add `GET /mesh/v1/status`, owner-only on loopback: device id, node id, addresses, UDP port, relay state, native version, whether the identity is temporary. In the same change remove the envelope and blob handlers, so the node accepts no protocol until E4. Delete `IrohBlobPeerModelSource`, `blobs.rs`, the `iroh-blobs` dependency and `IPeerModelBlobSource` with its optional parameter and tests. No long call may hold `IrohNodeHost`'s lock. After the application has started, hand the kernel port and a per-start secret to Rust.
- **Files:** `software/intochat/mesh/MeshSoftware.cs`, `software/intochat/mesh/Runtime/Mesh/Transport/IrohNodeHost.cs`, `software/intochat/mesh/Runtime/Mesh/Transport/IntoChatNetInterop.cs`, `software/intochat/mesh/Runtime/Mesh/Blobs/IrohBlobPeerModelSource.cs` (delete), `software/intochat/mesh/Contracts/MeshOptions.cs`, `sdk/IntoChat.Sdk.AI/Registry/IPeerModelBlobSource.cs` (delete), `software/intochat/assistant/Internal/Provisioning/ResumableCasDownloader.cs`, `native/intochat_net/src/iroh_node.rs`, `native/intochat_net/src/blobs.rs` (delete), `native/intochat_net/src/lib.rs`, `native/intochat_net/Cargo.toml`, `native/intochat_net/include/intochat_net.h`, `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs`, `tests/IntoChat.Tests.Unit/Mesh/Stage11MultiDeviceSyncAndE2eeSpacesFacts.cs` (uses the blob source), `software/intochat/mesh/Specs/IrohNatTraversalAndRelayFallback*` (delete the envelope scenario and the blob lines, keep the OpenMLS lines; E5 replaces the rest), the pinned architecture test (it pins `iroh-blobs`, the blob source path and `IPeerModelBlobSource`). Until E5 deletes it, `ui/lib/runtime/transport/intochat_net_bridge_ffi.dart` also binds `ic_net_node_bound_addr`: point it at the new function here and update `ui/test/runtime/intochat_net_bridge_test.dart`, or the Flutter job fails.
- **Done when:**
  - With mesh on, status shows the same node id and UDP port after a restart, real interface addresses (never `127.0.0.1`) and the native version. CI checks this on Linux; a person checks it on a Mac.
  - Library removed: the kernel starts and status reports it missing. Version mismatch: no node, and status names both versions.
  - A person sees the native version in status on a packaged build of each OS and on a kernel from the linux-arm64 tarball.
  - Mesh off: no node and no UDP socket.
  - Rust: the old envelope and blob protocols are refused; no `iroh-blobs` in the dependency tree.
  - Status refuses a caller who is not the owner on loopback. The architecture tests pass with updated pins.

#### E3a Two-kernel-process test harness
- **When:** M3 · **Size:** S · **Needs:** E3 · **Proof:** auto
- **Change:** Extend the existing kernel process harness so one test can start two kernels with separate home folders, mesh on and the native library present. Add helpers that read each kernel's status, seed a peer record on each side through the E2a store (with relationship and brain key pins, so tunnel tests need no pairing), and stop and restart one kernel while keeping its home. Storage mode is an option: this workstream's tests use memory grain storage, to prove the peer directory does not depend on it; workstream H uses the durable store.
- **Files:** `tests/IntoChat.Tests.E2E/Support/` (beside `KernelProcessHarness.cs`), `tests/IntoChat.Tests.E2E/Kernel/`
- **Done when:** A test starts two kernels, reads two different device ids and node ids from their status routes, restarts one and reads the same ids again. It runs in the CI job that already builds the native library (`.github/workflows/_ci-dotnet.yaml`).

#### E4 The stream tunnel `intochat/tunnel/1`, with access decided at the far end
- **When:** M3 · **Size:** L · **Needs:** E2a, E3, E3a · **Proof:** auto
- **Change:**
  - **Rust accept side.** Refuse a node id outside the paired set the kernel pushed (only exception: E7's pairing window). Cap streams per peer. Connect to the kernel's loopback port, write one preface line (magic value, per-start secret, node id), copy bytes both ways. Refuse streams until both have arrived.
  - **Rust dial side.** Open one QUIC stream on a cached connection, return a handle; no listener. One call drops a peer's connections. Calls never wait holding the node lock.
  - **Kernel ingress.** A Kestrel connection middleware, set through the endpoint defaults, accepts the preface only from loopback with the right secret, attaches the peer's {device id, device public key, relationship, scopes, limits} and **overwrites the remote address with a fixed one from a reserved documentation range**: never empty, loopback, private, link-local or carrier NAT. Other connections pass untouched.
  - **Default deny.** The first HTTP middleware, before the static shell and `/brains` rewrite, answers 403 unless the matched endpoint declares `RequireMeshScope(x)` and the peer holds `x`; no match is 403. E7's hello route is the one exception. Count every tunnel request per peer per minute; above the record's limit for that scope, 429.
  - **Client seam.** `IMeshTunnel` takes only a device id and returns an HTTP message handler and a WebSocket connection, never an address or port. The handler ignores the constant placeholder host. Callers set time limits.
  - Add scoped `GET /mesh/v1/whoami` for tests.
- **Files:** `native/intochat_net/src/tunnel.rs` (new), `native/intochat_net/src/iroh_node.rs`, `native/intochat_net/include/intochat_net.h`, `software/intochat/mesh/Runtime/Mesh/Transport/`, `os/IntoChat.OS/Custody/Host/Mesh/MeshIngress.cs` (new, replaces `MeshKestrelExtensions.cs`), `sdk/IntoChat.Sdk.Identity/Mesh/` (`IMeshTunnel`, peer feature, `RequireMeshScope`), `sdk/IntoChat.Sdk.Connectors/Http/MeshEgress.cs`, `os/IntoChat.Kernel/Hosting/RuntimeHostExtensions.cs`. Follow the connection marking in `os/IntoChat.Kernel/Sandbox/SandboxEdgeUnixSocketHost.cs`.
- **Done when:**
  - First test written: on the far end the HTTP layer sees the fixed non-loopback address, never loopback. If this fails, the fallback is a feature that every trust site reads, which is a larger change.
  - Rust, two nodes: request and response, a stream trickling for 10 minutes, a WebSocket echo, a 1 GiB body with flat memory.
  - Two kernels: `/mesh/v1/whoami` on B returns A's device id through the handler; a WebSocket through the seam reaches B.
  - 403 for a route without scope metadata and for an unmatched path; the static shell and `/brains` rewrite never handle a tunnel request.
  - An unpaired node is refused in Rust and the kernel log shows no connection. A wrong preface secret is dropped. The existing end-to-end suite needs no change.
  - The process's listening TCP ports are the same before and during a tunnel call. An architecture test shows the seam exposes no address or port.
  - Streams above the cap are refused. Streams before the port and secret handover are refused. Request N+1 in a minute returns 429. During a 10-minute stream a status call returns in under a second.

#### E4a Proof of default deny over every mapped route and every address-trust site
- **When:** M3 · **Size:** M · **Needs:** E4, E4b, A3, B13 · **Proof:** auto
- **Change:** Write a test that reads the kernel's full route table with every built-in package loaded and calls each route through a tunnel connection. Check in a list of every place that treats a caller's address as trust, as the code stands after E4b, with one test per place. Add a ratchet so a new address-based trust check fails the build. Then walk the owner-only routes from a direct non-loopback address, as on a LAN-bound cluster. Fix anything that answers and should not, except in the gateway file: record that finding and hand it to F (F11, F15, F15a). Start the list from: `os/IntoChat.OS/Custody/Identity/Edge/EdgeProofs.cs`, `os/IntoChat.OS/Boot/RuntimeShutdownEndpoints.cs`, `os/IntoChat.Kernel/Mcp/Tools/LocalBrainToolAuth.cs`, `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs`, `software/intochat/calls/Internal/CallsVoiceAndEndpoints.cs`, `software/intochat/marketplace/Runtime/Workspace/Marketplace/MarketplaceSkillEndpoints.cs`, `os/IntoChat.OS/Bus/Edge/BrainCall.cs`, `os/IntoChat.OS/Boot/RuntimeHostDefaults.cs` (`/drain`). List `os/IntoChat.OS/Custody/Host/Http/Surface/IpThrottle.cs` as throttling, not trust. Also cover the handlers that run before routing (`os/IntoChat.Kernel/Mcp/McpHosting.cs`, `os/IntoChat.OS/Boot/StaticWebShellExtensions.cs`) and the update routes.
- **Files:** `tests/IntoChat.Tests.E2E/Kernel/`, `tests/IntoChat.Architecture.Tests.Unit/` (ratchet and list), any listed file found open
- **Done when:** From a paired peer with no scope every mapped route returns 403; the test lists the routes it walked and fails if the count is zero. With one scope only routes declaring it answer. Each listed trust site has a test that a tunnel request is not the owner. The architecture test fails when unlisted non-test code reads the remote address or runs a loopback test on it. From a direct non-loopback address `/mcp`, the update routes and `/runtime` refuse. B13's routes are in the walk.

#### E4b Presence is not loopback: the person-only check
- **When:** M2 (can be built beside M1; lands first in M2) · **Size:** L · **Needs:** A3 · **Proof:** auto
- **Change:** Today the loopback proof and the presence proof mint the same caller. Add one fact to the caller: proved by the presence token. Only the presence proof sets it. A turn, agent, app or tool acting for the person drops it. One caller method and one endpoint filter read it: the check.
  - **Convert now:** the confirmation answer gate, the gate that lets a caller skip an MCP tool confirmation, and the existing `PersonOnly` attribute in its three enforcement places. Audit its 14 marks in 7 contract files: list the effect on a local agent; remove none. The owner lifts marks later from that record (Decision 1.13).
  - **Later callers, and no others:** tool approval (C-A1); pairing window and confirm (E7, E7a); peer scopes and revoke (E7, E8, E7a); bundle import consent, publisher trust included (G7); secret prompt (C-S1a); archive export with vault secrets and starting a restore (A12b); backup target, the switch that sends secrets, a send while it is on, deleting a remote backup and, on a host, read permission for another device (H1a, H3); publishing to a shelf (G11); finishing setup and changing folder access (S9, Decision 1.13). Ordinary: mesh switch, "Back up now" and the daily backup while that switch is off, listing and checking backups. On a shared box every command still sends the token (E7a).
  - **Offline command:** a library call, no kernel needed, that accepts only the operating-system user who owns the home's owner-only files.
  - **Headless:** with `IntoChatOS:Security:PresenceTokenFile` set to `run/presence` under the home, the kernel writes an owner-only file and registers the presence proof. With that key set, treat an unset posture as `Open`. Without it start still fails, as today, so a server that forgot its posture never opens up.
  - **Unchanged:** `IsPersonInPerson`, `CanInvokePersonOnly`, kernel and module calls, and `Secured` posture, where the signed-in owner counts as in person.
- **Files:** `sdk/IntoChat.Sdk.Identity/Access/Caller.cs`, `sdk/IntoChat.Sdk.Identity/Access/CallerAuthority.cs`, the code that carries the caller across grain calls, which must carry the new fact (`OrleansCallerAmbient.cs` and `HostAmbientContext.cs` in the same folder, `software/microsoft/orleans/OrleansAotPreservation.cs`, `software/microsoft/orleans/Serialization/HostIdentitySurrogates.cs`), `os/IntoChat.OS/Custody/Identity/Edge/EdgeProofs.cs`, `os/IntoChat.OS/Custody/Identity/Accounts/IdentityAuthenticationHosting.cs`, `os/IntoChat.OS/Custody/Identity/Accounts/IdentityHosting.cs` (line 46 rejects an unset posture), `BasicCredential.cs` (same folder; ignores the token unless posture is `Open`), `os/IntoChat.OS/Boot/RuntimeShutdownEndpoints.cs` (the filter), `software/intochat/ui/Internal/Shell/Shared/ShellPresenceGate.cs`, `os/IntoChat.OS/Provisioning/Mcp/Tools/McpConfirmationGate.cs`, `os/IntoChat.OS/Access/AccessQuery.cs`, `os/IntoChat.OS/Access/CallPolicy.cs`, `software/microsoft/orleans/Filters/SiloAccessCallFilter.cs`, `sdk/IntoChat.Sdk.Cloud/Boot/` (library call, beside `PresenceFile.cs`), `tests/IntoChat.Tests.Integration/Security/`, `tests/IntoChat.Architecture.Tests.Unit/`
- **Done when:**
  - A request with the token passes. In Open posture a loopback request without it still works on ordinary routes and fails the check. So do an MCP tool call from a loopback agent, a turn on the owner's behalf, and the Assistant's screen tool.
  - A confirmation answer without the token is refused; with it, accepted. A tool set to ask for confirmation now asks when a loopback agent calls it; the affected tools are recorded.
  - A bare kernel with a home, the key set and no posture writes an owner-only presence file; the check accepts its token and refuses without it.
  - A marked member is refused without the token in each of the three enforcement places and admitted with it. The 14-mark audit is recorded.
  - The library call accepts the owner with no kernel running, and refuses when the files belong to another user (a person runs the refusal once if CI cannot switch users).
  - A checked-in list names the handlers that must call the check; an architecture test fails when one does not. Each later step adds its handler. D6a, G3 and G6 get the check through the attribute. C-A1 proves that an outside MCP agent's approval answer is refused, and E's lane reviews C-A1's change that marks chat as an owner surface.
  - `tests/IntoChat.Tests.Integration/Security/McpOwnerStandingAndBrainRouteFacts.cs` is unchanged, or each change has a recorded reason.

#### E5 Delete the envelope protocol and the port 7443 tier; keep one envelope route for own devices
- **When:** M3 · **Size:** M · **Needs:** E4, E4a, G4a · **Proof:** auto
- **Change:**
  - **Keep** `POST /mesh/v1/envelopes` under the internal scope `mesh.envelope` (rename the constant `mesh.envelope.relay`), held only by an own device. Drop its certificate and grant check. `IrohMeshTransport.TryDeliverDirectAsync` finds an own device that speaks for the target brain, posts through the tunnel and returns the real reply envelope. It mints no grant.
  - **Leave closed** the five shard and manifest routes: declare no scope and leave their certificate and grant check (`MeshEndpointFilters.cs`, `PinnedPeerCertificateTools.cs`). H1 rewires them.
  - **Delete** what is left of `intochat/envelope/1`; `ic_net_send_envelope`, `ic_net_recv_envelope`, `SendWireFrame`, `TryDequeueInboundFrame`, the drain method, `IrohEnvelopeFrame` and the tier guess from address text; `MeshKestrelExtensions`, `UseMeshPortIsolation`, the mesh client's self-signed certificate and its mTLS egress registration in `MeshSoftware.cs` (the public types `MeshPeerOptions` and `MeshEgress` in `sdk/IntoChat.Sdk.Connectors` stay); options `MeshPort`, `Tls13Only`, `BindAddress`, `PreferIrohQuic`; the 7443 endpoint, environment keys, "Direct mTLS Port" fields, error and screen text; the mock WireGuard values; the unused Dart `intochat_net` bridge and its test. Replace the "simulated NAT" spec with a plain two-node spec.
  - **Mark obsolete:** `HostMeshTunnelMode` with `DirectTls7443`, `HostMeshPeerRoute`, `HostMeshTunnelStatus`, the WireGuard members of `IMeshSettingsPort`, `MeshPeerTarget.WireGuardPublicKeyBase64` and `WireGuardEndpointHint`.
- **Files:** `software/intochat/mesh/Runtime/Mesh/Transport/`, `software/intochat/mesh/MeshSoftware.cs`, `software/intochat/mesh/Contracts/MeshOptions.cs`, `software/intochat/mesh/Runtime/Mesh/KernelMeshSettingsPort.cs`, `software/intochat/mesh/Specs/IrohNatTraversalAndRelayFallback*`, `software/intochat/mesh/Specs/PeerTrustAndRevocation.feature`, `software/intochat/mesh/package.manifest.json` (generated), `software/intochat/mesh/Runtime/Mesh/README.md`, `native/intochat_net/`, `os/IntoChat.OS/Custody/Host/Mesh/MeshKestrelExtensions.cs` (delete), `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs`, `os/IntoChat.OS/Bus/Relay/BrainRelayTransportHosting.cs` (text only; the send order direct, then cloud relay, stays), `sdk/IntoChat.Sdk.Identity/Mesh/CapabilityGrantVerifier.cs`, `sdk/IntoChat.Sdk.Cloud/Mesh/IMeshSettingsPort.cs`, `sdk/IntoChat.Sdk.Cloud/Mesh/IMesh.cs`, `tools/IntoChat.Aspire/AppHost/Hosting/AspireSoftwareProjector.cs` and its caller `tools/IntoChat.Aspire/AppHost/Hosting/Composition/FluentCockpitHostingExtensions.cs`, `ui/macos/Runner/MainFlutterWindow.swift`, `ui/macos/Runner/MenuBarController.swift` (through B), `ui/lib/runtime/transport/intochat_net_bridge*.dart`, `ui/test/runtime/intochat_net_bridge_test.dart`, the pinned architecture test
- **Done when:**
  - On two kernels seeded as each other's own device, a posted envelope returns the receiver's sealed reply and a 5 MiB envelope round-trips. If this cannot be set up before E7, the refusal tests are the proof; record that.
  - The envelope route refuses, one test each: another person; a shared box; a peer with every scope except `mesh.envelope`; a direct loopback caller. It reads no certificate and no grant.
  - Each of the five shard and manifest routes refuses a tunnel peer that holds every scope, and a direct caller.
  - `git grep 7443` outside `docs` returns only the obsolete enum member in `sdk/IntoChat.Sdk.Cloud/Mesh/IMeshSettingsPort.cs`. `git grep 'mesh.envelope.relay'` outside `docs` returns nothing. The header and interop declare no envelope function.
  - The Release build has no obsolete-use warning. Architecture tests, mesh specs, and Flutter analyse and test pass.

#### E6 LAN discovery and a measured path status
- **When:** M3 · **Size:** M · **Needs:** E3, B8 (part 5) · **Proof:** auto + Mac screen + second machine
- **Change:** Add the crate `iroh-mdns-address-lookup` (0.6.1 was the version read; not yet compiled with iroh 1.7) so paired devices find each other by node id. Add the option `LanDiscovery`, on by default when mesh is on. Dial with the full address from the peer record (node id, relay address, last known direct addresses) and save the addresses that worked back to it. Per peer, report the path iroh measured (direct, relayed, none) and its round-trip time from `Connection::paths()`, and feed the telemetry counters `MeshConnectionPath` and `MeshQuicRttMs`. Do not use `net_report`; it is unstable. Tell iroh when the OS reports a network change. On macOS show "local network access is off for IntoChat" when the OS returns that error on a LAN send, separate from "peer offline". B8 adds the usage text. Add a Windows note on allowing inbound UDP on the kernel's fixed port; there is no installer rule.
- **Files:** `native/intochat_net/Cargo.toml`, `native/intochat_net/deny.toml`, `native/intochat_net/src/iroh_node.rs`, `software/intochat/mesh/Contracts/MeshOptions.cs`, `software/intochat/mesh/Runtime/Mesh/Transport/IrohNodeHost.cs`, the status service from E3, `docs/guides/getting-started.md`
- **Done when:** Two machines on one LAN with no relay connect with no typed address, reconnect after one gets a new DHCP address, and status says direct (person). Status and telemetry carry the same measured path and round-trip time. On a Mac the first start with mesh on shows the local network prompt; when denied, status says access is off and not that the peer is offline (person). Mesh off sends no mDNS traffic. `cargo deny` passes. The Windows note exists.

#### E6a Relay modes and a relay recipe (optional)
- **When:** M3 · **Size:** M · **Needs:** E3, E6, C-S1a (Decision 1.14) · **Proof:** auto + second machine + credentials
- **Change:** Without this step, sharing works on the LAN only and the third-party VPN stays for remote use. E11's hotspot run then cannot pass, so F15a cannot start. Add `RelayMode` with default Off.
  - **Off:** `Minimal` preset, relay disabled, mDNS only; no packet goes to an outside service.
  - **Custom:** `Minimal` preset, `RelayMode::Custom` with `IrohRelayUrl` and a token. The token is a vault reference that a person enters through the secret prompt.
  - **Public:** `presets::N0`, an explicit opt-in. Its switch says these relays are for development use and that node ids are published to n0's DNS.

  Report relay state and error from `Endpoint::home_relay_status()`. Add `eng/relay`: a config file, a unit file and a README covering TCP 80 and 443, UDP 7842, the shared token and `/healthz`. Pin the relay server to the client's iroh version (1.7). The README says the owner holds the token, and that it is changed on the relay first and then on each install.
- **Files:** `native/intochat_net/src/iroh_node.rs`, `software/intochat/mesh/Contracts/MeshOptions.cs`, `software/intochat/mesh/Runtime/Mesh/Transport/IrohNodeHost.cs`, `eng/relay/` (new)
- **Done when:** With UDP between two machines blocked and a Custom relay set, status says relayed and a request passes the tunnel (CI form in E11; the two-machine form needs a person). A wrong address or rejected token shows its reason within 10 seconds. A Rust test shows Off has no relay and no lookup other than mDNS. Public is off until a person switches it on, with the text above. A person deploys `eng/relay` on a server with a DNS name and `/healthz` answers.

#### E7 Real pairing: show a code, paste a code, both sides keep a record
- **When:** M3 · **Size:** L · **Needs:** E2, E2a, E4, E4b, E5, E6 (measured path), C-S1, C-A3c, D1, B1 (Decision 1.15) · **Proof:** auto + second machine
- **Change:**
  - **Code:** `intochat://pair/v2?...` carries the signed device card, relay and direct addresses, optional brain id and public keys, a 16-byte secret and a 10-minute expiry. Single use. No QR code or confirmation number.
  - **Flow:** B shows a code and picks what A will be (own device or another person); this opens B's pairing window until use, expiry or cancel. A pastes it and picks what B will be; a shared-box card gives no choice. A dials with a proof made from the secret. An unpaired node reaches only `POST /mesh/v1/pairing/hello`, only during a window; a small fixed number of attempts per window and node id closes it. Both check the card signature and its node id against the handshake's (B also the proof), then write peer records. Pin brain keys only for an own device.
  - **Screen "Devices":** device list, pair dialog ("Show my code" with Copy, "Enter a code"), remove, mesh switch; only real data. Secret in memory only, new state key, native calls off the grain's thread, a small poller for path data.
  - **Person-only, and no others:** show a code, enter a code, change scopes, revoke. Each handler calls E4b; each control carries the C-S1 mark. The mesh switch is ordinary; showing or entering the first code turns it on and saves it.
  - **Settings** gets one "Pair a device" row, in the General pane. It shows a code from the same mint, through the same handler check and with the same mark. Settings builds no code of its own. Mark `SovereignPeerCard` obsolete.
- **Files:** `software/intochat/mesh/Contracts/`, `software/intochat/mesh/Runtime/Mesh/Pairing/` (new), `software/intochat/mesh/Internal/DevicesScreen.cs` (new), `software/intochat/mesh/Runtime/Mesh/KernelMeshSettingsPort.cs`, `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs`, `native/intochat_net/src/tunnel.rs`, `software/intochat/settings/Internal/SettingsScreen.cs`, `software/intochat/settings/Internal/Panes/GeneralSettingsScreen.cs`, `software/intochat/settings/Specs/`, `sdk/IntoChat.Sdk.Cloud/Mesh/SovereignPeerInviteUri.cs`, `software/intochat/mesh/Specs/`, the picture fixture in B1's folder (names "Device A", "Device B"). Screen groups, layout, wording and the two read-only tools `mesh_list` and `mesh_read` come from the Mesh Devices card.
- **Done when:**
  - On two machines each screen lists the other by display name with measured path and last-seen time (person). The same flow runs in CI on two kernels.
  - After both restart with memory grain storage they are still paired and connected.
  - Expired, reused and altered codes are refused, one test each; so is a card whose node id differs from the handshake's.
  - With no window an unpaired node is refused in Rust and the log shows no connection. With a window it reaches only the hello route. Failed attempts close the window.
  - A shared-box card is recorded as a shared box whatever the pasting side asks for.
  - A never-paired desktop has mesh off and no UDP socket; after pairing mesh is on, also after a restart.
  - The secret is not in stored screen state. Revoke closes the other side's open stream within 2 seconds and the row shows it on the next refresh.
  - Specs: the screen renders only real data; the Assistant's screen tool cannot use the four person-only controls; each of the four handlers refuses a loopback caller without the token.
  - The "Pair a device" row in Settings produces the same kind of code, and a second install pairs with it. The fixture is in the picture loop and the screen declares `Ready`.

#### E7a Headless pairing and peer management for a shared box
- **When:** M3 · **Size:** M · **Needs:** E7, E4b, E8 (for `mesh scopes`), F18 (for the cluster proof) · **Proof:** auto + cluster
- **Change:** Add kernel subcommands, in the pattern of the existing `skill` subcommand, that talk to the running kernel on the same box: `mesh pair` (print a code), `mesh peers` (device id, name, relationship, scopes, limits, path, last seen), `mesh scopes` (turn a scope on or off for a device, with its limit), `mesh revoke`, `mesh status`. A code from `mesh pair` always marks this kernel as a shared box. On the box the joiner is recorded as another person with no share. There is no "own device" option. Pair, scope changes and revoke are person-only: the command runs as the kernel's operating-system user (the service user on the cluster), reads the token from the presence file and sends it, and the handlers call E4b's check. Every admin route needs the token, listing and status included; the command sends it. No admin route is trusted by address, and a tunnel connection never passes. Changes apply without a restart. Log each successful pairing with the peer's name and device id. F documents the commands in `eng/spark/README.md` (F18).
- **Files:** `os/IntoChat.Kernel/Program.cs`, `os/IntoChat.Kernel/Hosting/` (new subcommand, beside `SkillCliCommand.cs`), `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs` (local admin routes), `software/intochat/mesh/Runtime/Mesh/Pairing/`
- **Done when:** On two kernels, one with no screen, no posture and the presence file key set: `mesh pair` prints a code; the other pastes it and records a shared box; `mesh peers` lists the peer as another person with no share; `mesh scopes` turns `compute.infer` on and a request needing it returns 200; `mesh revoke` closes the open stream within 2 seconds; all without a restart. Admin routes refuse calls without the token, loopback included, and every tunnel call. A test over the options shows no own-device choice. On the real cluster a person pairs a Mac this way and the log names it.

#### E8 Scopes and limits per peer, and revocation
- **When:** M3 · **Size:** M · **Needs:** E7, E4b (Decision 1.15) · **Proof:** auto
- **Change:** Define the scope list once, in `MeshScopes`. All have a requests-per-minute limit.

  | Scope | Guards | Own device | Shared box | Another person |
  | :--- | :--- | :--- | :--- | :--- |
  | `compute.infer` | Gateway routes F15 declares | On | Never | Off until switched on |
  | `compute.voice` | Voice route (F15) | On | Never | Off until switched on |
  | `compute.image` | Image route (F15) | On | Never | Off until switched on |
  | `storage.backup` | Routes H1 rewires | On | Never | Off until switched on |
  | `knowledge.read` | Shelf routes (G11) | On | Never | Off until switched on |
  | `mesh.envelope` | `POST /mesh/v1/envelopes` | On, never shown | Never | Never |

  `storage.backup` also has a byte quota (default `MeshOptions.MaxHostedBytesPerPeer`), which H1 enforces, and a higher request limit than compute. Show a switch only for a scope a loaded package registered as enforced; none on a shared-box row. Turning a scope off closes that peer's open streams. Revoke removes the record, pushes the new paired set to Rust and closes only that peer's connections; it no longer raises the brain-wide epoch. Changing scopes is person-only (E4b); reading is not. Delete `mesh.owner.edge`. If H is cut, also remove grant reading from the five shard and manifest handlers, `mesh.shard.rw`, `mesh.shard.read` and the revocation epoch check; those routes stay closed. Otherwise H1 does this.
- **Files:** `sdk/IntoChat.Sdk.Identity/Mesh/` (scope list, registration, `CapabilityGrantVerifier.cs`), `sdk/IntoChat.Sdk.Cloud/Mesh/IMesh.cs` (additive only), `software/intochat/mesh/Runtime/Mesh/Neurons/MeshNeuron.cs`, `os/IntoChat.OS/Custody/Host/Mesh/MeshIngress.cs`, the Devices screen
- **Done when (two kernels):**
  - Another person and a shared box each get 403 on every scoped route. Writing any scope to a shared box, `mesh.envelope` to anyone but an own device, or an unknown scope name (the two shard names count as unknown) is refused.
  - `compute.infer` on gives 200; request N+1 in a minute gives 429; off gives 403 and closes an open stream.
  - Revoke closes the stream within 2 seconds, and a new tunnel is refused in Rust. With three peers, the other two are unaffected.
  - An own device reaches every scope a loaded package enforces.
  - The record keeps the byte quota and the higher request limit for `storage.backup`.
  - A spec shows a switch only for registered scopes, none on a shared box, and limits as stored.
  - A change or revoke without the presence token is refused. No renewal or expiry code exists. `git grep 'mesh.owner.edge'` outside `docs` returns nothing.
  - If H is cut: the two shard names are gone outside `docs`, and the five routes still refuse everyone.

#### E9 Consumer proof: chat with the cluster by device id, through the tunnel
- **When:** M3 · **Size:** M · **Needs:** E8, E7a, E6 (measured path), F15 part 1 · **Proof:** auto + cluster + Mac screen
- **Change:** Add the cluster kernel's device id to the stored cluster record. When it is set, the assistant's cluster discovery and its chat client use `IMeshTunnel` for that device, and no address is saved for a paired cluster. F keeps the UDP path for machines that are not paired yet. Land in this order: F15's first part (scope declarations on the gateway routes, and registration of the three compute scopes), then E9, then the rest of F15. E9 and F15 both edit `SparkClusterStore.cs`, E9 first. Add `mesh doctor`, a command and a route: device id, node id, relay state, and per peer the path and round-trip time. It has no throughput figure. The mesh package registers no compute scope; F15 does, in host mode. Do not edit `NvidiaSparkEndpoints.cs`.
- **Files:** `sdk/IntoChat.Sdk.AI/Registry/SparkClusterStore.cs`, `software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs` and the cluster chat client beside it, `software/intochat/mesh/Runtime/Mesh/`, `os/IntoChat.Kernel/Hosting/` (the command, beside E7a's) and `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs` (the route, token needed as in E7a)
- **Done when:** In CI, with one kernel in host mode before a stub model server, a streamed chat completion through the tunnel returns chunk by chunk, and the host log shows a tunnel connection from the caller's device id; a peer without `compute.infer` gets 403. On a Mac paired with the real cluster, with no LAN address stored, the cluster snapshot is reachable and lists its models, and one chat turn streams through the tunnel (person). The stored file for a paired cluster holds a device id and no address (test). An unpaired machine is refused on the tunnel path in Rust; its direct LAN access stays until F15a. `mesh doctor` prints path and round-trip time.

#### E10 Review A10: the native library in every package and in the kernel tarball
- **When:** M1 · **Size:** S · **Needs:** A10 (review it, close together), F2 (glibc version) · **Proof:** auto
- **Change:** Review only; A10 does the build. Review every Rust change, including the Rust source change in the open Rust CI pull request that A5 hands over. Check A10 against this list:
  - `intochat_net` built for macOS arm64, Windows x64, Linux x64 and Linux arm64;
  - present in the desktop packages and in the linux-arm64 kernel tarball job;
  - the arm64 build needs a glibc no newer than the cluster head box's, as recorded by F2;
  - staged into the kernel's own folder (`runtime/os`, not `runtime/bin`), or one import resolver added;
  - the release fails when the library is missing;
  - the mesh project copies from the staged folder per runtime identifier, not from a developer build folder;
  - `cargo deny` and `cargo test` run in CI on every target with a runner.

  No separate signing task is needed. The status check on packaged builds belongs to E3.
- **Files:** none of its own; read `tools/IntoChat.Release/Distribution/OsBundleStage.cs`, `.github/workflows/_release-packages.yaml`
- **Done when:** The review is recorded, and each requirement is marked met or named as open. Nothing here waits for E3 or A11.

#### E11 Tests across a real NAT and two machines
- **When:** M4 · **Size:** L · **Needs:** E6, E6a (relay cases and hotspot run), E7, E8, E9 · **Proof:** auto + second machine + cluster
- **Change:** Three layers.
  - **(a)** The full suite on the two-kernel harness: pair through the routes, then HTTP, SSE, WebSocket, an envelope call between two own devices, a scope change, revoke, restart.
  - **(b)** (optional, first to cut in this step) A Linux CI job with network namespaces: one public namespace running `iroh-relay --dev`, two clients each behind its own masquerading NAT. Case 1, ordinary NAT: the path ends up direct. Case 2, direct UDP dropped: relayed, and the tunnel still carries a request. Case 3, relay stopped: status says unreachable with the reason. Also a Rust test with IP transports removed on one node, which proves the relay path without root.
  - **(c)** A written two-machine checklist run with `mesh doctor`: a Mac and the cluster on the LAN; then the Mac on a phone hotspot with the cluster at home. Save path, round-trip time, one streamed chat completion and a 10-minute voice-style stream, with no addresses or names.

  Part (c) with saved results is the condition for F15a. Until then the third-party VPN range stays a visible entry in the site configuration (R11). If E6a is cut, the hotspot run cannot pass and F15a does not start.
- **Files:** `tests/IntoChat.Tests.E2E/Kernel/`, `native/intochat_net/src/tunnel.rs` (tests), `eng/mesh/netns-nat-test.sh` (new), `eng/mesh/two-machine-checklist.md` (new) and a results file, `.github/workflows/_ci-dotnet.yaml`
- **Done when:** CI shows the suite. If (b) is built, CI also shows its three cases on a runner with real network namespaces; a loopback-only runner does not count. Without E6a the results file says the hotspot run is missing, and F15a does not start. The checked-in results show a direct path on the LAN, and a hotspot path that carried a streamed chat completion, with numbers.

#### E12 Stop honouring Allow-LAN
- **When:** M3 · **Size:** S · **Needs:** A14 · **Proof:** auto
- **Change:** No screen shows an Allow-LAN switch, but the kernel boot manifest still carries the value. When it is true the kernel binds every interface and takes posture `Paired`, while the posture type has only `Open` and `Secured`. Make the manifest always give posture `Open` and a `127.0.0.1` address, and ignore a stored true value. Add no switch. `DeviceConsentNeuron` no longer accepts the key `allow-lan-mobile`, but the fields in its saved state and its signal stay (A6b). A14 removes the Swift launcher, the only reader of `INTOCHATOS_ALLOW_LAN` and `run/desktop.network.json`, so this step changes no Swift file. Nothing replaces Allow-LAN: a desktop attached to a kernel on another machine is a non-goal. Keep the shape of the `KernelBootManifest` record; it is a wire type.
- **Files:** `sdk/IntoChat.Sdk.Cloud/Boot/KernelBootManifest.cs:13-18,80`, `os/IntoChat.OS/Boot/KernelBootstrapHosting.cs:51-60`, the consent key `allow-lan-mobile` in `sdk/IntoChat.Sdk.Identity/Devices/IDeviceAuthority.cs` and `os/IntoChat.OS/Custody/Identity/Devices/DeviceConsentNeuron.cs`
- **Done when:** With a stored Allow-LAN value of true, or the environment variable set, the kernel starts, binds loopback only and reports posture `Open`. No screen offers the switch. A test covers the manifest value.

### F. Spark inference

Turn the two GB10 boxes into one shared inference service that a team of two to five can rely on. The gateway says what is really loaded, every request has a caller, slots are shared fairly across chat, image and voice, and speed changes only through recorded trials. The services, models and settings are described in the repository well enough to follow. No speed figure is promised.

**Rules for this workstream:**

- **Where it runs.** The gateway is the package `software/nvidia/spark`, inside the one kernel on the head node. The worker node runs engines and no kernel. The cluster is one IntoChat device. No supervisor, no self-update, no Postgres on it (R1, R13). Nothing changes in `framework/src`.
- **Branch.** Code lands on `mac-optimizations` (R16). "Adopted" trial flags are the compose defaults on this branch.
- **Shared files.** Each list is the landing order; the later step builds on the earlier one.
  - Spark package (`NvidiaSparkEndpoints.cs`, `NvidiaSparkClusterService.cs`, `NvidiaSparkJsonContext.cs`, `NvidiaSparkFacts.cs`): F1a, F1, F7, F6, F8, F9, F11, F3, F12, F16, F13, F3a, F15, F15a. `NvidiaSparkOptions.cs`: F16 before F13.
  - Assistant model files (`ModelRegistry.cs`, `ProviderHttpClients.cs`, `AssistantOptions.cs`, `AssistantSoftware.cs`): C-A7a, F7, F6, F10, S3, S4, F11a, F12a, F14, E9, F15. `TurnPipeline.cs`: C-A3b, then F12a. `SparkClusterStore.cs`: F10, E9, F15, F15a.
  - Settings package: F10 comes after C-S2, E2's display-name row and A6a, and before C-S6.
  - F does not edit the Devices screen (E7). Document corrections go to A15, except the benchmark report, which F5 rewrites.
- **Wire changes are additive.** Existing true-or-false status fields keep the meaning "can serve". Errors use the OpenAI error shape.
- **Names.** A caller is the device id and display name from E2. The brain id is never sent or read (R2). Before pairing a name is a label and proves nothing.
- **No private data.** No result file, report, unit or compose file holds a secret, address, host name, user name or home path. The cluster keeps no prompt text and no log of single requests (R10).
- **Raw results.** One folder per run, `docs/reports/spark-results/<date>-<id>/`, committed: `config.json`, `runs.jsonl` (one line per request), `engine-before.json`, `engine-after.json`, `memory.jsonl`, `summary.md` (generated from `runs.jsonl` alone). Never store the rendered compose file or the env file. A figure with no folder behind it is not reported.
- **On the boxes.** One named person with shell access does every step there (Decision 1.21). An engine restart stops chat for minutes, so use a quiet window.
- **Trial rules (F3 to F5).**
  - One env file per trial under `eng/spark/trials/` changes exactly one variable from `adopted.env`. Engines restart only through `eng/spark/restart-engine.sh`, and only when the status shows nobody active.
  - Run the full F1 matrix each time. Repeat the baseline at the end of each trial day. If it differs by more than 5% in median single-stream tokens per second, mark and repeat that day.
  - Mark a cell "contended" and leave it out if another caller was active during it or in the ten minutes before it.
  - Read each engine flag in the engine's own help text on the day it is used.
- **Revert a trial at once on:** an out-of-memory kill; memory pressure "full" above zero for 30 s; swap-in during decoding; any 5xx in a cell; a tool call that does not parse; a failed quality check.
- **Abandon a branch** when acceptance is under 20% on both prose and code with the draft weights confirmed loaded, or the single-stream gain is under 10%. Stop adding tokens when the gain over the previous trial is under 3% or the four-stream total drops by more than 5%.
- **Adopt only if all hold:** median single-stream tokens per second at least 10% above the baseline; four-stream total no worse than 5% below it; median cold time to first token no worse than 20% above it; the quality check is met; the memory rule is met. All trials together stop after one week of trial days unless the owner extends it.
- **Quality check.** 25 tasks at temperature 0, committed next to the bench prompts, each with a rule a program checks: ten tool calls (parses, expected function, arguments fit the schema and expected values), ten questions with one answer matched by a fixed pattern, five code edits with one fixed rule each. The baseline runs the set three times; the floor is its lowest pass count. A trial passes at no more than one below the floor with no tool-call parse failure.
- **Memory rule.** The reserve is the free-memory level F3 measures per node, below which an on-demand start failed or swap-in appeared. No flat figure. The gateway checks it only when it starts an on-demand backend, and only on that backend's node. A trial meets the rule when free memory stays above the level on each node for the whole matrix, and a Muse start and one 512 by 512 image both complete straight after it with voice in the state F3 settles.

#### F2 Preflight: record what runs on the boxes, pin both images
- **When:** M0 · **Size:** S · **Needs:** shell access to both boxes · **Proof:** cluster
- **Change:** Do this first. Run read-only commands and commit the scrubbed output as the first result folder. Record: the engine image digest on each box and the llama.cpp image digest on the head node, compared with the public tag; the engine version and its help text for the speculative and per-request metric flags; whether the build accepts `mtp`, `deepseek_mtp` and `dspark`, checked by loading the engine's config class in a throwaway container on the head node (no engine restart; the worker has too little free memory); the checkpoint's `config.json` (MTP layers, dspark block), count and type of `mtp.*` tensors, source repository and revision; the variable names, never values, of the env file compose reads; the installed unit names, voice included; free memory, swap size and swappiness on both nodes; the head node's glibc version and CPU features, which A10 uses as its floor. Also record whether the voice service runs. Then pin both images by sha256 digest in both compose files.
- **Files:** `docs/reports/spark-results/<date>-T0-preflight/`, `eng/spark/docker-compose.pgx1.yml`, `eng/spark/docker-compose.pgx2.yml`
- **Done when:** The folder is committed and answers each item in one line, including whether the two boxes match and yes or no per method. Both compose files name every image by digest. The folder holds nothing private.

#### F1a Seams and a test host for the Spark package
- **When:** M0 · **Size:** M · **Needs:** none · **Proof:** auto
- **Change:** Put three things behind small interfaces: a process runner, a node memory reader (local, and the worker over ssh) and a file probe. Make the voice session gate in `NvidiaSparkPersonaPlexBridge` an instance in place of the static field. Add a test host that maps the package's routes, with fake engines behind the named HTTP client and a fake clock. No behaviour changes.
- **Files:** new `software/nvidia/spark/Internal/SparkHostSeams.cs`; `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs`, `software/nvidia/spark/Internal/NvidiaSparkPersonaPlexBridge.cs`, `software/nvidia/spark/NvidiaSparkSoftware.cs`; new test host and facts in `software/nvidia/spark/Specs/`
- **Done when:** The six existing facts remain with the same meaning. A new fact calls `/cluster/health` on the test host and gets the fake numbers back. A fact shows that no test starts a process, reads `/proc` or calls a real engine. `Process.Start` appears only in the real runner.

#### F1 Bench tool, prompts and result format
- **When:** M1 · **Size:** L · **Needs:** F1a; F2a for the check on the box, which comes last · **Proof:** auto, cluster
- **Change:** Land the code first. F2a then installs it on the head node, and the check on the box closes the step. Write a file-based C# app in the style of `intochat.cs`. No Python. Matrix: five prompt kinds (short prose, long prose of about 6,000 tokens, code writing, code editing, a tool call) at 1, 2 and 4 streams; one warm-up and five measured runs per cell; at most 512 output tokens; a fixed seed; streaming with usage. Two passes: temperature 0, and the sampling settings the desktop's chat turn sends (read the turn pipeline; if it sends none, send none). Start each measured prompt with a fresh random marker, because prefix caching is on. Report one cached long-prompt run separately. No random-token prompts. Record per request: time to first token, completion tokens from the usage block, decode tokens per second (tokens over wall time less time to first token), wall tokens per second, status. Include the 25 quality tasks. The engine listens on loopback only, so the gateway gains additive fields: an engine block from the engine's metrics page (drafts, draft tokens, accepted tokens, verified tokens, running and waiting requests, KV cache use), swap rates and memory pressure per node, image digest, engine version. The tool reads them and the status before and after each cell and marks contended cells. `config.json` keys are fixed: trial id, flags, image digests, engine version, commit, bench version, sampling settings. After F11 the tool sends the label `bench`. The matrix never bypasses the queue. One separate pass runs on the head node straight at the engine over loopback, in a quiet window, to tell engine time from gateway time. It is reported apart and never used to choose a setup.
- **Files:** new `eng/spark/bench/bench.cs`, `eng/spark/bench/prompts/`, `eng/spark/bench/quality/`, `docs/reports/spark-results/README.md`; `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs`, `NvidiaSparkClusterService.cs`, `NvidiaSparkJsonContext.cs` (same folder); `software/nvidia/spark/Specs/NvidiaSparkFacts.cs`
- **Done when:** Facts: a recorded Prometheus sample parses into the engine block; a compose text holding a token and an address leaves neither in `config.json`; `summary.md` regenerates identically from a recorded `runs.jsonl` and keeps the engine pass in its own table. On the LAN after F2a: two baseline runs in a row differ by under 5% in median single-stream tokens per second. If not, the cause is found before any trial.

#### F2a Interim way to put a gateway build on the head node
- **When:** M1 · **Size:** S · **Needs:** F2, F1's code · **Proof:** cluster
- **Change:** Write a short procedure, the section "Interim deploy" in a new runbook. Publish a self-contained linux-arm64 kernel from a named commit on the working branch with the release job's own publish line (`.github/workflows/_release-packages.yaml`). Copy it to the head node into a folder named by version. Keep the previous folder. Copy the gateway's home before the first build that holds A7a, E2 or A6; going back past that build also means putting the copy back. Switch, restart the unit, check `/cluster/health`. Roll back by switching back. Say that a person with shell access runs it after a gateway change is committed, and that the commit in use is written down each time. F18's update script replaces this procedure later.
- **Files:** new `eng/spark/README.md`
- **Done when:** A person follows the section once and the health route on the head node shows the fields F1 added. They roll back and forward once. The deployed commit is noted in the results folder.

#### F6 One model table
- **When:** M1 · **Size:** M · **Needs:** F1a; after C-A7a and F7 (same files) · **Proof:** auto
- **Change:** One table maps id and aliases to backend, capabilities, context length and label. Model list, routing, output clamp and the accelerator's `Supports` read it. It holds every id the desktop can send, including `intochat/auto` and the fallback ids in `IntoChatClusterDiscovery.cs`. Stop that fallback from sending the option default `gemini-2.5-pro`. Unknown id: 404 with the valid ids. Image with an explicit non-vision id: 400 naming `intochat/vision`. Both rules start after a compatibility period (a setting, one week from first deploy); until then route as today, log and flag. An image with `intochat/auto` goes to Muse; a response header and the metrics row say so. Read context length from the engines at status refresh, options as fallback (DeepSeek 12,288, Muse 8,192); the model list returns it, with each model's maximum output tokens. On the desktop the context length goes into the label and the route's `MaxContextTokens`, and both figures are readable by model id for C-A9. `ResolveAsync` must stop raising the context length to 16,384 for cluster models. A prompt that cannot fit gets 400 with the limit and never reaches the engine. When the output clamp shortens a reply, a response header says so and the metrics count it. Model labels name no box and no hardware.
- **Files:** new `software/nvidia/spark/Internal/SparkModelCatalog.cs`; `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs`, `NvidiaSparkClusterService.cs`, `NvidiaSparkAccelerator.cs`, `NvidiaSparkJsonContext.cs` (same folder); `software/nvidia/spark/NvidiaSparkOptions.cs`; `software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs`; `software/intochat/assistant/Internal/ModelRegistry.cs`; `software/intochat/assistant/Specs/ModelFabricAndSparkRoutingFacts.cs`; `software/intochat/assistant/Contracts/AssistantOptions.cs` (the model defaults)
- **Done when:** Gateway facts cover each rule above during and after the period, and both clamps (Muse 8,192; DeepSeek the value the fake engine reports). The model list gives each model's maximum output. A shortened reply carries the header and is counted; a reply that ends by itself is not. Desktop facts: the mode list and the route's context value show the reported size; in the default mode the cluster route is still chosen for a default turn at 12,288. No "1M", box name or hardware name remains in the cluster mode labels; the SDK model cards are unchanged.

#### F7 Truthful status and a responder that answers at once
- **When:** M1 · **Size:** M · **Needs:** F1a; after C-A7a (`ModelRegistry.cs`) · **Proof:** auto, cluster
- **Change:** Add a status cache refreshed in the background every few seconds: engine probes, worker memory, context lengths, image digests, engine version, gateway version. `/cluster/health`, `/v1/models`, the UDP beacon and a new `/cluster/status` route read only the cache. No request or datagram starts a probe. Each backend has one state: loaded, on demand, starting, down, not configured. The summary is a sentence, for example "DeepSeek loaded, Muse on demand, voice loaded, images on demand". The status is "ok" only when the chat engine is loaded. The image state checks that the tool and its model exist where the job runs. Delete the fixed text about two boxes. The UDP responder answers from the cache, catches errors per datagram, and binds again with back-off after a socket failure. Build every URL in an answer from the configured public host. Never copy the caller's Host header into one, and delete the socket to `8.8.8.8` that guesses an address (`NvidiaSparkClusterService.cs:268-300`). With no public host set, give no URL. Beacon and status gain a cluster name and a random cluster id, created once and kept under the kernel's home. On the desktop the router snapshot gains one optional cluster state: not set up, ready, starting, or cannot answer. It comes from the same probe as the cluster summary. Chat's banner reads it and shows only when the picked cluster cannot answer.
- **Files:** new `software/nvidia/spark/Internal/SparkStatusCache.cs`; `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs`, `NvidiaSparkDiscoveryResponder.cs`, `NvidiaSparkEndpoints.cs`, `NvidiaSparkJsonContext.cs` (same folder); `software/nvidia/spark/NvidiaSparkSoftware.cs`; `software/nvidia/spark/Specs/NvidiaSparkFacts.cs`; `sdk/IntoChat.Sdk.AI/Registry/IModelRegistry.cs` (`ProviderRouterSnapshotDto`, next free id 10); `software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs`; `software/intochat/assistant/Internal/ModelRegistry.cs`; `software/intochat/assistant/Specs/ModelFabricAndSparkRoutingFacts.cs`
- **Done when:** Facts: Muse down with its model file present is "on demand" and not counted as loaded; only voice up is not "ok"; the responder and the model list each answer in under 50 ms while a fake probe takes 3 s; a socket error does not end the loop; a request with a foreign Host header changes no URL, and with no public host set there is none. Desktop facts: a fake cluster with the chat engine loaded, starting, and silent gives ready, starting and cannot answer; no cluster gives not set up. On the LAN a Mac finds the cluster inside 650 ms, and it is recorded whether macOS asked for Local Network access. If a packaged build cannot broadcast before B8 adds the usage text, check with a `--dev` app now and repeat on a packaged build after B8.

#### F8 Muse and image lifecycle: nothing in flight gets killed
- **When:** M1 · **Size:** M · **Needs:** F1a, F6 · **Proof:** auto, cluster
- **Change:** Count active Muse requests: up when the proxy starts, down when the stream ends. The idle stop timer starts only when the count reaches zero. An image job waits, with a limit, for the count to reach zero before it stops Muse. As today, only an image job that runs on the head node stops Muse. A new Muse start waits while an image runs. The Muse container name and the model paths come from options; delete the literals. An image job that times out is recorded as a 504 metrics row. The desktop's default image size changes from 1024 by 1024 to 512 by 512, the only size ever measured. F3 may raise it after measuring the larger size.
- **Files:** `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs`, `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs`, `software/nvidia/spark/NvidiaSparkOptions.cs`, `software/intochat/assistant/Internal/ModelFabric.cs`, `software/nvidia/spark/Specs/NvidiaSparkFacts.cs`
- **Done when:** Facts with the fake runner and clock: an image request during an active Muse stream waits and the stream completes; a stream longer than the idle timeout is not cut; a timed-out image job leaves a 504 row. On the LAN an image of the default size completes from the desktop.

#### F9 Remove the second chat path
- **When:** M1 · **Size:** S · **Needs:** F6 · **Proof:** auto
- **Change:** Delete `NvidiaSparkChatClient`, the direct engine chat client in `NvidiaSparkAccelerator.cs`, and its wire records. First check whether anything chats through the Spark runtime on the headless box; the consumer is `software/intochat/assistant/Internal/Providers/IRuntimeClientFactory.cs`. If nothing does, delete both chat registrations in `NvidiaSparkSoftware.cs` (the keyed one and the tuple). Otherwise point the accelerator at the gateway's own loopback address with the standard OpenAI chat client, so its requests pass the model table, clamp, queue and metrics like any caller. Do not extract a shared router class. Also delete the settings fields `nvidia-spark.hostMode` and `nvidia-spark.enabled`, which nothing reads, and `NvidiaSparkSettingsContributor`.
- **Files:** `software/nvidia/spark/Internal/NvidiaSparkAccelerator.cs`, `software/nvidia/spark/Internal/NvidiaSparkJsonContext.cs`, `software/nvidia/spark/NvidiaSparkSoftware.cs`, `software/nvidia/spark/Specs/NvidiaSparkFacts.cs`
- **Done when:** One place posts chat to the engine: the gateway route. If the registration is kept, a fact shows an accelerator chat for `intochat/vision` reaches Muse through the gateway and appears in metrics. If it is deleted, a fact shows host mode registers no chat client for the Spark runtime and the accelerator's probe still reports health. A fact finds no settings field of this package.

#### F10 Desktop: confirm a discovered cluster before use
- **When:** M1 · **Size:** M · **Needs:** F7, C-S1 · **Proof:** auto
- **Change:** A cluster found by broadcast is a candidate, kept in a separate record. Show it once in Settings and Setup as `Cluster <name> found at <address>: use it`. Send nothing to it until the person confirms. Enforce this inside the resolve methods of `SparkClusterStore`, so chat, image and voice obey it without their own checks. Build the voice address only from the confirmed cluster's address; ignore the one in a beacon, model list or health answer (`IntoChatClusterDiscovery.cs:111, 135`; `SparkClusterStore.cs:183-194`). The saved record gains cluster id, name and a confirmed flag. `IntoChatClusterDiscovery.ProbeAsync` saves the record again after each probe: it must keep these fields and never save a candidate. A record without the flag, and a typed address, count as confirmed. Collect all replies in the 650 ms window; if more than one cluster answers, offer none; the person types the address. If the confirmed address stops answering or returns another cluster id, Settings says the cluster is unreachable. A new address is a new candidate, even with the same cluster id. Remember a failed discovery for 60 s. Confirmation proves nothing about identity; pairing does.
- **Files:** `sdk/IntoChat.Sdk.AI/Registry/SparkClusterStore.cs` and its JSON context; `software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs`; `software/intochat/assistant/Internal/ModelRegistry.cs`; `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs`, `OnboardingScreen.cs`, `OnboardingViewBuilder.cs` (same folder); `software/intochat/assistant/Specs/ModelFabricAndSparkRoutingFacts.cs`
- **Done when:** Facts: a fake reply is a candidate and the endpoint and voice resolve methods return nothing until confirmed; a voice address on another host in any answer is ignored; an old file without the flag resolves; a typed address resolves at once; two responders give no one-click offer; an address change needs a new confirmation; no second broadcast wait within 60 s of a miss.

#### F2b Trial plumbing: engine command from variables, trial files, restart script
- **When:** M2 · **Size:** M · **Needs:** F2, F2a · **Proof:** auto, cluster
- **Change:** Build the engine command in compose from variables: speculative arguments, context length, memory share, parallel sequences, KV cache type, model folder. Each default equals today's value, so both files render with no env file. Pass the `--speculative-config` JSON so that nobody quotes it by hand. Replace `sleep 8` with a bounded wait until the worker has joined. Add the trial files. Write `restart-engine.sh`, run by a person on the head node: refuse if a caller is active unless forced; stop the engine and the worker's Ray process; on both nodes run `sync` and drop the page cache (root); start Ray, then the worker, and wait with a limit; start the engine with the trial's env file and wait with a limit for its model list; write into the result folder the flags, both image digests, engine version, the KV cache capacity line and the start time; if not ready, start again with `adopted.env` and record the failure.
- **Files:** `eng/spark/docker-compose.pgx1.yml`, `eng/spark/docker-compose.pgx2.yml`; new `eng/spark/trials/adopted.env`, `eng/spark/trials/README.md`, `eng/spark/restart-engine.sh`
- **Done when:** CI renders both files with no env file and the flag list equals a recorded copy of today's, flag for flag. A sample trial file changes exactly one flag. A check refuses a trial file that differs from `adopted.env` in more than one variable. On the box the script brings the engine back with today's flags, the result folder holds the flag list and the KV capacity line, and a Muse start through the gateway then completes.

#### F3 Memory baseline and the memory rule
- **When:** M2 · **Size:** M · **Needs:** F1, F1a, F2, F2b · **Proof:** auto, cluster
- **Change:** Measure both nodes with today's flags: DeepSeek alone; voice idle; voice in a call; Muse loaded; the image job's peak at 512 and at 1024. Record lowest available memory, swap used, swap-in and swap-out rates, memory pressure, memory per process, and the KV capacity line. Swap in use is harmless; swap activity during decoding is not. Find which free-memory figure predicts a failed start, and at what level. Time the voice engine's cold start and its first audio after 30 minutes idle. Then build the memory rule: a need per on-demand backend, checked when it starts and only on its node. A refused start answers 503 `insufficient_memory` with a plain reason. `/cluster/status` marks a node whose free memory is below its level; F14 shows it. Muse stays on demand. The image job stays per request. Voice stays loaded unless F3a is built.
- **Files:** `software/nvidia/spark/NvidiaSparkOptions.cs`, `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs`, `SparkStatusCache.cs`, `NvidiaSparkJsonContext.cs` (same folder), `software/nvidia/spark/Specs/NvidiaSparkFacts.cs`, `docs/reports/spark-results/<date>-M0-memory/`
- **Done when:** The results hold a memory table, the voice cold-start time, the memory voice frees and whether the cold start is within F3a's 20 s limit. A ten-minute four-stream run shows zero swap-in and swap-out on both nodes, or the results name the service that causes it. Facts: a Muse start is refused with 503 `insufficient_memory` when head-node memory is under its need, and allowed when only the worker is low; the status marks the low node and no other.

#### F4 Speculative decoding trials T1 to T5
- **When:** M2 · **Size:** L · **Needs:** F1, F2, F2b, F3 · **Proof:** cluster
- **Change:** Run in this order, each as one change under the trial rules. T1: today's flags at the pinned digest, always. T2: the built-in draft head (`mtp`) with one speculative token, if the preflight shows the build accepts it. T3: two tokens, if T2 was not abandoned. T4: three tokens, if T3 gained at least 3% over T2; record acceptance per position. T5: the MTP head as a separate draft (`deepseek_mtp`, two tokens; a public head-only repository is `ycui7/DeepSeek-V4-Flash-MTP`), only if the built-in head is missing or its acceptance is near zero, and the build accepts the method. Optional extra: expert parallel alone against the baseline. Never mix expert parallel or 16 parallel sequences into T2. Acceptance rate is accepted tokens divided by draft tokens; mean acceptance length is one plus accepted tokens divided by drafts. T2 to T4 are planned as one trial day. If the iteration is cut, run only T1 and T2. Ending with no adopted change is a valid result.
- **Files:** new `eng/spark/trials/T1..T5-*.env`; `docs/reports/spark-results/<date>-T*/`; on adoption `eng/spark/trials/adopted.env` and the defaults in `eng/spark/docker-compose.pgx1.yml`
- **Done when:** Every trial that ran has a result folder. One table shows, per trial: tokens per second at 1, 2 and 4 streams, cold and cached time to first token, acceptance rate, mean acceptance length, lowest free memory per node, quality result and verdict. End-of-day baselines are present. The compose defaults equal `adopted.env`. The old "0/358 acceptance" figure is reproduced with a log or replaced by a measured one.

#### F4a Fused-draft checkpoint trial T6 (optional)
- **When:** M2 · **Size:** L · **Needs:** F4, the owner's yes (Decision 1.18); F3a only if it is built and voice must go on demand · **Proof:** owner, cluster
- **Change:** May run after M2. Before any download, ask the owner with the cost stated: at the memory share of 0.8 that public runs used, it probably costs vision (Muse), images and always-loaded voice, plus about 170 GB of weights per node and possibly a patched image. Run it only if the owner accepts that cost, or if a start at a memory share of 0.71 to 0.74 is shown to come up. It needs engine 0.25 or later and a checkpoint with a fused draft, such as `DeepSeek-V4-Flash-0731`. Variants: `dspark` with three, then five, then seven tokens, with greedy and probabilistic sampling as separate trials. A T6 file may change model folder, method and image together; write that exception in the folder. Switch only if it is at least 30% faster single stream and the adopt rule is met.
- **Files:** new `eng/spark/trials/T6-*.env`; `docs/reports/spark-results/<date>-T6-*/`; `eng/spark/models.manifest.json` if adopted
- **Done when:** Either the owner's "no" is in the report and nothing was downloaded, or each variant that ran has a folder and the report states what stopped fitting in memory. It is adopted only if the owner's rule and the adopt rule are both met.

#### F5 KV cache type, context 16,384, and a report rebuilt from results
- **When:** M2 · **Size:** M · **Needs:** F4 · **Proof:** cluster
- **Change:** With the speculative setting settled, run T8: context length 16,384, recording the KV capacity line, cold time to first token on the 6,000-token prompt, and memory. If time allows run T7 (KV cache fp8 against the engine default, and the recipe's indexer type if accepted) and T9 (four against six parallel sequences). Then rewrite the benchmark report so every figure cites a result folder. Fix two untrue texts: "TP=2+MTP" in the description in `NvidiaSparkSoftware.cs`, and the unit name in the report (`intochat-spark-kernel.service`; the repository file is `intochat-spark.service`). Name MTP in that description only if it is adopted, then regenerate `package.manifest.json` from the descriptor. If 16,384 is not adopted, send A15 the correction for `docs/plans/spark-calls-media-velopack/PLAN.md`. If the iteration is cut, skip T3 to T9, rebuild the report from T1 and T2 only, and say so in it.
- **Files:** new `eng/spark/trials/T7..T9-*.env`; `eng/spark/docker-compose.pgx1.yml`; `docs/reports/pgx-cluster-400-e2e-benchmark-report.md`; `software/nvidia/spark/NvidiaSparkSoftware.cs`; `software/nvidia/spark/package.manifest.json`
- **Done when:** No number in the report lacks a result folder. The old failing case (a 4,097-token prompt with 8,192 output tokens) succeeds or gets F6's clear 400. No "MTP" claim remains that the adopted configuration does not back. The plan correction is on A15's list, or the report's commit says none is needed. The F16 guard covers the report.

#### F11 Caller seam on every gateway route, with the LAN rule
- **When:** M2 · **Size:** M · **Needs:** F1a; F2a for the deploy section · **Proof:** auto
- **Change:** One resolver, called by every route, replaces `IsPrivateOrLoopback` at every call site and covers F7's `/cluster/status`, and is the only place in the package that reads a caller's address. It returns device id, display name and source: loopback, LAN with a label, LAN without a label. The source address must be in a configured client-network list. The code default is the box's own LAN subnet and loopback. The VPN range (100.64.0.0/10) is no code default; it is one visible entry in site configuration. Until F18, the first deploy sets the list, with that entry, in the unit's environment on the box. No address or an address outside the list gets 401. The device id travels in one ASCII header, the display name percent-encoded in a second; decode it, cap its length, strip control characters. A caller without a label is accepted as `unknown device at <address>` and keyed by address. Delete the route `/cluster/metrics/reset` (`NvidiaSparkEndpoints.cs:38-43`) with `NvidiaSparkMetrics.Reset`, its wire type and the reset half of the metrics fact; nothing calls it. Any administrative route is loopback only. No route here is person-only, so add no presence check.
- **Files:** new `software/nvidia/spark/Internal/SparkCaller.cs`; `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs`, `NvidiaSparkMetrics.cs`, `NvidiaSparkJsonContext.cs` (same folder); `software/nvidia/spark/NvidiaSparkOptions.cs`; `software/nvidia/spark/Specs/NvidiaSparkFacts.cs`; `eng/spark/README.md` ("Interim deploy" gains the client-network line)
- **Done when:** Facts: both 401 cases; a VPN address accepted only when its range is listed; an unlabelled LAN caller accepted under its address; id and decoded name on the metrics row; a non-Latin name survives the round trip. No VPN range in the package's non-test sources. The deploy section names the setting and says it carries the VPN range until F18.

#### F11a Desktop sends the device label
- **When:** M2 · **Size:** S · **Needs:** F11, F10, E2 · **Proof:** auto, second machine
- **Change:** One handler adds the two headers on the desktop's inference HTTP client, covering chat, images, the model list and status. Put it also on the HTTP client that `PersonaPlexVoiceBackend` uses for its health probe. The Calls voice WebSocket (`PersonaPlexRealtimeClient`) sets the same headers; it is the only voice socket the desktop opens to the cluster. Values are the device id and display name from E2. Never send the brain id. Add the headers only when the request goes to the confirmed cluster address, because the same inference client has a cloud address as its default. Create no device id here. If E2 is late, desktops appear as `unknown device at <address>`.
- **Files:** `software/intochat/assistant/AssistantSoftware.cs` and one small handler beside it; `software/intochat/calls/Internal/CallsVoiceAndEndpoints.cs`; `software/intochat/perception/Internal/PersonaPlexVoiceBackend.cs`; facts in `software/intochat/assistant/Specs/` and `software/intochat/calls/Specs/`
- **Done when:** Facts: chat, image and model-list requests, the voice health probe and the Calls voice socket carry both headers to the confirmed cluster; a request to any other host carries neither; two installs with separate homes send different ids; no header carries a brain id. With two machines the F14 card shows two names.

#### F12 Admission and a fair queue across chat, image and voice
- **When:** M2 · **Size:** L · **Needs:** F8, F9, F11; F3 for memory needs (the check is off until then) · **Proof:** auto
- **Change:** One plain in-process class, no grain. Lanes: DeepSeek chat with capacity from an option (default 4, later filled from the site file); Muse chat 1; image 1; voice 1. Muse and image are one exclusive group; absorb today's two locks. The next slot goes to the waiting caller with the fewest running requests; ties go to the longest wait. When more than one caller was active in the last ten minutes, each holds at most capacity minus one. A caller alone gets every slot. At most eight waiting per caller. Chat waits up to 45 s, a setting the validator caps at 60 s; check it is also under the chat library's network timeout. Image waits up to 300 s. Past a bound: 429 `cluster_busy`, Retry-After, and a sentence naming who holds the slots. A disconnected client leaves the queue. Check the F3 memory rule when an on-demand backend must start. Voice has no queue: a second device gets 409 `voice_busy` before the upgrade, with the holder's device id in a response header; name and call length are in `/cluster/status`. The same device reconnecting replaces its own session. Delete "a new call cancels the running call". Replace the reflection-style type lookup in the bridge file with generated type info. `bench` is an ordinary caller.
- **Files:** new `software/nvidia/spark/Internal/SparkAdmission.cs`; `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs`, `NvidiaSparkClusterService.cs`, `NvidiaSparkPersonaPlexBridge.cs`, `NvidiaSparkJsonContext.cs` (same folder); `software/nvidia/spark/NvidiaSparkOptions.cs`; `software/nvidia/spark/Specs/NvidiaSparkFacts.cs`
- **Done when:** Fake-clock facts: with A having six waiting and B one, B is next; A alone holds every slot; the minus-one cap applies and lifts after ten minutes; a ninth waiter and an over-long wait get 429 with Retry-After and names; a wait above 60 s is refused by the validator; a disconnect frees its place; the voice 409 leaves the first call open; the same device replaces its session; an image waits for Muse; unlabelled callers at two addresses count as two.

#### F12a Desktop shows a busy answer once
- **When:** M2 · **Size:** M · **Needs:** F12, D5, S4, C-A3b · **Proof:** auto, second machine
- **Change:** In the desktop's pipeline for the cluster, a 429 `cluster_busy` and a 503 `insufficient_memory` are not retried and not counted by the circuit breaker. All other 429 and 5xx answers keep their handling. Read the gateway's sentence from the error body and show it once in the turn, unchanged, through S4's failed-reply path, so Retry is offered. Never move to a cloud provider silently (Decision 1.10). The Calls voice client (`PersonaPlexRealtimeClient`) sets `CollectHttpResponseDetails`, reads the 409 status, then reads the holder and call length from `/cluster/status`. The person sees `voice in use by <name>, <minutes>`, through the existing "unavailable" text path that D5 leaves in place. `PersonaPlexVoiceBackend` opens no socket and needs no change here.
- **Files:** `software/intochat/assistant/Internal/Providers/ProviderHttpClients.cs`; `software/intochat/assistant/Internal/TurnPipeline.cs`; `software/intochat/calls/Internal/CallsVoiceAndEndpoints.cs`; assistant and calls specs
- **Done when:** Facts: a fake gateway answering `cluster_busy` is called exactly once per turn, the breaker is still closed after ten such answers, and the turn shows the sentence; the same for `insufficient_memory`; a plain 503 is still retried; a voice 409 sets "in use by" and no exception escapes. With two machines the second caller sees the message while the first call continues.

#### F13 Use per device, kept on the cluster across restarts
- **When:** M2 · **Size:** M · **Needs:** F1a, F7, F11, F12, F16 (same options file), A6; F18 for the check on the box · **Proof:** auto, cluster
- **Change:** Each metrics row gains device id, display name, lane, time waiting and the unknown-model flag. Keep a separate total per caller key and per UTC day (injected clock), outside the 2,000-row ring: requests, prompt and completion tokens, engine seconds, images, voice seconds. One small grain stores the totals in the kernel's own state store, with the persistent-state pattern of `software/intochat/settings/Internal/SecureVaultWindowScreen.cs`. Nothing else of this package is stored. Batch writes on a short timer and at shutdown; no request waits for the store. Days older than a configured number are dropped (an option with a small default). Serve today and the kept days in `/cluster/status`. Rows served to a caller outside loopback leave out tool names. Two devices with the same display name stay two rows. No caps, no `/cluster/usage` route, no request log on disk.
- **Files:** `software/nvidia/spark/Internal/NvidiaSparkMetrics.cs`, `NvidiaSparkJsonContext.cs`, `NvidiaSparkEndpoints.cs` (same folder) and one new grain there; its contract in `software/nvidia/spark/Contracts/`; `software/nvidia/spark/NvidiaSparkOptions.cs`; `software/nvidia/spark/NvidiaSparkSoftware.cs`; `software/nvidia/spark/Nvidia.Software.Spark.csproj` if the grain needs a reference; `software/nvidia/spark/Specs/NvidiaSparkFacts.cs`
- **Done when:** Facts: totals equal the sum of a day's rows and keep counting after 2,500 rows; a request at midnight counts in one day; totals survive a restart on the same store; old days are dropped at the next write; a 3 s store write delays no response; stored state and JSON have only the listed keys; LAN rows carry no tool names. On the box, a total shown before a unit restart is shown after it.

#### F14 Cluster card in Settings
- **When:** M2 · **Size:** M · **Needs:** F3 (the low-memory mark), F7, F12, F13, F11a, C-S1, B1 · **Proof:** auto, Mac screen, cluster
- **Change:** The desktop reads `/cluster/status` into its existing cluster snapshot. The card under Settings, AI and Providers shows: cluster name and address, gateway version; each backend's state in words; one memory line per box, and a plain sentence when a box is low on memory; chat slots, such as "2 of 4 in use: Device A 1, you 1; 1 waiting (you are next)"; voice, "in use by Device A, 12 min" or free; images idle or running; use per device, today and over the kept days; median tokens per second over the last hour from real rows, or "no data"; the access line "LAN only, names are not verified". Everyone sees every device; no caps. A timer that runs only while the screen has observers refreshes it through `ShowEphemeral`, so a poll writes no grain state. Build it as a C# `Screen` from existing controls (rows, `MetricCard`, `StatusPill`) through C-S1's pane structure. Every backend state is written in words in its row. A pill appears only when a state is not normal. Add one fixture with B1's helper: two devices active, one waiting.
- **Files:** `software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs`; `software/intochat/assistant/Internal/ModelRegistry.cs`; `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs`; specs and fixture in `software/intochat/settings/Specs/`
- **Done when:** Specs: a status JSON with two devices maps to slots, names, who waits, voice holder, totals and access line; every backend state and the busy state is written in words in its row, and a pill appears only for a state that is not normal; each box has one memory line, and the low-memory sentence shows only when the status marks that box; the timer does not run without an observer and a refresh saves no grain state. A live screenshot from a `--dev` app on the LAN shows a second device active. No person's name appears on the card or in the fixture.

#### F16 Neutral defaults, one site settings file, guard test
- **When:** M2 · **Size:** M · **Needs:** F2, F2b, F11 · **Proof:** auto
- **Change:** Remove personal values from the code defaults: user name, home paths, worker address, Muse file path, container name. The options validator accepts unset values; a backend without them reports "not configured". All site values live in one env file on the box; the repository holds a placeholder example: node addresses, network interface, model and cache folders, ssh user, image digests, context length, parallel sequences, public host, client networks, kernel home. It shows the VPN range as a visible client-network line, commented "removed by F15a". It carries H1a's `BackupDiskFloorBytes` and `ShardStorageDirectory` under `IntoChatOS:Software:intochat:mesh`, marked as unread before H1a. Compose files take every site value and the env-file path from variables. A new option names the site file; the gateway's compose calls pass it. Add a per-folder guard test without a list of personal values. It fails on a home path or private address in the package's non-test sources, `eng/spark` outside the example, and `docs/reports/spark-results`, and on a unit that names a user. The report joins with F5, the unit with F18.
- **Files:** `software/nvidia/spark/NvidiaSparkOptions.cs`; `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs`; `eng/spark/docker-compose.pgx1.yml`; `eng/spark/docker-compose.pgx2.yml`; new `eng/spark/cluster.env.example`; a new fact in `tests/IntoChat.Architecture.Tests.Unit/`
- **Done when:** The guard is green and its negative case fails as it should. CI renders both compose files from the example alone. Facts: the gateway's compose call carries the env file when the option is set; with no site values the kernel starts in host mode and every backend reports "not configured". The example holds the VPN line and both mesh lines.

#### F17 Services and models in the repository
- **When:** M2 · **Size:** M · **Needs:** F2, F16 · **Proof:** cluster
- **Change:** Add what exists today only on the boxes: a unit for the voice service; a pinned build recipe for the image tool; a model manifest (source repository, revision, files, sha256, size, licence, target path), with models fetched and checked, never committed; one verify script. It checks a box's model files against the manifest and compares the installed unit files, the compose files and the digests of the running images with the repository. It lists every difference; the gateway unit is expected to differ until F18. Default set: DeepSeek, FLUX and voice; the uncensored Muse model is an opt-in entry; nothing is removed from the existing cluster. Extend the runbook: cabling, addressing of the link between the nodes, the ssh key between them, install by hand step by step, a verify section whose commands can be pasted, update, rollback, how to run the bench, and a repair path that does not depend on IntoChat. State that the kernel tarball is self-contained and not Native AOT, that only the head node runs a kernel, and that its home is on local disk and never on a network file system. Build no one-command installer.
- **Files:** new `eng/spark/models.manifest.json`, `eng/spark/personaplex.service`, `eng/spark/sd-cli.build.sh`, `eng/spark/verify.sh`; `eng/spark/README.md`
- **Done when:** Manifest hashes match the files on both boxes and the script's output is in the results. A changed unit file, compose file or image digest is named in that output. The voice unit equals the installed one apart from site values, and the difference is recorded. The runbook's verify section completes on the existing cluster with every step written down. The F16 guard is green over the new files.

#### F18 The unit that really runs
- **When:** M2 · **Size:** M · **Needs:** F11, F16, F17, A6, A6a, A7, A16a, C-A7a, E2, E4b; a build newer than A16a for the presence-file proof · **Proof:** auto, cluster
- **Change:** One unit, head node only, loading the site file. It starts the bare kernel from `/opt` through a version link, with `Type=simple` and `Restart=on-failure`. It sets `IntoChatOS__Home`, and `IntoChatOS__Security__PresenceTokenFile` to `run/presence` under it. Keep the mesh line, and the all-interface bind until F15a. Personal values move to the site file; systemd cannot read `User=` from it, so the box sets that in a drop-in file. The example also carries the box's display name (E2's mesh setting) and turns command-line providers off (C-A7a's switch). `update.sh <version>`, run by a person, downloads the linux-arm64 kernel tarball (preview channel allowed), checks it against the release's checksum file, unpacks it, switches the link, restarts, keeps the previous version, then prints version, state store engine, location and durable flag, and device id. First a person moves custody, vault and content store into the one home; the runbook lists the lines. Write the VPN range, switched on, into the site file's client networks and remove F11's interim line. Add no database container.
- **Files:** `eng/spark/intochat-spark.service`; new `eng/spark/update.sh`; `eng/spark/cluster.env.example`; `eng/spark/README.md`; the unit name in `docs/reports/pgx-cluster-400-e2e-benchmark-report.md`; one fact beside E2's launch-path tests
- **Done when:** A fact starts the bare kernel the unit's way twice on one home and reads the same custody root and device id. On the box: the script installs the A16a pre-release; the VPN range is in the site file and no longer in the unit's environment; after a reboot `/cluster/status` reports that version, a changed setting is still there, the store is durable and no new file appears outside the home; switching back (to an F2a build made after A6, else a second install of the same version) and forward keeps the device id. On a build that holds E4b (A16a does not, so use an F2a build or a later pre-release), only the unit's user can read the presence file, and a request is accepted with its token and refused without it. The unit holds no user name, home path, address, auto-update words, AppImage comment, channel line, Qdrant line or storage line (`UseInMemory`, Postgres), and the guard covers it.

#### F18a Service user
- **When:** M2 · **Size:** M · **Needs:** F17, F18 · **Proof:** cluster
- **Change:** Move the gateway from a personal account to a service user, by hand, from a written runbook procedure. The user gets access to the container engine, the ssh key to the worker, read access to the models and the image tool, and write access to the home folder. The runbook names this user as the one who runs every person-only command on the box: the E7a commands, the H1a commands, and G11's publish command if built.
- **Files:** `eng/spark/README.md` (the procedure, with the `User=` drop-in on the box)
- **Done when:** On the boxes: the unit runs as the service user; the status shows both nodes' memory; an on-demand Muse start and one image job complete; no file the gateway needs lies in a personal home folder; the presence file belongs to the service user and nobody else can read it.

#### F3a Voice on demand (optional)
- **When:** M2 · **Size:** M · **Needs:** F3, F17, F18a, the owner's choice of cluster speech · **Proof:** auto, cluster
- **Change:** Build this only if the owner puts the speech for Calls on the cluster (Decision 1.16; the recommendation is the Mac) and F3 measures a voice cold start of 20 s or less. Otherwise voice stays loaded, this step is not built, and the final report says so. The gateway starts and stops the voice unit on the worker over the existing ssh path, and F18a's service user gets permission for that one unit only. Stop it after an idle time when no call is active. The voice route holds the caller in a "starting" state and then connects. The status shows voice as "on demand" or "starting". The memory rule is checked on the worker.
- **Files:** `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs`, `NvidiaSparkPersonaPlexBridge.cs`, `NvidiaSparkEndpoints.cs` (same folder); `software/nvidia/spark/NvidiaSparkOptions.cs`; `software/nvidia/spark/Specs/NvidiaSparkFacts.cs`; `eng/spark/README.md`
- **Done when:** Facts: a first call with the unit stopped causes exactly one start and connects once the fake engine is ready; the idle stop happens only with no active call; a start under the memory need answers 503. On the boxes: a first call connects within F3's cold-start time plus a stated margin, and the memory freed while idle matches F3's figure within 1 GiB.

#### F15 Paired callers through the tunnel
- **When:** M3 · **Size:** L · **Needs:** F11, F12, F12a, F18, F18a, A10, E2, E2a, E3, E3a, E4, E4a, E4b, E5, E7, E7a, E8; parts 2 and 3 also E9 · **Proof:** auto, second machine, cluster
- **Change:** Land in three parts, with E9 between the first and the second. Part 1, the gateway: the tunnel source in the resolver, the scope declarations (chat completions first) and the registration of the scopes. Then E9 adds the device id to the saved cluster record and moves discovery and chat to the tunnel. Part 2, the desktop's other HTTP clients. Part 3, the Calls voice client, the card and the runbook. On a tunnel connection the caller is the peer E4 attached, with id and name from the cluster's own peer record; ignore label headers, grants and certificates. Scopes: chat, model list, status and health need `compute.infer`; images `compute.image`; the voice socket `compute.voice`. The metrics route and any administrative route declare none, so they stay closed to peers. In host mode the package registers the three scopes as enforced through E8's seam. E4's request limit per device applies before F12's queue. The cluster is always a shared box: it holds no scope on the person's machine, never calls into it and is no trusted publisher. When the saved record holds a device id, chat, image, model list, status and the voice health probe use the HTTP handler from E4's seam, and the Calls voice client uses its WebSocket connection. No address is read or saved, no local port opened, no UDP broadcast sent, no candidate offered. Read the busy-voice 409 and holder header from the seam's connection attempt. Unpaired desktops keep the LAN path. The card shows "paired device" or "LAN, name not verified" per caller. The runbook gains E7a's commands, run as the service user.
- **Files:** `software/nvidia/spark/Internal/SparkCaller.cs`; `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs`; `software/nvidia/spark/NvidiaSparkSoftware.cs`; `software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs`; `software/intochat/assistant/Internal/ModelFabric.cs`; `software/intochat/calls/Internal/CallsVoiceAndEndpoints.cs`; `software/intochat/perception/Internal/PersonaPlexVoiceBackend.cs`; `sdk/IntoChat.Sdk.AI/Registry/SparkClusterStore.cs`; `eng/spark/README.md`; specs
- **Done when:** On E3a's two-kernel setup: a peer with `compute.infer` gets 200 on chat and models, with the peer record's id on its rows whatever label it sends; missing voice or image scope gives 403; a route without a scope is refused; an unpaired process reaches nothing; a second voice device gets the busy answer; no broadcast is sent. No gateway scope is declared outside `software/nvidia/spark`. On a paired Mac with no saved LAN address, chat, image and voice complete, the card shows "paired device" with the peer record's name, and the cluster holds no scope on the Mac; after revocation the next request fails and an open call closes.

#### F15a Close the LAN path
- **When:** M4 · **Size:** S · **Needs:** F15, E9, E6a, E11, the owner's go-ahead (Decision 1.17) · **Proof:** second machine, cluster, owner
- **Change:** Start when E11's test outside the LAN has passed and the owner confirms every team device is paired. That test needs the relay from E6a; without E6a this step is not done. Bind the unit to loopback only. Delete the LAN source of the resolver, the client-network option with the VPN entry (also from the site file and the example), the label headers and the desktop handler that sends them, the UDP responder, the desktop broadcast and F10's candidate record. The bench then runs from a paired Mac through the tunnel, where E4's request limit counts it, or on the box; each result folder says which. Keep the repair path that does not depend on IntoChat in the runbook for good. A typed cluster address then reaches nothing from another machine, so remove that field from Settings and Setup in this step; C's lane reviews it.
- **Files:** `eng/spark/intochat-spark.service`; `eng/spark/cluster.env.example`; `software/nvidia/spark/Internal/SparkCaller.cs`, `NvidiaSparkEndpoints.cs`, `NvidiaSparkDiscoveryResponder.cs` (same folder); `software/nvidia/spark/NvidiaSparkOptions.cs`; `software/nvidia/spark/NvidiaSparkSoftware.cs`; `sdk/IntoChat.Sdk.AI/Registry/SparkClusterStore.cs`; `software/intochat/settings/Internal/Panes/` (`AiProvidersScreen.cs`, `OnboardingScreen.cs`, `OnboardingViewBuilder.cs`); F11a's handler; `eng/spark/README.md`
- **Done when:** From an unpaired LAN machine a connection to the gateway's port is refused, and a paired Mac still completes a chat, an image and a voice call. No client-network option, label header name, VPN range or discovery responder remains in `eng/spark` or `software/nvidia/spark`, and no broadcast call in `SparkClusterStore.cs`. The runbook states the repair path.

#### F19 Verification pass and final report
- **When:** M4 · **Size:** S · **Needs:** F17, F18, F18a · **Proof:** cluster
- **Change:** Take nothing down. Run the runbook's verify section and F17's verify script on both boxes. Run `update.sh` in a clean linux-arm64 container: download, checksum, unpack, and a syntax check of the unit file. Render the compose files from the example env file. Write down every manual step the runbook did not cover and fix the runbook until none is left. Regenerate the report from the result folders. The report says plainly that a rebuild from nothing was not performed.
- **Files:** `eng/spark/README.md`; `docs/reports/spark-results/<date>-verify/`; `docs/reports/pgx-cluster-400-e2e-benchmark-report.md`
- **Done when:** The verify output for both boxes and the container log are in the results. Each manual step that was missing is listed with the runbook change that closes it. The report regenerates from the folders and states that no full rebuild was performed.

**Not built in F:**

- A rebuild of the cluster from nothing, a one-command installer, a request log, a `/cluster/usage` route, a metrics reset route, Postgres on the cluster, and a picker for several clusters (a typed address is enough).
- A9 is F18: F owns the cluster unit file. A9a is not needed: the cluster starts the bare kernel, so the supervisor's health wait never runs there.
- Done by other steps: the cluster's row in the Devices screen (E7), trimming a long chat (C-A9), the Local Network usage text (B8), removing the Usage app and `ICompute` (C-S5).

### G. Knowledge loop

One person marks an answer as "Worked", turns the part they choose into one signed `.intochatskill` file, and a second install imports it, uses it in the next turn with its source named, and can remove it again. Only text crosses between installs, because memory recall is the only knowledge a chat turn reads today. The fake and unsafe knowledge code goes first.

**Rules for this workstream:**

- **One format.** The signed `.intochatskill` bundle (`SoftwareSkillPackage`, R7). Rules go in `OwnerRules`, notes in `Expertise.Zettels`. Import refuses scripts, compiled heads, weight blobs, more than 1 MiB and more than 200 items.
- **Three places.** Memory Brain scope holds private episodes and verified answers and is never shared. The pack draft holds copies the owner edited, with no memory id and no transcript reference. Memory Pack scope holds imported text and only the import pipeline writes it. Removing a pack means forgetting its scope.
- **Where code lives.** Packages may not reference each other. The Memory screen only adds a draft item through `IKnowledge` (SDK). Draft review, export and import live in the marketplace package.
- **Person-only.** Import consent, publisher trust (G7) and shelf publishing (G11) call E4b's presence check in the handler (R6). "Worked" (G3) and export (G6) carry the existing person-only attribute, which E4b changes to require the presence token. All these controls also carry C-S1's mark; the mark is never the check. Write no other check.
- **Key.** Bundles are signed by the publisher key that E2 creates. This workstream creates no key. Trust is by key, never by name, and is local to each install. (Today's trust store matches name and key together; G7 changes that for registry trust.)
- **No over-claiming.** Nothing routes by synapse weights. No vectors, weight diffs, team brains or calls between two people's brains. Chat does not call `IBrain.LearnAsync`.
- **Stored fields.** Ids of removed serialised fields stay unused and are never reused.
- **Shared files.** `BrainMemory.cs` is edited in the order C-A4, C-A5, D9, A8, G2a, G3, G8. Edits in the assistant and chat packages come after C's M2 steps (except G1 part A) and are reviewed by C's lane. In the marketplace folder D11 lands first, then G1 part B, then G4a. G owns `MarketplaceScreen.cs` from G6, in the order G6, G7, G11. In `TurnPipeline.cs` G9 comes last.
- **Limits to state honestly.** An installed rule is text the model will follow, so a pack is a prompt-injection path. The scanner is a pattern check. There is no key rotation and no shared revocation list.

#### G1 Remove prompt text, the stub gate and fake pack code
- **When:** M2 · **Size:** M · **Needs:** part A: none, except D11 for `MeshSkillEndpoints`; part B: D11, Decision 1.5; part C: C-A3d · **Proof:** auto
- **Change:** Three separate commits.
  - **A.** Remove the per-turn `IKnowledge.ObserveAsync` call that stores the first 160 characters of the prompt. Delete all four `IKnowledge` methods, `PortableKnowledgeMergeOutcome`, `KnowledgePackMounted`, their state, `PortableKnowledgeGraph.cs` (every type in it), the `ExportKnowledgeGraph` and `ImportKnowledgeGraph` methods of `IResonanceField`, the bundle's `PortableGraph` property, the JSON context lines, and the unmapped `MeshSkillEndpoints`. `IKnowledge` stays empty until G4. Rewrite the package's two description strings to say only what it holds.
  - **B.** Delete the ten JSON packs and their copy rule; `BuiltInKnowledgePacksAndPresets.cs` with `KnowledgePacks`, `Presets` and `DefaultPositiveTrustEdges` (D11 deletes `DefaultSources`, the rest of that file); `KnowledgePackManifest` with its three `IMarketplace` methods, catalog, state and screen code; `SkillRebaseEngine`; `SkillVectorEncoders`; `IDecisionGate` and `IResonanceField` in `Resonance/` with every caller (in `lottie-creator.cs` only the `Observe` call). If the owner keeps the shipped scripts that call them, those contracts stay as known dead code. Keep the types bundles use: `GiExported*` and `CompiledDecisionHeadDto`. Delete `KnowledgeSettingsContributor` and its two options. Keep `KnowledgeOptions.Enabled` and an empty `KnowledgeOptionsValidator` (`ISoftware` requires one).
  - **C.** Delete the per-turn decision-gate call, both branches that read its receipt, the `getDecisionGate` parameter and its four callers, `EnableSystemOneFastPath`, `SystemOneConfidenceThreshold` and its validation, the stub neuron with state, registration and capability name, and `Sdk.AI/Knowledge/IDecisionGate.cs` with its `GiTurnReceipt`, plus the two receipt fields nothing sets. Keep the spec about interleaved sink callbacks.
- **Files:** A: `software/intochat/assistant/Internal/Context/MemoryContextProvider.cs`; `sdk/IntoChat.Sdk.AI/Knowledge/` (`IKnowledge.cs`, `PortableKnowledgeGraph.cs`, `GiScorecardSnapshot.cs`); `sdk/IntoChat.Sdk.AI/Resonance/IResonanceField.cs`; `sdk/IntoChat.Sdk.Sandbox/Marketplace/` (`SoftwareSkillPackage.cs`, `ExperienceContracts.cs`); `software/intochat/knowledge/` (`Internal/KnowledgeGraph.cs`, `KnowledgeSoftware.cs`, the csproj, `Specs/knowledge.feature`); `software/intochat/marketplace/Runtime/Workspace/Marketplace/MeshSkillEndpoints.cs`. B: `software/intochat/knowledge/Internal/Packs/`, `Internal/KnowledgeSettingsContributor.cs`, `Contracts/KnowledgeOptions.cs`, `KnowledgeSoftware.cs`, `Specs/KnowledgeSteps.cs`; `software/intochat/marketplace/Runtime/Workspace/Marketplace/` (`BuiltInKnowledgePacksAndPresets.cs`, `MarketplaceCatalog.cs`, `MarketplaceState.cs`); `software/intochat/marketplace/Contracts/Marketplace/IMarketplace.cs`; `software/intochat/marketplace/Contracts/Skills/SkillRebaseEngine.cs`; `software/intochat/marketplace/Runtime/Shell/Skills/` (`DecisionGateBehaviorTemplate.cs`, `EmbeddedScriptReader.cs`, `Scripts/lottie-creator.cs`); `software/intochat/marketplace/Runtime/Shell/Experiences/Ino/ino-router.cs`; `skills/intochat/remove-background/` (script and feature file); `os/IntoChat.Kernel/Mcp/KernelMcpJsonContext.cs`; `software/intochat/marketplace/Internal/` (`MarketplaceScreen.cs`; `MarketplaceStoreCatalog.cs` if still present); `sdk/IntoChat.Sdk.AI/Resonance/` (`DecisionGateContracts.cs`, `IResonanceField.cs`); `sdk/IntoChat.Sdk.AI/Knowledge/KnowledgePackManifest.cs`; `tests/IntoChat.Tests.Unit/Marketplace/Wave8MarketplaceAndPresetsFacts.cs` (delete its packs and presets facts). C: `software/intochat/assistant/Internal/` (`TurnPipeline.cs`, `Assistant.cs`, `Agents/AgentAsk.cs`, `Work/AgentTurnCoordinator.cs`, `StreamingAssistantChatClient.cs`); `software/intochat/assistant/Contracts/AssistantOptions.cs`; `software/intochat/assistant/Specs/`; `software/intochat/knowledge/Internal/DecisionGate.cs`, `software/intochat/knowledge/KnowledgeSoftware.cs`; `sdk/IntoChat.Sdk.AI/Knowledge/IDecisionGate.cs`; `sdk/IntoChat.Sdk.AI/Agents/` (`IAgentAsk.cs`, `AgentTurnEvent.cs`)
- **Done when:** A spec shows the knowledge neuron holds no prompt text after an owner-trusted turn. A search of code (not `docs/`, which A15 corrects) finds none of the deleted names, no `fastpath:`, no `system1/venn`, no `MaxVennIntervalWidth`, no `AutoRecompileThreshold`, no "Venn-Abers" in the two strings, and no `IDecisionGate` except in scripts the owner chose to keep and their contracts. Nothing is left in `Internal/Packs`. Settings shows no "Knowledge Graph & DecisionGate" section. An assistant spec shows an owner turn, a streamed turn and an agent ask each reach the chat client with no gate hosted. Release build, architecture tests and Native AOT publish pass for each part; run the Flutter wire check if the turn event is on the wire.

#### G2a Memory additions the loop needs
- **When:** M2 · **Size:** M · **Needs:** C-A4, C-A5, D9, A8 · **Proof:** auto
- **Change:** D9 ships `ListAsync` (scope, kind, cursor, limit; newest first, no embedding). Use it and build no second listing. Add to `IMemory`:
  - `RememberManyAsync(drafts)`: check all drafts first, then one ledger save, then index. One invalid draft means nothing is written.
  - `ForgetScopeAsync(scope)`: remove every entry of one scope from the ledger, the graph (through D9's graph delete), the vector pointers and `LatestByUri`. A second call is not an error.

  Pack scopes use C-A5's per-brain vector key; do not build another. Refuse writes into a Pack scope from app callers and agent tools. A8's index rebuild must cover Pack-scope entries.
- **Files:** `sdk/IntoChat.Sdk.Memory/IMemory.cs`; `software/intochat/memory/Internal/BrainMemory.cs`; `software/intochat/memory/Internal/PgVectorHybridStore.cs`; `software/intochat/memory/Specs/`
- **Done when:** Memory specs show: listing by kind is newest first; 200 drafts make exactly one ledger save (storage double) and all are listed; a batch with one bad draft writes nothing; after `ForgetScopeAsync` no ledger entry, graph node or vector pointer of that scope remains and other scopes are untouched; two brains in one cluster holding the same scope key never see each other's entries; an app caller and an agent tool are refused; the list is the same after the grain is reactivated.

#### G3 "Worked" on an assistant reply
- **When:** M2 · **Size:** M · **Needs:** G2a, D9, Chat M2, C-A1, C-A3c, C-A4, C-S1, E4b, A6, B1, B7 · **Proof:** auto
- **Change:** In owner-trusted threads each assistant reply gets one action, "Worked", in `ChatBubble.Actions`. Pressing it writes one Brain-scope memory entry of kind `verified`: title is the question, body is the reply, grounding is the transcript reference, verbatim quote is the reply. Pressing again removes it. Write nothing to the knowledge layer. `ChatMessageDto` gains three optional fields: the question's entry id and the transcript reference (set when the reply settles), and the verified memory id (the marker). Do not use `ReactAsync`. Editing or deleting the question or reply removes the mark. Do not offer it in shared rooms or when the question is no longer stored. The handler carries the person-only attribute; the control carries C-S1's mark. C-A1 must first make the chat screen an owner surface, or the owner's press is refused. The new entry has the same grounding address as the reply's episode and supersedes it; list and search skip superseded entries (D9). Today forget leaves `LatestByUri` on the deleted id. Make forget restore the earlier entry.
- **Files:** `software/intochat/chat/Contracts/ChatTypes.cs`, `software/intochat/chat/Contracts/IConversation.cs` (one mark/unmark method); `software/intochat/chat/Internal/` (`Conversation.cs`, `Conversation.CardsAndEdits.cs`, `ChatScreen.cs` and the timeline file Chat M2 splits from it); `software/intochat/memory/Internal/BrainMemory.cs`; `software/intochat/chat/Specs/`; `software/intochat/memory/Specs/`. No Flutter feature code; B7 draws the actions slot on replies.
- **Done when:** A Reqnroll scenario covers mark, unmark, edit and delete; editing or deleting the question or reply removes both mark and entry. The action is absent in shared rooms and when the question is not stored. A memory spec shows recall returns one entry per reply while marked and the episode again after unmark. The state survives reopening the thread and a kernel restart on default storage. `ListAsync` with kind `verified` returns one entry with question, reply and transcript reference. The Assistant's screen tool, an app caller and a loopback caller without the presence token (for example an agent on the MCP endpoint) are refused; a person's press is admitted. Not done before E4b has landed.

#### G4 The knowledge neuron becomes the per-brain registry
- **When:** M2 · **Size:** M · **Needs:** G1 part A, A6 · **Proof:** auto
- **Change:** Replace the state of the `knowledge.graph` neuron with a registry under a new persistent state name. Do not read the old state. Lists:
  - **Pack draft:** item id, kind (rule or note), question if any, text, importance.
  - **Installed packs:** keyed by signer key plus skill id. Scope key is the first 16 hex characters of a SHA-256 over both (a raw skill id contains `/`, which `MemoryScope.Pack` refuses). Also publisher name, version, digest, installed at, item counts, status `applying`, `installed` or `removing`.
  - **Trusted publishers:** name, key, added at, revoked flag.
  - **Pending imports:** digest, content id of the bundle bytes in the file-backed content store, received at. Dropped on confirm, on cancel, and on activation if left over.
  - **Switch:** "Use installed knowledge", default on.

  `IKnowledge` exposes a narrow API for exactly these. Refuse app callers and agent tools for trusting a publisher, recording an install and changing the switch.
- **Files:** `sdk/IntoChat.Sdk.AI/Knowledge/IKnowledge.cs`; `software/intochat/knowledge/Internal/KnowledgeGraph.cs`; `software/intochat/knowledge/Contracts/KnowledgeOptions.cs`; `software/intochat/knowledge/Specs/knowledge.feature` and its steps. Reuse `sdk/IntoChat.Sdk.Storage/Cas/IFastCdcInformationStore.cs`.
- **Done when:** `knowledge.feature` covers: add, edit and remove a draft item; trust and revoke; install status `applying`, then `installed`, then removed; two publishers with the same name and skill id but different keys get two rows and two scope keys; a row left `applying` or `removing` is reported for repair on activation; a leftover pending import is gone after activation; every list survives reactivation and a kernel restart; a home with the old state starts empty with no error.

#### G4a Marketplace write methods off the shareable surface
- **When:** M2 · **Size:** S · **Needs:** D11, G1 part B · **Proof:** auto
- **Change:** Every `IMarketplace` method is shareable and public today, including `Upsert`, `Remove`, `UpsertSkill`, `RemoveSkill`, `UpsertSource` and `UpsertPublicProfile`. Move the write methods to a second contract on the same grain that is neither `[Shareable]` nor `[Public]`. Both marks must go: the catalog lives in the system brain, and the cross-brain wall in `AccessGate.cs` skips system brains, so the refusal comes from `AccessPolicy` only when the method is not public. That also refuses the owner's own direct calls, so keep one working owner path through `MarketplaceView` and move every caller and `MarketplaceWriteGuard` (which matches on `IMarketplace` names) to the new contract. Read methods stay. This must land before E5, which keeps the envelope route for own devices. Do not rely on the sender refusing to route system-brain calls.
- **Files:** `software/intochat/marketplace/Contracts/Marketplace/IMarketplace.cs`; `software/intochat/marketplace/Runtime/Workspace/Marketplace/` (`MarketplaceCatalog.cs`, `MarketplaceView.cs`, `MarketplaceWriteGuard.cs`, `MarketplaceSkillEndpoints.cs`); `software/intochat/marketplace/Runtime/Workspace/Apps/` (`App.cs`, `App.Publication.cs`, `App.Lifecycle.cs`, `AppRuntimePorts.cs`); `software/intochat/marketplace/Internal/MarketplaceScreen.cs`; `software/intochat/marketplace/Specs/`. Read only: `os/IntoChat.OS/Access/AccessGate.cs`.
- **Done when:** A spec calls each write method from a foreign brain and is refused. The owner's install, uninstall, publish and skill writes work as before. A test lists the methods of every shareable contract in the marketplace package and fails if one is not read-only.

#### G5 Sign with the lasting publisher key
- **When:** M4 · **Size:** M · **Needs:** G4, E2, A6 · **Proof:** auto
- **Change:** Sign bundles with E2's publisher key (an Ed25519 record of the brain, not the device) through the signer E2 exposes in the SDK. `SignBundle` takes raw private-key bytes today; change it to take that signer. Create no key and never hold the seed. A missing or unopenable record is a clear error. The publisher name is a slug of the display name, a label only. Delete every random-key signing path in the CLI, `SkillDirectoryPackager` and `SkillSigningAndWeightCodec.cs` (`software/intochat/marketplace/Runtime/Shell/Skills/`, called by `ShippedSkillBuilder.cs`; keep the codec file, an architecture test reads it); shipped in-tree skills become unsigned. `skill pack` with no key writes an unsigned bundle and says so. Delete the CLI expertise export stub with `--home`, `--brain`, `--master-key` and the `INTOCHAT_MASTER_KEY_BASE64` read. `skill verify` and `skill pack` require feature files only when the bundle has scripts; add no `--trust` option. Move the digest to `skill-v2` with length-prefixed fields before the first lasting signature. Import accepts only `skill-v2` for signed bundles. Re-digest unsigned stored catalog entries on load. Make the publisher name and key fingerprint readable to the Marketplace screen.
- **Files:** `software/intochat/marketplace/Runtime/Workspace/Marketplace/` (`SkillBundleSigning.cs`, `SkillCliVerification.cs`, `SkillCliBootstrap.cs`, `MarketplaceCatalog.cs`); `software/intochat/marketplace/Runtime/Workspace/Agents/SkillDirectoryPackager.cs`; `sdk/IntoChat.Sdk.Sandbox/Marketplace/SoftwareSkillPackage.cs`; `software/intochat/marketplace/Specs/SkillBundleSigningTrustFacts.cs`
- **Done when:** Two signatures with a kernel restart between them carry the same signer key, and it equals the publisher key on the device card. A person-started screen handler still gets a signature after a restart. With the custody root changed, signing fails clearly and no key is made. A signed bundle verifies against a store that trusts the key and fails against an empty store. A text-only bundle without feature files verifies; one with scripts and no feature files is refused. Bundles that differ only in where a `:` or `|` falls have different digests. `GenerateRandomKeyPair` is in no signing path.

#### G6 Export a pack draft to one scanned, signed file
- **When:** M4 · **Size:** L · **Needs:** G2a, G3, G4, G5, D9, D11, B13, C-A3c, C-S1, E4b, A6 · **Proof:** auto, Mac screen
- **Change:**
  - **Memory screen:** a "Verified" filter chip fed by `ListAsync`, and on a verified item one action, "Add to pack draft", which copies question and answer through `IKnowledge`. Nothing else is added to that package.
  - **Marketplace screen, "My pack" section,** opened from the filter row that D11 builds: the draft items, each editable (text; rule or note) and removable. A verified pair arrives as a note with its question as title. Name and version fields, publisher name, key fingerprint, and "Export pack". Say in plain words that the scan is a pattern check and the owner's own read-through is the real control.
  - **Export:** build the bundle with scripts, heads, weight blobs and feature files empty and certificate numbers zero. Skill id is `<publisher slug>/<pack slug>`; the verifier refuses any other publisher prefix. Scan every field with `BundlePrivacyAndSafetyScanner`, feature files not required; it skips skill id, publisher and version, so pass those to `ScanText`. Show each finding beside its item, editable in place. Any finding blocks the export. Sign (G5), then hand the bytes to B13's save-file control.

  The handler carries the person-only attribute and the control C-S1's mark.
- **Files:** `software/intochat/memory/Internal/BrainMemoryScreen.cs`; `software/intochat/marketplace/Internal/MarketplaceScreen.cs`; one new exporter class beside `software/intochat/marketplace/Runtime/Workspace/Marketplace/SkillBundleSigning.cs`; specs in both packages
- **Done when:** A spec runs mark, filter, add, edit, export, and the verifier accepts the bytes when this install's key is trusted. An item with an email address, a home folder path or `User: ` is refused and named on screen; after editing, the export passes. The JSON holds no memory ids, no transcript references and no text outside the draft. The fingerprint shown equals the signer key in the file. The Assistant's screen tool, an app caller and a loopback caller without the presence token are refused. The package-reference ceiling stays 0. A person saves the file through the native macOS dialog.

#### G7 Import by file: verify, consent, apply, list, remove
- **When:** M4 · **Size:** L · **Needs:** G2a, G4, G5, E4b, B13, D11, C-A3c, C-S1, A6 · **Proof:** auto, Mac screen
- **Change:** "Install from file" in the Marketplace screen, through B13's pick-file control. Pipeline, in order:
  1. Cap 1 MiB, parse, check the `skill-v2` digest. Refuse scripts, heads, weight blobs and more than 200 items.
  2. Scan. Verify the signature against the key inside the bundle, then look that key up in configuration and the registry's trusted publishers, by key alone.
  3. Stage as a pending import. Screen state holds only the digest, never item text.
  4. Consent dialog: publisher, fingerprint, full text of every item. Unknown signer: "Trust this publisher and install". Say so when a trusted name has a different key. Cancel changes nothing.
  5. Write the row `applying`, write all items in one `RememberManyAsync` under the pack scope with the quote set to the item's own text, then mark `installed`.

  On activation, roll back rows left `applying` or `removing`. Remove forgets the scope, then drops the row. A higher version from the same key replaces the pack after new consent; a lower or equal one needs a second confirmation; the same skill id from another key is a separate pack. Revoke stops use at once and offers removal. The "Installed" section lists packs (publisher, fingerprint, version, counts, date, "Remove"), publishers ("Revoke") and the "Use installed knowledge" switch. Consent, trust and install handlers call E4b's check. Delete the "Install by Link" handler and sheet if still present.
- **Files:** `software/intochat/marketplace/Internal/MarketplaceScreen.cs`; one new importer class in `software/intochat/marketplace/Runtime/Workspace/Marketplace/`, and `SkillSignerTrustStore.cs` there; `software/intochat/marketplace/Specs/`. Reuse the parsing and digest code of `SkillBundleHttpValidator`; its `DeserializeAndVerify` refuses an unknown signer outright, allows 20 MiB and returns HTTP results, so it cannot be called as is. Pull request #1115 deletes that class and `MeshSkillEndpoints.cs`. If A5 picked it, take the parsing code from git history.
- **Done when:** Specs cover every refusal and rule above, plus: one changed byte is rejected and nothing is written; after cancel there is no memory entry, row or pending import; after install `ListAsync` returns exactly the bundle's items, also after a restart; a second remove is not an error; two same-name publishers install as two packs and removing one leaves the other; a revoked publisher's next bundle is rejected; a failure between the memory write and the final row write leaves the pack fully installed or fully absent; the Assistant's screen tool, an app caller and a loopback caller without the presence token are refused. A search finds no "Installed & verified." and no "Signed package from" and no "Install by Link" sheet. Saved screen state holds no item text. A person installs a file through the native macOS dialog.

#### G8 The Assistant's next turn uses installed knowledge
- **When:** M4 · **Size:** S · **Needs:** G7, C-A4, C-A5, A8 · **Proof:** auto
- **Change:** A Brain-scope caller cannot read a pack scope. Add one memory query method over explicitly named scopes; do not widen what the Brain scope reads. In the owner assistant's turn the context provider asks the registry for readable pack scopes (status `installed`, publisher not revoked, switch on) and makes a second, separate query with its own budget (default 4 hits, one option in `AssistantOptions`) and a minimum score. The owner's own memory budget is unchanged. Pack text goes in its own prompt block, each line naming publisher and pack, looked up by `MemoryHit.ScopeKey`. Pack rules never become always-on standing rules. Agent-scoped callers, outside memory tools and shared rooms never see pack scopes.
- **Files:** `sdk/IntoChat.Sdk.Memory/IMemory.cs`; `software/intochat/memory/Internal/BrainMemory.cs`; `software/intochat/assistant/Internal/Context/MemoryContextProvider.cs`; `software/intochat/assistant/Contracts/AssistantOptions.cs`
- **Done when:** An integration test with a fake chat client that records its instructions shows the rule text absent before import, and present after it in its own block with its source label, also after a kernel restart. It is absent for an unrelated question, with the switch off, after "Revoke", after "Remove" and in a shared room. No turn exceeds the budget. Agent-scoped search and outside memory tools return no pack entry.

#### G9 Narrow fast path for reusable answers (optional)
- **When:** M4, last · **Size:** L · **Needs:** G1 part C, G3, G7, G8, G10, Decisions 1.23 and 2.6 · **Proof:** auto, Mac screen
- **Change:** Build only if time remains after G10. Do not revive the stub.
  - **Gate:** a new neuron in the knowledge package, under a new state name. Row: id, agent handle, hash of the normalised question, answer, source, shipped weight, local delta, created, expires (default 90 days). Match is exact on the normalised question (lower case, trimmed, whitespace collapsed, at least 12 characters) plus agent handle, not expired, clamped weight at or above a threshold. Expiry and threshold are knowledge package options. For a pack's answer, the pack must be installed, not revoked, and the switch on.
  - **Create:** a separate action, "Reuse this exact answer", only on a "Worked" reply with no tool calls whose question opened the thread. Person-only attribute, as G3.
  - **Call only when:** owner-trusted, real conversation id, no system directive, no response schema, no attachments, first user message, no bypass flag. `AgentTurnRequested` gains "opens the thread" and "bypass reusable answers" (Ids 11 and 12).
  - **Reply:** typed fields; model label `recipe/<source>`. "Ask the model instead" reruns with the bypass, replaces the reply and sets the local delta to -2.
  - **Packs:** a tied pair of notes with the quality score as shipped weight. Import writes them to the gate and also to pack memory as notes. Consent says "will be answered without a model when you ask exactly this".
- **Files:** `software/intochat/knowledge/Internal/` and `software/intochat/knowledge/Contracts/KnowledgeOptions.cs`; `sdk/IntoChat.Sdk.AI/Knowledge/`; `sdk/IntoChat.Sdk.AI/Agents/AiAgentContracts.cs`; `software/intochat/assistant/Internal/TurnPipeline.cs` and its callers; `software/intochat/assistant/Specs/`; `software/intochat/chat/Internal/` (`ChatScreen.cs`, `Conversation.cs`); `software/intochat/chat/Contracts/IConversation.cs`; G6's and G7's code
- **Done when:** Tests show an exact repeat as a thread opener makes zero chat-client calls and a label starting `recipe/`. A reworded question, a second message, an expired row, a shared room, and turns with a directive, schema, attachment or no conversation id (titles and note summaries included) all call the model. "Ask the model instead" holds after a restart. An imported answer fires only after consent and stops after "Remove", "Revoke" or switch off. An empty table changes nothing. G10's scenario and script gain fast-path lines. A person reads the label in the app.

#### G10 Proof between two installs, by file
- **When:** M4 · **Size:** S (M if this step must add the knowledge and marketplace packages to C-A0a's host) · **Needs:** G6, G7, G8, A6, C-A0a · **Proof:** auto, second machine
- **Change:** Write one Reqnroll scenario in C-A0a's multi-package integration host with chat, assistant, memory, knowledge and marketplace loaded, and two brains with different brain ids and publisher keys. Only bundle bytes pass between them. First show that B's memory holds nothing of A's. A marks "Worked", drafts and exports. B imports and trusts; B's related question has the rule in its prompt with the source label. B removes the pack and the rule is gone. Also write a ten-line script for two Macs: move the file by AirDrop or a shared folder, use a rule with an unmistakable effect on the answer, and quit and reopen the app on the second Mac between import and question. Two brains in one process do not prove two installs; the two-Mac run is the real proof. The owner names who runs it (Decision 1.21). `SoftwareTestHarness` hosts one package and cannot be used.
- **Files:** `tests/IntoChat.Tests.Integration/` (new Knowledge folder); `docs/guides/` (the script)
- **Done when:** The scenario is green in CI. One person follows the script on two Macs, sees the rule take effect, sees it still hold after quit and reopen, and sees it gone after "Remove". The result is recorded with the change.

#### G11 Shelf between paired devices and on the cluster (optional)
- **When:** M4 · **Size:** L · **Needs:** G4a, G7, E2, E2a, E3a, E4, E4a, E4b, E7, E7a, E8, C-S1, A6, A10, F18, F18a, Decisions 1.15 and 1.23 · **Proof:** auto, second machine, cluster
- **Change:**
  - **Shelf:** per brain, in the marketplace package. Index in grain state, bytes in the file-backed content store. Move `MarketplaceBlobStore` there and delete its static dictionary. 1 MiB per bundle; cap 64 bundles, set under `IntoChatOS:Software:intochat:marketplace`.
  - **Peer contract:** two read routes, `List` and `Fetch` (by digest), declaring `knowledge.read` through E4's route metadata and registered with E8. E7a's command switches the scope on for a Mac on the head box. No write method.
  - **Publish on a desktop:** "Share with paired devices" in "My pack", with E4b's check and C-S1's mark. Accept only this install's own signed, text-only, scanned bundles.
  - **Publish on the cluster:** `skill publish <file>` run on the head box as the service user, sending the presence token. Replace the publish handler's address check with E4b's and add both publish handlers to E4b's checked-in list. The box checks digest, signature against the key in the bundle, text-only and scan, and keeps no trust list.
  - **Read:** "From paired devices" uses E4's client seam. "Install" runs G7's pipeline with consent. Show "no permission" or "not reachable", never an old or empty list.
  - **Trust:** an own device's publisher key is trusted; another person's is offered at first install; a shared box's never is.
- **Files:** `software/intochat/marketplace/Runtime/Workspace/Marketplace/` (`MarketplaceBlobStore.cs`, `MarketplaceSkillEndpoints.cs`); a new shelf neuron and contract in the package; `software/intochat/marketplace/Software.cs`; `software/intochat/marketplace/Internal/MarketplaceScreen.cs`
- **Done when:** On E3a's two-kernel harness B lists, fetches equal bytes and installs with one consent; without the scope or after revoke B shows "no permission". The publish route refuses tunnel callers and loopback callers without the token, and leaves E4a's address-trust list. A test finds only the two read routes. A shared box adds no trusted publisher. Oversize bundles and puts over the cap are refused clearly. The shelf survives a restart. People prove it on two paired Macs, and with a bundle published on the head box that survives its kernel restart and installs on a second Mac.

#### G12 Pack updates through the merge engine (optional, only with G9)
- **When:** M4 · **Size:** M · **Needs:** G9, Decision 1.23 · **Proof:** auto
- **Change:** Reference the engine project from the knowledge package; edit nothing under `framework/src`. When a higher version from the same signer key arrives, turn each reusable answer into a `WeightedSynapse` only for the call: base weight is the shipped weight, personal delta is the local delta, knowledge id is the pack's registry key. Call `KnowledgeMerger.Merge` with `InhibitorySafetyWins` and write the result to G9's table. Show the report in the consent dialog in plain words, for example "2 new, 5 updated, 1 kept switched off by you". A local veto is a delta of -2, so a raised shipped weight cannot switch the answer back on. A pack may ship a negative weight to withdraw an answer; an update cannot restore it, only "Remove" and a fresh install can, and the dialog says so. Removal selects by knowledge id. Rules and notes are not merged; G7 replaces the scope.
- **Files:** `software/intochat/knowledge/IntoChat.Software.Knowledge.csproj`; G9's gate neuron; `software/intochat/marketplace/Internal/MarketplaceScreen.cs`
- **Done when:** Specs show: a switched-off answer stays off after a version 2 with a higher weight, and the dialog says so; a negative version 2 stops the answer on an untouched install; a positive version 3 leaves it off until remove and fresh install; an update with another key or a lower or equal version is not merged; uninstall leaves no row of the pack. `KnowledgeMerger` has a caller outside the framework and tests. Native AOT publish passes and no file under `framework/src` changed.

#### G13 Hand document corrections to A15
- **When:** M4 · **Size:** S · **Needs:** G1 to G8, G10; Decision 1.19 for the framework size and benchmarks · **Proof:** auto
- **Change:** Do not edit the documents here; before A15 starts, send it the final wording listed under Files once it is known which optional steps were built. If G9 was not built, leave out every "reusable answer" phrase and its confidence number and say nothing is answered without a model. If G12 was not built, leave out the merge engine's use. If G11 was not built, say bundles travel by file only. In code, read the knowledge package's two description strings again and correct them if what was built differs, and check that the Marketplace pack card text that promises mounting is gone.
- **Files:** Code: `software/intochat/knowledge/KnowledgeSoftware.cs`, `software/intochat/knowledge/IntoChat.Software.Knowledge.csproj`, `software/intochat/marketplace/Internal/MarketplaceStoreCatalog.cs` (if still present). Corrections for A15:
  - `VISION.md:17`: no System 1 weights, Venn heads or sub-1 ms claims. An exact repeat of a question marked reusable is answered from stored text, labelled (G9 only). Kernel is 13 files, 539 lines.
  - `VISION.md:29`: vectors are 256-D, local, never shared; no sync between devices.
  - `VISION.md:30`: signed text bundles of rules and notes, by file or between paired devices; no Git sources, no shared vector space.
  - `docs/specs/digitalbrain-spec.md` sections 3 to 5 and `docs/research/general-intelligence.md`: move under "Not built yet" and state what exists; nothing routes by weights.
  - `docs/research/benchmarks.md:13-15`: banner that the harness and raw results are not in this repository.
  - `docs/v2/memory-and-mesh.md:29-58`: Tier 0 is exact-match reusable answers; packs travel by file or between paired devices.
  - `docs/v2/ecosystem-and-security.md`: pack marketplace and EigenTrust are "Not built yet"; trust is a per-install list of publisher keys.
  - `docs/README.md:13` and `docs/specs/assistant-and-memory.md:27`: remove the Venn-Abers and per-turn `GiTurnReceipt` claims.
  - `docs/adr/0001-frozen-digitalbrain-kernel.md:1,11,19` and `AGENTS.md:15`: 13 files, 539 lines. The ratchet test `FrameworkArchitectureFacts` was not found; A15 confirms first.
- **Done when:** A15 has the list with final wording. A search finds no "Venn-Abers" and no `PortableKnowledgeGraph` in the two description strings, and they name nothing that was not built.

#### G14 Keep synapse weight in the hosted runtime (optional)
- **When:** M4, last · **Size:** S · **Needs:** Decisions 1.19 and 1.23 · **Proof:** auto
- **Change:** The only step that touches the frozen `framework/src`. Make it its own commit, last, and only with the owner's yes. When the hosted brain is handed a weighted synapse, keep its base weight, personal delta, plastic flag and signal type, and put its knowledge id in the existing unused `Scope` field of `SynapseEdge`, instead of building a default edge (weight 1.0, matches every signal). Add no field. Make the two wire encoders report real values. Make `CanDisconnectSynapseAsync` read the owner from `SynapseEdge.Scope`: it looks only for `WeightedSynapse`, finds none, and so lets a sandboxed app disconnect a synapse it does not own. That is the reason for this step.
- **Files:** `framework/src/DigitalBrain.Runtime.Orleans/Topology/OrleansBrain.cs`; `os/IntoChat.OS/Bus/Edge/EdgeBrainWireCodec.cs`; `os/IntoChat.Kernel/Sandbox/SandboxEdgeBrainEndpoints.cs`; one cluster test
- **Done when:** A cluster test connects a synapse with weight -1 and a named signal type through the gRPC edge, reads both back, and shows it does not fire for other signals. A sandboxed app can no longer disconnect a synapse it does not own.

**Not built here:**

- **Chat episodes in memory:** C-A4 owns them. There is no step G2.
- **Document edits:** A15 makes them. G13 only hands over the list.
- **Memory listing, skipping superseded entries, graph delete:** D9. **Per-brain vector key:** C-A5. **Index rebuild:** A8.
- **`MeshSkillEndpoints` and the decision-gate stub** are deleted in G1, so neither deletion depends on an optional step.
- **Not built at all:** `skill verify --trust`, renaming the `vector384` parameters, a per-pack count of fast answers, an "origin" field on trusted publishers, a second publish path to the cluster's shelf.
- **If time is short,** G9, G11, G12 and G14 are the first to cut (Decision 1.23). If G11 is cut, `MarketplaceSkillEndpoints` stays unmapped (its loopback trust must not go live) and catalog bundle bytes stay in memory and in no backup.

### H. Storage on the cluster

A person backs up a desktop to the paired Spark from Settings. The Spark keeps an encrypted copy that cannot be opened without the person's passphrase, within a limit set per device. The person can fetch that copy on another machine, restore it with the passphrase and find their chats. Today a Spark stores none of a user's data.

**Rules for this workstream:**

- **Words.** The Spark is one IntoChat device: the kernel on the cluster's head box. It is a shared box, so it gets no scope on the desktop and never calls it. The Spark's owner is whoever runs commands on that box as the kernel's operating-system user (on the cluster, the service user F18a sets up).
- **Order.** H1; then H1a and H2; then H3; then H4, whose client half may start beside H3; then H5; H6 last. Nothing starts before E5 and E8 are in.
- **Who owns the data.** The Spark takes the caller only from the tunnel's peer record. The store's owner id is `backup:` plus the device id, never a brain id. The client never states an owner, and no signed grant is read. There is no storage path on the LAN without pairing. Revoking a device closes its access and keeps its archives.
- **Scope.** Every H route for devices declares `storage.backup`. On the Spark a paired desktop is recorded as "another person" with no share, so the Spark's owner switches the scope on with E7a's `mesh scopes`. Default byte limit: 10 GiB per device (`MaxHostedBytesPerPeer`), changed per device with the same command.
- **Pieces.** The client cuts an archive into fixed 4 MiB pieces. The host accepts at most 8 MiB per piece. One piece travels at a time. The client's own time limit is ten minutes per piece. A small note beside the local archive file holds the piece size and the pieces the host confirmed, so an upload resumes after a break or a restart of either side. No content-defined chunks, no deduplication, no increments.
- **Archive record.** Id, time, total size, piece size, ordered piece ids. Every piece but the last has the stated size. The host assigns the id and the time. The record is unsigned and holds no free text from the client.
- **Keep two.** The client keeps the newest two complete archives. This is a constant, not a setting. The last complete archive is never removed to make room.
- **A12 owns the archive.** Its format, passphrase, contents, verifier and restore are reused unchanged. H adds no second encryption, does not use `ZeroKnowledgeShardSealer`, and builds no restore code, no restore screen and no restore control. The restore command is `IntoChat.OS --restore <archive>`. Every archive holds the brain key and the publisher key. No archive holds the device signing key, the Iroh seed, the peer store or the machine's root key.
- **Person-only.** These call E4b's presence check in the handler: choosing the target, deleting an archive, the secrets switch, a send while that switch is on, and on the Spark the delete and the read permission. Everything else here is an ordinary action. On the Spark every admin route, the list included, also needs the presence token, as in E7a; the command sends it. C-S1's mark goes on the three Settings controls (target chooser, delete, secrets switch) but is never the check. Do not use the existing owner-present check or `PersonOnlyAttribute` here.
- **Passphrase.** It travels in the action only. It is never in screen state, in a log, or given to the upload client.
- **Packages.** `sdk/IntoChat.Sdk.Storage` is published: add to it, delete nothing. The two manifest routes, the client's two manifest methods and `ZeroKnowledgeShardSealer` also stay in the repository, unused. So do the cloud SDK's epoch fields and the mesh neuron's epoch. The Settings package does not reference the mesh package. `os/IntoChat.OS` references no software package. H's data on the Spark is plain files, not grain state.
- **Not built here.** A shared file store, sync between devices, copies on several machines, a screen for a desktop that hosts backups, a setting for how many archives are kept.
- **Documents.** Send A15 one line for the vision and v2 documents: a Spark can hold an encrypted backup for a paired device; it does not hold a brain, sync devices or spread copies.

#### H1 Host: backup pieces and archive records per paired device
- **When:** M4 · **Size:** M · **Needs:** E2, E2a, E3a, E4, E5, E8, G1 (on the Spark also A7, F18) · **Proof:** auto
- **Change:** Open the three shard routes (HEAD, GET, PUT) under `storage.backup`; refuse a request with no tunnel peer. The manifest routes get no scope, touch no store and only refuse. Remove from all five handlers the certificate and grant check (`MeshEndpointFilters.TryAuthorize`), the names `mesh.shard.rw` and `mesh.shard.read`, the revocation epoch check, and whatever of the verifier, trust policy, header helpers and tests then has no reader. The kernel passes the 8 MiB cap and, when set, `ShardStorageDirectory` as the store root. Add five routes under `/mesh/v1/backups`:
  - record: check pieces and sizes; answer with missing ids; the same list returns the first record;
  - list: own records, bytes used, limit, disk refusing or not;
  - get one record;
  - delete an own record and the pieces no other own record names;
  - drop own unrecorded pieces.

  Each write updates an owner note: device id, display name, first and last write. Archive ids are 32 hex characters, piece ids are `ShardCid`; any other id gets 400 before a path is built. Register `storage.backup` through E8's seam.
- **Files:** `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs`, `MeshEndpointFilters.cs` and `FileSystemMeshShardStore.cs` in the same folder, with a new sibling file for records and the new store interface (`IMeshShardStore` does not change; new writes use the same lock; folders readable by the kernel's user only); `sdk/IntoChat.Sdk.Identity/Mesh/CapabilityGrantVerifier.cs`; `sdk/IntoChat.Sdk.Storage/Mesh/` (wire records, JSON context); `os/IntoChat.Kernel/Hosting/RuntimeHostExtensions.cs`; `tests/IntoChat.Tests.Unit/Mesh/`; `tests/IntoChat.Tests.E2E/Kernel/`
- **Done when:**
  - Store tests: delete frees bytes; a record with a missing piece is refused and lists it; recording twice gives one record; deleting one of two records that share a piece leaves the other readable; the owner note is right; a folder whose owner id lacks the prefix is never listed or changed.
  - Two-kernel test (E3a): a device with the scope stores and reads back a piece; without it, 403; a direct request to the kernel's port is refused from loopback and from elsewhere; device B gets 404 for device A's piece; bytes that do not match the id are refused; a piece over the peer record's limit gets 413 with the numbers and the list is unchanged, whatever a grant header claims; the list survives a host restart; manifest requests are refused with and without a grant header; the same request from host to device is refused.
  - Ids with dots, slashes, encoded slashes, upper case or a wrong length all get 400 and create no file.
  - A repository search outside `docs` finds no shard grant scope name, no grant reading in `MeshHttpEndpoints.cs` and no epoch check in the verifier. Architecture tests show no new reference from `os/IntoChat.OS` to a software package.

#### H1a Host: disk floor, clean-up and the Spark owner's commands
- **When:** M4 · **Size:** M · **Needs:** H1, E4b, E7a (on the Spark also F18, F18a) · **Proof:** auto
- **Change:** Add the option `BackupDiskFloorBytes` under `IntoChatOS:Software:intochat:mesh`, default 50 GiB. Answer 507 to a new piece that would leave less free space; read free space through a seam tests can fake. Clean up at kernel start and once a day (`TimeProvider`), only in folders with an owner note: temporary files older than an hour, and unrecorded pieces after seven days without a write by that device. A small file in device Y's folder lists the devices whose archives Y may read: Y's list and GET then cover them (GET only for recorded pieces); Y can never delete them. Add subcommands beside E7a's, over local admin routes with no scope:
  - list (needs the token like every admin route; the command sends it): per device name, id, paired or not, archives with time and size, used, limit, unrecorded bytes, read permissions; then totals, free disk, floor;
  - delete one archive or all of one device (person-only);
  - allow or stop Y reading X's archives (person-only).

  Runbook: the commands, run as the service user; deleting a lost device's archives; rebuilding an archive by joining pieces in record order.
- **Files:** `os/IntoChat.OS/Custody/Host/Mesh/`; `os/IntoChat.Kernel/Hosting/`; `os/IntoChat.Kernel/Program.cs`; `software/intochat/mesh/Contracts/MeshOptions.cs`; `docs/guides/`; `tests/IntoChat.Tests.Unit/Mesh/`; `tests/IntoChat.Tests.E2E/Kernel/`
- **Done when:**
  - Under a faked floor a new piece gets 507, a piece already stored still answers as stored, and fetch and list work.
  - With a fake clock, an unrecorded piece survives six idle days and is gone after seven; one in a folder written to yesterday stays whatever its age; a recorded piece stays; an old temporary file goes.
  - Two-kernel test: before the permission Y's list does not show X's archive and GET gives 404; after it Y sees it as made by X, read only, and fetches every piece, a piece of X that no record names still gives 404, and Y's delete is refused; after it is taken back, 404 again.
  - After X is revoked, list still shows X's archives under X's last name, and delete removes them and frees the bytes.
  - Every admin route is refused through a tunnel. Every admin route, the list included, refuses a loopback caller with no presence token and answers the subcommand.
  - A test binds the floor and store folder keys exactly as F16's example site file writes them.

#### H2 Client: send an archive to a paired device
- **When:** M4 · **Size:** M · **Needs:** H1, A6, A12a, A12b, E3a, E4, E5 · **Proof:** auto
- **Change:** Add a port in the storage SDK: targets (paired devices that give this device `storage.backup`, with used and limit), send, progress, cancel, list, fetch, delete. Implement it in the mesh package on E4's HTTP handler for a device id. Remove the grant parameters and header helper from `MeshPeerClient`, and grant code left without a reader. The export worker asks A12's writer for an archive without vault secrets, unless a send that passed E4b's check asked for them. Refuse a file without A12's header. To send:
  - list; if there is no resume note, drop unrecorded pieces;
  - check space; if only removing the older of two kept archives makes room, remove it; if that is not enough, delete nothing, stop, and name needed and free bytes;
  - send pieces, skipping those the note or a HEAD shows as stored; wait and retry on 429 and 503; stop with the numbers on 413 or 507;
  - record the archive and send any piece reported missing.

  After recording, delete own archives beyond two, the sent file and its note, never a local export. Use the existing backup meters.
- **Files:** `sdk/IntoChat.Sdk.Storage/Mesh/`; `software/intochat/mesh/Runtime/Mesh/Domain/MeshPeerClient.cs`; `software/intochat/mesh/Runtime/Mesh/Backup/` (new); `software/intochat/mesh/MeshSoftware.cs`; `software/intochat/settings/Internal/Storage/BackupExportWorker.cs`; `software/intochat/mesh/Specs/`; `tests/IntoChat.Tests.E2E/Kernel/`
- **Done when:** the two-kernel tests, run with the durable store on, show:
  - Kernel 2 lists one archive of the same size. Its pieces joined in order are byte-equal to the local file. A12's verifier opens the joined file with the passphrase and refuses a wrong one.
  - With a secret stored, the sent archive holds no vault entry with the switch off and one with it on.
  - A file without A12's header is refused and kernel 2 gets no request.
  - After kernel 1 stops part way and sends again, no stored piece is sent twice and there is one record. A restart of kernel 2 in the middle does not stop the upload from completing.
  - A unit test against a handler that delays each piece by more than 100 seconds still completes.
  - A limit that is too small fails before any piece is sent and names needed and free bytes. After three sends the newest two remain, and the temporary file and its note are gone.
  - A marker string from a chat is in no file under kernel 2's store.

#### H3 Settings: the backup row
- **When:** M4 · **Size:** M · **Needs:** H2, A6a, A12a, A12b, B1, B11, C-S1, C-A0a, C-A3c, E4b, E6, E8 · **Proof:** auto, Mac screen, cluster
- **Change:** Add one row to the backup panel of the Storage pane (`files` in code) through C-S1's pane structure; edit nothing else there. Show, all from the port: target name, path (direct or relayed), last backup time and size, used of limit, archives kept. Controls: target chooser; **Back up now**, which runs E4b's check before queuing while the switch is on; **Include keys and passwords in backups sent to {device}**, off by default; **Get a backup** (list, fetch, check; H4); delete on own archives. With no target, one line says so and points to the Devices screen. Progress is read on draw or refresh, with a notification at the end or on failure; no live bar. The text must say:
  - the other device's owner can see who, when and size; can guess passphrases without limit, keep a copy after a delete, delete, or hand back an older archive; cannot read it without the passphrase;
  - a sent archive always holds the brain and publisher keys, and with the switch on the secrets too;
  - a lost passphrase cannot be recovered (before the first backup);
  - a backup leaves out device identity, paired devices and model files;
  - A12's move-not-copy sentence and the restore command.
- **Files:** `software/intochat/settings/Internal/Panes/SettingsVaultAndAccessPanes.cs`; `software/intochat/settings/Internal/SettingsScreen.cs`; `software/intochat/settings/Specs/`; a fixture in B1's format
- **Done when:**
  - A spec with a fake port shows the target with used and limit, the empty line, one queued job per press, no vault secrets unless the switch is on, and the reason for a failure.
  - Persisted screen state holds no passphrase after a backup or a check.
  - The target chooser, the secrets switch and the delete action carry the person-only mark; the other controls do not. In C's integration host, callers without the presence token, a loopback caller included, cannot choose a target, turn the switch on, send while it is on, or delete; their list action is answered. A caller with the token is accepted.
  - The fixture renders in both default themes.
  - A person on a packaged build, paired with a Spark, sees the time, the size and the Spark's name after a backup.

#### H4 Fetch on another machine and hand over to A12's restore
- **When:** M4 · **Size:** M · **Needs:** H1a, H2, H3, A12a, A12b, E2, E2a, E4b, E7, E7a · **Proof:** auto
- **Change:** **Get a backup** in the backup row lists the archives this device may read. Check free disk space and say a restore needs as much again. Fetch pieces in order into a part file, check each hash, continue a broken fetch from the last whole piece, check the total size, rename. Use a folder beside the home, outside it and on the same disk, and show its full path; not B13's control. Check the file with A12's verifier and the typed passphrase; say whether it is complete and whether it opens. Then show A12's move-not-copy sentence and the restore command with the path and the steps for this machine. Write a runbook: install, start once, pair, have the Spark's owner switch on `storage.backup` and allow reading, fetch, check, quit IntoChat, run the restore as the kernel's user and confirm, start, make a first backup, have the Spark's owner delete the old archives. This takes one pairing with the Spark; own devices paired before the restore must be paired again (R12). Fallback: move the home aside, restore into the empty home, pair again as a new device. The old machine must stop running on that data.
- **Files:** `software/intochat/mesh/Runtime/Mesh/Backup/`; `software/intochat/settings/Internal/SettingsScreen.cs`; `software/intochat/settings/Internal/Panes/SettingsVaultAndAccessPanes.cs`; `docs/guides/`; `software/intochat/mesh/Specs/`; `software/intochat/settings/Specs/`; `tests/IntoChat.Tests.E2E/Kernel/`
- **Done when:** tests with two kernels running at a time show:
  - Kernel 1 writes a chat, sends an archive to kernel 2 and stops. Kernel 3 pairs and lists nothing until the read permission is given, then fetches a byte-equal file that lies outside its home.
  - A broken fetch continues from the last whole piece. A piece changed on disk fails with a message that names it. A wrong passphrase fails clearly.
  - After A12's restore over kernel 3's home, **kernel 3 shows the chat made on kernel 1**, with kernel 1's brain id and its own device id. It is still paired, lists the archive without a new permission, and records a backup of its own. H4 is not done until this holds.
  - Fallback: after a restore into an empty home the device id is new, and listing works only after a new pairing and a new permission.

#### H5 Proof across two machines
- **When:** M4 · **Size:** M · **Needs:** H1, H1a, H2, H3, H4, A6, A7, A10, A12a, A12b, A16a, E7a, E8, F18, F18a (outside the LAN also E6a, E11) · **Proof:** second machine, cluster, owner
- **Change:** Write a checklist and record a run with two desktops and the Spark, in the same session as E11.
  1. Machine 1: make a chat with a marker sentence, a memory, an attached file and a secret. Back up with the secrets switch off.
  2. Spark: run the list command, search the store for the marker, rebuild the archive by hand and compare hashes.
  3. Machine 2, never used before: follow H4's runbook. Count the pairings and the times the Spark's owner was needed.
  4. Machine 1: delete its home (on a Mac also the root key in the Keychain; use a spare machine or a separate macOS user, never the owner's daily Mac, because every home of one user shares that Keychain item), pair again, and restore from a backup made with the switch on.
  5. Cut the network during one upload. If a relay is set up, do one run from outside the LAN and time it.
  6. Revoke machine 1, check that the list command still names its archives, then delete them.

  Record sizes, times, path, free space before and after, and what happened to the secret. Correct the runbooks from H1a and H4.
- **Files:** `docs/reports/` (one results file); the two runbooks in `docs/guides/`
- **Done when:** machine 2, and machine 1 after its wipe, show the chat, the memory and the file. The secret is absent with the switch off and readable with it on. The marker is not found on the Spark and the hashes match. The cut upload finishes without starting over. The results file is in the repository, says plainly what did not come back, how many pairings the restore took and the measured size and time of one archive, and holds no address, user name or home path.

#### H6 Daily backup (optional)
- **When:** M4 · **Size:** S · **Needs:** H2, H3, A12a, A12b, E6 · **Proof:** auto
- **Change:** Add a switch in the backup row: back up once a day. It runs only when a target is set, the last backup is older than a day and the path is direct. A second switch allows relayed backups. Both switches are ordinary actions with no person-only mark. Build it only if A12's format, as fixed in M2, lets a derived key be reused; ask for no format change. Keep the derived key sealed on the machine through the vault port Settings already holds. Never store the passphrase. The key opens every archive made with it, so treat it like the passphrase. A daily run always asks for an archive without vault secrets, whatever the secrets switch says. A failed run shows in the row and as a notice and is tried again the next day. H2's keep-two rule applies, but while the storage status shows a quarantined row a daily run removes no older archive, and the row says why. This is the first step to cut.
- **Files:** `software/intochat/settings/Internal/Storage/BackupExportWorker.cs`; `software/intochat/settings/Internal/SettingsScreen.cs`; `software/intochat/settings/Internal/Panes/SettingsVaultAndAccessPanes.cs`; `software/intochat/settings/Specs/`
- **Done when:** a spec with a fake clock (`TimeProvider`) shows one run after a day and none before, no run on a relayed path unless allowed, and a failed run shown and tried again the next day. With the secrets switch on, a daily run still asks for an archive without vault secrets. Persisted state holds no passphrase and no key.

**If this workstream is cut:** E8 does H1's grant clean-up, and the shard and manifest routes stay closed.

### S. Shared work the other workstreams do not cover

Give every app the same rules for agent tools, and make sure the right tool is found. Make the chat path from the Mac to the private cluster follow the chosen mode, fail fast and say plainly what happened. Add the few shared parts that several apps need. All other shared work is in the cards of A to H.

**Rules for this workstream:**
- One store owns an app's data. The screen and the agent tool call the same contract verbs on the same grain.
- Ask the person only before: delete, overwrite, spending, sending data off the computer, installing code, using the microphone. Pressing a control through `screen_act` also keeps asking (C-A3c). No delete or overwrite tool ships before C-A1 and C-A2.
- Only the person answers an approval, pairs a device, types or reveals a secret, imports a bundle, finishes setup or changes folder access. R6 has the full list.
- Lists return at most 50 items and no bodies. Reads are bounded and say when they were cut. The private cluster model takes 12,288 tokens in all.
- SDK and wire changes are additive: optional members only, so packages outside this repo still compile. The one removal is the unused `ICapabilityIndex` (S2, Decision 1.5); name it in the commit message.
- No shared "follow" helper. Each screen copies Chat's grain observer. Make it shared only if three apps repeat it.
- Tasks is the template (D6, done in the Tasks card). Other apps copy its tool and live-update pattern after it passes.

#### S1 Typed tool contract
- **When:** M2 · **Size:** M · **Needs:** D3b, C-A1, C-A2 · **Proof:** auto
- **Change:** Set one contract for app tools. Names are `<app>_<verb>` or `<app>_<noun>_<verb>`. Verbs: list, search, read, create, update, delete, or the person's own word. At most 6 tools per app, counted over all its contributors. Add optional members to `SoftwareToolDescriptor`: 2 to 4 example phrases and a display title. A conformance test, not the constructor, requires these and a schema with a description on every field. Results are short JSON from a source-generated context: `kind` (such as `tasks.list`), then the item, or `items` and `nextCursor`; cut text sets `truncated`. Each tool caps the size of its own result. Errors use `ToolExecutionException` with one optional code: `not_found`, `invalid_argument`, `conflict`, `already_exists`, `not_allowed`, `unavailable`. `RequiresApproval` is true for a tool that deletes, overwrites, sends data out, spends, installs code or records audio. Overwrite means replacing a file on disk, or the whole body of a saved item. The flag is fixed per tool and never depends on the arguments. `artcraft_save`, `gridcraft_calculate_and_save_xlsx` and `gridcraft_open_and_recalculate_xlsx` are off the Assistant since M1 (ArtCraft card). `artcraft_document_save` comes after C-A2, with the flag set. Only Ready apps get tools, for core jobs. The Files and Markdraw contributors are deleted in M1. A shrinking exception list holds the tools that do not fit yet: Tasks (3 tools after M1) until D6, the remaining ArtCraft tools until the ArtCraft card's M2 list, and `memory_remember` until Memory is Ready. Two entries may stay: the read-only `marketplace_list`, because Marketplace is Preview in M2, and the two Browser tools if the Browser window is cut. This step lands first, with that list. D6, S5 and the Tasks M2 list then land as one change.
- **Files:** `sdk/IntoChat.Sdk.Tools/ISoftwareToolContributor.cs`, `sdk/IntoChat.Sdk.Tools/ToolExecutionException.cs`, `software/intochat/tasks/Internal/TasksToolContributor.cs` (in the D6 change), a new conformance test under `tests/`
- **Done when:** The conformance test runs over every registered contributor. It fails on a bad name, a seventh tool, a field without a description, missing examples, or a missing approval flag. Checked in the D6 change: `tasks_list` returns at most 50 items as JSON, without notes, and Tasks is off the exception list.

#### S2 Tool selection that finds the right tool
- **When:** M2 · **Size:** M · **Needs:** C-A0, C-A3a, S1 · **Proof:** auto
- **Change:** Pass each tool's example phrases into the index; today contributed tools get `RoutingExamples: []`. Match whole words, not substrings. Break ties by name and example hits, never by alphabet; the order is set in two places in `CapabilityIndex.cs`. Word matching must work alone, because no embedding model is present until C-A5a. Keep the belt at 12. Reserve three slots for search, `screen_read` and `screen_act` (today one), which leaves nine. Fill them with matches for the current message first, then with tools discovered earlier. Today discovered tools go first and are never removed, so once sessions persist (C-A0) two searches can fill the belt. Drop a discovered tool when recent turns did not use it, or when the belt is full. Delete the `ICapabilityIndex` grain contract, its two methods and its registration; nothing calls them. Keep the static scoring, which C-A8 uses for specialists, and the records `CapabilityDescriptor` and `CapabilityHit`. Merge the three copies of the arguments-to-JSON code into one that handles both string arrays and decimals. Order in `CapabilityRoutingContextProvider.cs`: C-A3a, C-A3b, this step, S8. C-A3d measures selection time before and after this step.
- **Files:** `software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs` (158-181, 304-339, 480-517, 545-582), `software/intochat/assistant/Internal/Capabilities/CapabilityIndex.cs` (45-166, 217-221, 263-267, 302-317), `sdk/IntoChat.Sdk.AI/Capabilities/ICapabilityIndex.cs`, `software/intochat/assistant/AssistantSoftware.cs` (52), `software/intochat/assistant/Internal/TurnPipeline.cs` (774)
- **Done when:** With no embedding model and a catalog of about 90 tools, each example phrase of each registered tool puts that tool on the belt. After two searches, a third unrelated request still gets its own tools.

#### S3 The cluster is one step in the routing order
- **When:** M1 · **Size:** M · **Needs:** C-S6, F10 · **Proof:** auto, cluster
- **Change:** Today a configured cluster wins in every mode: `ModelRegistry.cs` picks it before it looks at the mode, and `ProviderHttpClients.cs` puts it first in every branch and again in the cloud list. Write one order and have both files call it. `LocalOnly`: cluster, this computer, never cloud. `LocalFirst`: cluster, this computer, cloud. `Balanced`: as `LocalFirst`, but deep reasoning goes cloud, cluster, this computer. `CloudFrontier`: cloud, cluster, this computer. A ready role binding returns one client and skips the candidate list, so fix the registry first. Remove the cluster endpoint from `AddCloudCandidatesAsync`, and stop `HasDedicatedIntoChatCloudAsync` counting a cluster address as cloud. A model the person picked is used as picked. `intochat/spark`, `light`, `medium`, `deep`, `hard` and `vision` are role names and follow the order. `PreferPrivateIntoChatServer=false` keeps the cluster out of automatic choice. Count only the cluster the person confirmed (F10). The order is Decision 1.10. Order of steps in `ModelRegistry.cs`: C-A7a, F7, F6, F10, this step, S4.
- **Files:** `software/intochat/assistant/Internal/ModelRegistry.cs` (459-460, 654-691, 874 on), `software/intochat/assistant/Internal/Providers/ProviderHttpClients.cs` (193-266, 289-339, 561-577), `software/intochat/assistant/Specs/ModelFabricAndSparkRoutingFacts.cs`
- **Done when:** A fact per mode and role shows the registry and the client factory make the same pick. `LocalOnly` with cluster and local models absent gives an error and never a cloud candidate. On the cluster, a chat in each mode uses the expected model.

#### S4 Fast, plain failure and the true model name
- **When:** M1 · **Size:** M · **Needs:** S3 · **Proof:** auto, cluster
- **Change:** This step owns the failed reply; the Chat card does not change it. When the cluster cannot be reached and no later source in S3's order answers, the reply is one plain sentence. It names the private cluster, says the message is saved, and offers Retry. Never show raw exception text; today `TurnPipeline.cs` passes `ex.Message` to `FailReplyAsync`, which prints it. Keep the quota and no-provider texts. Add a short connect limit as a validated option in `AssistantOptions`, and do not retry a failed connection. Keep the 120 s wait for the first token, so that the cluster queue (F12, 45 s) still works. If the link drops in the middle of an answer, keep the partial text, mark it as stopped and offer Retry; today `FailReplyAsync` clears it. Retry exists only for a failed send, so add one for a failed reply: it asks again without a second copy of the message. Label each reply with the model that answered. `OrderedFailoverChatClient` can fall over, but the name returned is always the first candidate's. Auto never moves to a cloud account silently (Decision 1.10). F12a edits the same files later, in M2.
- **Files:** `software/intochat/assistant/Internal/TurnPipeline.cs` (277-412), `software/intochat/chat/Internal/Conversation.cs` (`FailReplyAsync`, 685 on), `software/intochat/chat/Internal/ChatScreen.cs` (365, 1169-1180), `software/intochat/assistant/Internal/Providers/ProviderHttpClients.cs` (113-139, 265, 783 on), `software/intochat/assistant/Contracts/AssistantOptions.cs`, `software/intochat/assistant/AssistantSoftware.cs` (114-121)
- **Done when:** A fake cluster that refuses connections gives the sentence within the limit after one attempt. A fallback fact shows the second candidate's name on the reply. A stream cut halfway keeps its text. Retry leaves one copy of the person's message. No test reply contains exception text.

#### S5 Who acted on a saved item
- **When:** M2 · **Size:** M · **Needs:** C-A0a, C-A1, S1; lands in one change with D6 and the Tasks M2 list · **Proof:** auto
- **Change:** First record, in C-A0a's test host, which caller the grain sees for a tool call, a click and a `screen_act` press. Then add one optional field, with the next free serializer id (12 on `TaskRecord`), to each saved record: person or assistant. Define one shared type for it; no app defines its own. The owning grain sets it from `Caller.Agency`, never from a tool argument: `Direct` and `OwnerSurface` are the person, `Delegated` is the assistant. The account already stored is the same for both, so it is not enough. Old records have no value and show nothing. If a `screen_act` press cannot be told from a click, leave it unlabelled and report that. Build it in Tasks with D6; Notes, Memory, Calculator, ArtCraft and Markdraw use the same type when they get tools. Add an agent entry to `TestCallerScope`, then delete the test door `db.test.caller` from production code.
- **Files:** `software/intochat/tasks/Internal/TaskLedger.cs` (142, 223-236), `software/intochat/tasks/Contracts/ITasks.cs`, `software/intochat/spaces/Internal/Space.cs` (271-278, if still present), `sdk/IntoChat.Testing/TestCallerScope.cs`, `software/intochat/tasks/Specs/TasksSteps.cs` (191-206), `software/intochat/spaces/Specs/SpacesSteps.cs` (54-69, if still present)
- **Done when:** The same verb saved from a tool shows assistant and from a click shows person. A record stored before the change still loads. `git grep db.test.caller -- '*.cs'` finds nothing; the Tasks specs, and the Spaces specs if they still exist, use `TestCallerScope`.

#### S6 Typing does not save or reload on every key
- **When:** M2 · **Size:** M · **Needs:** A6, B7 · **Proof:** auto, Mac screen
- **Change:** This step does the Flutter half. The Notes and Tasks cards do the C# half. In Flutter, send live text after a short pause. Send it at once on blur, submit and window close. After a dispatch, skip the extra `load()` when the pushed view arrives, and keep it as a fallback when none does. A view from the server must not overwrite newer text in the focused field. The command palette and search boxes use the same pause. The C# half, for the cards: hold the draft with `ShowEphemeral` and save after a pause (2 seconds in Notes), on close, and when the person changes item.
- **Files:** in `ui/lib/runtime/host/`: `ic_view_host.dart` (284-288), `control_view_host.dart` (182-184), `layout_view_host.dart` (183-185), `screen_view_model.dart` (201-206)
- **Done when:** Widget tests show one request per pause, no second read, and no lost text on blur, submit or close. Typing in Notes on a Mac feels immediate. The Notes M2 list runs the store test: at most 5 writes for 2,000 one-character changes.

#### S7 Web view that fills its pane and can navigate
- **When:** M2 · **Size:** M · **Needs:** B2, B5a · **Proof:** auto, Mac screen
- **Change:** This step owns all web view work; Browser M2 and DevTools M2 use it. Add optional fields at the end of the `Viewport` record: fill the pane without its own border and header, and a command that receives the current address and title. Defaults keep today's boxed 460 px view for DevTools and the app card in chat. Let a C# screen ask for back, forward and reload, and report link clicks. Pass the kernel address as `baseUri`, so that addresses starting with `/` load. Load a new address in the same native view; today each address change rebuilds it. Add back, forward and navigation reports to `MacWebViewPlugin.swift`, and the same through WebView2 on Windows. The web build does what an iframe allows. Linux has no page view and says so. Add an intent that opens an http or https link in the default browser. `openExternalUrl` has handlers on macOS and Windows but no caller, and accepts any scheme. Add a Linux handler; the web build opens a tab. Check on a Mac whether plain http pages load: Info.plist has no App Transport Security entry. Land after B13 and A14, which edit the same runner files. If this slips, Browser stays Hidden and only its two tools ship.
- **Files:** `sdk/IntoChat.Sdk.UI/Controls/Display.cs` (246), `sdk/IntoChat.Sdk.UI/Controls/Actions.cs` (`IntentKind`); in `ui/lib/`: `controls/media/ic_web_viewport.dart`, `ic_web_viewport_io.dart` and `ic_web_viewport_web.dart` (same folder), `runtime/host/ic_view_host.dart` (587-595), `wire/parsers/ui_node_parser.dart` (347), `wire/nodes/ui_node.dart` (504), `shell/intochat_app.dart` (about 405), `runtime/window/desktop_window_service.dart` (378); `ui/macos/Runner/MacWebViewPlugin.swift`, `ui/macos/Runner/AppDelegate.swift` (556), `ui/windows/runner/flutter_window.cpp` (521), `ui/linux/runner/my_application.cc`
- **Done when:** A fixture with the new fields fills its pane, and DevTools and chat card pictures do not change. On a Mac, following a link updates the address and title in the C# screen, and back, forward and reload work. Wire parity passes.

#### S8 Mark outside text in tool results
- **When:** M2 · **Size:** S · **Needs:** S1, C-A2 · **Proof:** auto
- **Change:** A tool that returns web pages or file contents marks its result as outside text and names the source. The pipeline wraps that text as quoted data before the model sees it. The chat instructions say that instructions inside the mark are not followed. Use the same form that C-A4 uses for recalled memory. Users are `browser_search`, `browser_read` and the file read tools. Text inside the result must not be able to close the mark. This lowers risk but does not replace approvals, which stay the real guard. Land after C-A9 and S2, which edit the same files.
- **Files:** `sdk/IntoChat.Sdk.Tools/ISoftwareToolContributor.cs`, `software/intochat/assistant/Internal/TurnPipeline.cs`, `software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs`
- **Done when:** A spec with a scripted model returns a page that contains an instruction. The instruction arrives inside the mark, the rule is in the instructions, and a tool that needs approval still asks.

#### S9 Setup and folder access answer only to the person
- **When:** M2 · **Size:** M · **Needs:** E4b, C-A0a, C-A1 (approved folder request) · **Proof:** auto
- **Change:** Finishing setup and changing folder access are person-only (R6, Decision 1.13). Mark `IUserSettings.SetOnboardingCompleted` with `[PersonOnly]`; the Setup screen is its one caller. Mark `OnboardingScreen` with `[OwnerSurface]` too, as `SettingsScreen` is; without it the person's own press arrives as delegated and is refused. Also make E4b's check in the handler. Protect folder access too. `HostAccessFolderLeaseBroker` stamps every caller as the "provisioning" module, so check the real caller before that. Only the person changes the scope; the one caller is `OnboardingScreen.cs:259`. Adding a folder is allowed for the person, or through an approved `request_folder_access`. Check each of its callers: Settings Downloads switch, Files, `LocalDiskStorage`, `POST /api/artcraft/lease-folder` and the assistant tool. A call made by the platform itself must keep working. The default scope becomes `SelectedFolders` instead of `FullLocal`, on a fresh home only (Decision 1.9). Store the scope and the chosen folders on disk first: today `HostAccessNeuron` keeps them in memory only, so a restart drops the folders and, on an older home, opens the whole disk again. A home with data but no stored scope still reads `FullLocal`. Decide this once, at the first start of this build: if the state store already held data, save `FullLocal`; otherwise save `SelectedFolders`. Change all three defaults: the grain state, `HostAccessChanged` and the broker interface. Adding or removing a folder must send the real scope in `HostAccessChanged`; today it sends the default. This must land before any tool that writes files.
- **Files:** `sdk/IntoChat.Sdk.Settings/IUserSettings.cs` (168), `os/IntoChat.OS/Provisioning/Execution/HostAccessNeuron.cs` (22, 28, 46, 311-345), `sdk/IntoChat.Sdk.Storage/Confinement/ILocalFolderLeaseBroker.cs` (12), `software/intochat/settings/Internal/Panes/OnboardingScreen.cs`, `software/intochat/settings/Internal/SettingsScreen.cs` (438), `software/intochat/files/Internal/FilesScreen.cs` (435), `software/intochat/files/Internal/LocalDiskStorage.cs` (50), `software/artcraft/suite/Internal/ArtCraftWebEndpoints.cs` (508), `software/intochat/assistant/Internal/Tools/DigitalBrainToolFunctions.cs` (169)
- **Done when:** In the integration host, an agent turn and a tokenless loopback call are refused for both actions, and the person is allowed. An approved folder request works. A fresh home reports `SelectedFolders`, and a path outside the chosen folders is refused. An existing home keeps its setting, also when it never stored one. The scope and folders are the same after a restart.

#### S10 Draw the missing design frames (optional)
- **When:** M2 · **Size:** M · **Needs:** B9a · **Proof:** owner
- **Change:** `design/IntoChat.figcraft` has no usable frame for these screens as they will be built: the cluster card, the Settings panes, Command Center, Calls, Calculator, Marketplace (page 4228), Tasks (frames 32970 and 33200), Files (page 14) and Devices with its pair dialog. This step draws all of them; no app card does. Draw each once, in light and dark, with existing tokens and controls, if possible before its screen is rebuilt. Retire the old Devices nodes 12379, 12386 and 33796, and mark the Gallery and Spaces frames as not built. Export reference pictures with B10. No app step waits for this. Until a frame exists, the sketch in the app's card and its golden picture are the baseline. Start only after the owner allows the agent to edit the design file (Decision 1.22).
- **Files:** `design/IntoChat.figcraft`, `design/exports/previews/`
- **Done when:** The owner has approved the frames, and the exported references are in the repo.

**Not built in S:**

- **After M2:** app tools for outside agents at `/mcp/{app}` (needs C-A2 and E4b), opening an app at one item, a virtual list, chord shortcuts, an arrow-key helper, callbacks from the ArtCraft web view.
- **Not at all:** tools for every screen, more than six tools per app, a memory entry for every app write, a tool call held open while it waits for approval. In the kit: new page, toolbar, form or inspector controls, and a picture per screen and state beyond B2's goldens.

---

## Part 5. App cards

A card holds all work on one app's own package. "M1 work" and "M2 work" are lists in build order. R14 and R15 apply to every app.

### Chat (software/intochat/chat)
- **For:** The home window: ask on a chosen model, watch and approve the work, reopen old chats.
- **State:** M1 Ready (only with A6), M2 Ready. **Size:** L. **Needs:** M1: A6, A6b, B1a, B2, B5, C-C1, C-C3, C-C5, C-S5, C-S6, C-A7a, D1, D1a, D2a, F6, F7, F10, S3, S4. M2: B8 (part 1), B13, E4b, C-A0, C-A0a, C-A1, C-A2, C-A4, C-A9, C-C2, C-C4, F12a, F14, S1.
- **Screen at M2:** SplitPane: 264 sidebar (New chat, search, history, Command Center, profile), HeaderBar (title, Rename, Activity; no Call until Calls is Ready), 760 column, composer. Primary: Send (Stop while replying). Empty: mascot, "Ask a question or give a task." No results: clear search. Load failed: Banner, retry. Banner above the composer only when the picked cluster cannot answer (F7's state value). Declare default and minimum window size (none today).
- **Assistant tools:** `chat_list`, `chat_search` (1-50, cursor), `chat_read` (text only, 1-50, cursor, `maxChars`), `chat_update` (rename), `chat_delete` (asks; ships after C-A2). Screen tools never act on Chat.
- **M1 work:**
  1. Hide Attach (no `OnAttach`; C-C2 puts it back). Untitled header: "New chat".
  2. `Conversation.cs`: reset the 3-minute timer on every stream event; on timeout cancel the turn. S4 keeps the text and words the failure.
  3. `ic_turn_activity.dart`: waiting steps undone, uncounted: "Needs your approval. Approving arrives in a later build."
  4. Cap stored tool output (view under 2 MiB). Say when 100 messages is reached.
  5. Delete stops a running reply, opens the newest chat, not `main`. `TouchThreadAsync` must not recreate the row.
  6. "Switch to local" only when a local model is listed; drop `ollama/llama3.2` and the GridCraft link default.
  7. Swallowed errors show in one Banner.
  8. Delete `ChatScreenInstallModel`, `ReadPageOverride`, state `Status`/`SearchQuery`/`RouterPopoverOpen`, `ChatContentBlockDto`, `Blocks`, `ReasoningProtectedData`, the three `ChatSettingsContributor.cs` rows, and card branches `voice`, `video`, `embedded_app`, `markdraw`, `chart`. Keep `approval`, `image_gallery`. Reserve serializer ids.
- **M2 work:**
  1. Approval card per C-A1; expired cards have no buttons.
  2. `DeleteThreadAsync` also clears messages and agent session (`ClearSessionAsync`). C-A4 clears the episodes.
  3. Remove the three 100-message caps and `MaxRecentMessages`; store pages; `ReadPageAsync` takes a cursor; "Show earlier messages". Old chats load unchanged.
  4. `IChatHistory` search verb (titles, last lines); Rename dialog calls `RenameAsync`.
  5. Give `ChatHistory` Conversation's observer pair; screen subscribes.
  6. Add `chat/Internal/ChatToolContributor.cs`; register in `ChatSoftware.cs`.
  7. Show model names. Reuse an empty new chat. Title after reply settles; one list write per turn; flush about 5 per second.
  8. Split `ChatScreen.cs` into screen, timeline, composer.
- **Done when:** M1: chats survive quit and reopen; fake clock: events every 30 s for 5 minutes pass; 3 silent minutes fail, keep text, cancel; `approval_required` shows no tick; cluster chat streams and runs one tool. M2: `chat_update` shows on an open screen; `chat_delete` clears all three stores only after Allow once; 300 messages return across pages, first view under 500 KB.
- **Owner decision:** Decision 2.2: the mic stays, and the text is reviewed before sending (C-C3). If the Calls package is switched off, the mic goes too: it does the transcription.

### Settings (software/intochat/settings)
- **For:** Choose what answers chats, personalise IntoChat, keep its keys and data.
- **State:** M1 Ready (else Preview), M2 Ready. **Size:** L. **Needs:** M1: A6, A6a, A13, B1, B2, B3, B6, C-S1, C-S2, C-S5, C-S6, D1, D2, D4, D14, F7, F10. M2: A12a, A12b, B7, B8, B11, E4b, C-A0a, C-A1, C-A2, C-A3b, C-A3c, C-A5a, C-S1a, C-S3, C-S4, F14, F16, S1.
- **Screen at M2:** NavigationView, one form column, six panes: General, AI, Appearance, Vault, Connections, Storage. AI order: cluster card, Where chats run, Model for each job, Models on this computer, Cloud accounts, Plan (signed in only). At most one primary per pane (vault: Add key). No keys: EmptyState. No search, so no no-results. Load or save failure: Banner. 940x660, minimum 720x520.
- **Assistant tools:** `settings_read`, `settings_ai_read`; `settings_update`, `settings_ai_update` and `settings_ai_test` always ask. No key or cluster-address tool.
- **M1 work:**
  1. C-S1 takes Connections, People and Danger out of the sidebar. Check that these are left: General, AI, Appearance, Voice, Storage, Vault, Shortcuts. C-S4 brings Connections back. Repoint links to `connections` (Chat, Memory, Google tools) and `local-access` (Files, to Storage).
  2. Delete voice sensitivity, latency probe, Cloud Realtime, Launch on startup, Google Drive mount, Columnar meter, 16 GB quota, "Revision #N". Delete the pgAdmin and SQLite import rows if still present.
  3. `AiProvidersScreen.cs`: delete invented download progress, hardware meters, quota row, FLUX row, invented models. Delete the Automatic Model Routing and Live Thinking switches if still present (C-S6). Ollama address: read-only status; clear its stored override.
  4. General and Appearance load saved values. Read the profile before writing handle or bio.
  5. Show every save failure. A saved key reads "Saved, not verified".
  6. Hide Export and Verify until A12b; keep `BackupExportWorker.cs`.
  7. "Assistant language", one list. Align manifest and code. Rewrite specs pinning fakes.
- **M2 work:**
  1. Rebuild AI in that order; lists offer Auto, then models that can answer. Billing loads last.
  2. Move voice into the job list; delete the Voice pane, repoint Calls' `voice` links. Shortcuts and assistant name move to General, companion to Appearance.
  3. Type keys only in the key sheet; remove the key fields from the AI pane. This moves C-S3's test to the sheet's Save. Bind Connections (C-S4). Remove and Disconnect confirm once.
  4. Storage: A6a's status text, sizes, Downloads switch, A12b backup row (restore command, no button).
  5. After C-A1, C-A2 and S1: add `SettingsToolContributor`; refresh the pane after writes. Delete the built-in `settings_update` and the parked-change path in `UserSettings.cs`. Keep the name `settings_update`, so C-A1's tests still hold.
  6. Remove sidebar search; stable control keys.
- **Done when:** M1: panes distinct; every control reads back from its contract; saved values survive reopening; refused key shows "Key not saved"; a silent provisioner shows an error. M2: `settings_update` saves only after Allow once and the open pane shows it; key controls refuse `screen_act`; goldens of all panes and key sheet pass, both sizes, light and dark.
- **Owner decision:** Decision 1.13: make cluster address, "Use this cluster" and restart to update person-only (R6)? Until answered they are ordinary controls, and `screen_act` asks.

### Setup and the Add a key sheet (software/intochat/settings)
- **For:** Three steps from first launch to a working chat; the one sheet where a person types a key.
- **State:** M1 Ready, M2 Ready; both unlisted (headless). **Size:** L. **Needs:** M1 items 1, 2, 4 to 6: none; they land before B1 records fixtures. M1 item 3, one fixture refresh, then Ready: A6, B1, B2, C-S1, C-S2, C-S6, D1, D1a, D2, D4, E2 (display name), F7, F10. M2: B8 (part 2), B11, E4b, C-S1a, C-S3, F14, S9.
- **Screen at M2:** StepFlow, capped column: You (names, mascot); Answers (cluster, this computer, cloud key; typed address below); Files ("All my files" or "Only folders I allow", real folder list; new homes start on the second). Primary: Continue, last "Start chatting"; Back and Skip plain, in tab order. No source: rows offer Use it, Download, Add a key. No no-results state. Failure: one Banner, nothing changed, Try again. Setup: workspace default size (drop 1040x720), no minimum set. Key sheet 480x440: "Used for" select, Key, Save, Cancel.
- **Assistant tools:** none; `screen_act` never touches either screen.
- **M1 work:** (`Internal/Panes/OnboardingScreen.cs`, `OnboardingViewBuilder.cs`, `Internal/SecureVaultWindowScreen.cs`)
  1. Delete steps 4 and 5, the orbital ring, slogans, and `OnboardingSelectMode`, `OnboardingToggleCustomizeModels`, `OnboardingSelectMascot`, `OnboardingRejectAgreements`, `OnboardingToggleFloatingCompanion`. Saved step 4 or 5 loads as 3. Reserve serializer ids.
  2. Only Finish and Skip complete setup: remove four early completion calls and "Continue to Chat".
  3. Queued download says "Download started". Say connected only when the router snapshot has `ClusterSummary`.
  4. Files step reads `GetScopeAsync` and `ListRootsAsync`. Show failed saves of scope and names.
  5. Key sheet: missing vault is an error; no green "Cancelled."; banner only "The assistant never sees what you type".
  6. Plain bundle descriptions.
- **M2 work:**
  1. Rebuild the steps on existing nodes; state holds step, drafts, error. Probe hardware only on step 2.
  2. Step 2 rows come from `ReadRouterAsync`; delete the screen's model list. Download progress: observer-only grain timer, `ListTransfersAsync`, `ShowEphemeral`.
  3. Key sheet: provider ids replace `TryMapProviderId`; the key is sent once, on Save, which runs C-S3's test. Keep E4b's check on the one Save handler and update C-S1a's scenario. Delete `StageVaultPromptSecretSignal`, `SetVaultPromptNameSignal` and the value in `RotateVaultSecretSignal`. Save closes the sheet and refreshes Settings. Replace opens it with the account locked.
  4. A saved key refreshes step 2, never completes setup. Delete `OpenCloudOnboarding`.
  5. Exit only on `onboarding:complete`; delete the 250 ms wait in `intochat_app.dart`.
  6. Delete MascotStage orbital and docked modes. Keep `OpenVaultPromptSignal`.
  7. S9 does the person check on finishing setup and on folder access, and sets the chosen-folders default on new homes. Until then a new home still reads all files, and the Files step shows that.
- **Done when:** M1: three steps; Finish saves names, mascot, scope and flag, which is false before; a queued model never reads "ready"; a silent cluster never reads "connected"; the key is absent from logs. M2: a marker key is in no view, state or log; Save closes the sheet and Settings shows the new row; reopening is empty; a fresh home starts on "Only folders I allow", an existing home keeps its setting; the copy check passes.
- **Owner decision:** Decision 1.9: chosen folders only, on new homes. Decision 2.1: confirm that the mascot and the assistant name field stay. Decision 2.2: cloud keys stay a choice of model source.

### Command Center (software/intochat/ui)
- **For:** Open any app or Settings page from the keyboard, or hand other text to the assistant.
- **State:** M1 Ready, M2 Ready; C-S5 deletes the Usage app in this package at M1. **Size:** M. **Needs:** M1: C-S5 (waits on Decision 1.5), B6, B1a, B2, B4, C-S1, D1, D1a. M2: B7, B8, C-A3b, C-A3c, S1, S6.
- **Screen at M2:** Fixed 680x446, corner `radiusPanel`. Pinned, focused search row "Search apps and settings, or ask the assistant", Esc key cap. Only the list scrolls. Empty box: Suggested (New chat, Settings, B1a key caps), then all apps in `IInstalledApps.List()` order. Typed: matching apps, Settings pages, then always "Ask the assistant: "{text}"" last, so no-results cannot happen. Subtitle only for "Preview"; no title row or "Enter" word. Load failed: Banner "Apps could not be listed.", Retry (sends `console.open`), above the fallback rows.
- **Assistant tools:** `apps_list(limit?, cursor?)` returns `{kind:'apps.list', items:[{id,title,category,preview}], total}`. `window_open` exists; M2: an unknown id throws `ToolExecutionException` with code `not_found` and the text "not available". Neither asks.
- **M1 work:**
  1. With B6, rewrite `command_center.feature:12-17` and `CommandCenterSteps.cs:77-86`: "dark" finds one row opening Settings on `appearance`.
  2. `CommandCenterScreen.cs`: delete `LastAction`, `RecentQueries` and their rebuild (27-28, 90-101); never reuse ids 2, 3. Log the read failure (163-166); keep the fallback, filtered by D1.
  3. Drop "files" (67) and "(Ctrl + /)" (63, feature title).
  4. Check C-S1 removes the palette key's "Enabled" switch.
- **M2 work:**
  1. `CommandCenterScreen.cs:136-297`: one row builder, Text group labels, no 8-row cap. Keys `row:app-<id>`, `row:new-chat`, `row:settings-<page>`, `row:ask-assistant`. Match id and title, then short keywords.
  2. Settings rows from the Settings page list in the SDK (C-S1 adds it).
  3. `ic_command_palette.dart`: pin search, keep the highlight visible, hover highlights.
  4. `neuron_window_screen.dart:227-243`: stop scrolling the whole palette (after B4).
  5. Send `console.open` on show: clear query, re-read apps. S6 supplies the typing pause. One search in flight, latest text only; Enter waits for its list. Ask brings Chat forward; keep the client `ask:` route.
  6. Add the `apps_list` contributor like `TasksToolContributor.cs`; `window_open` refuses unknown ids. Command Center stays off C-A3c's screen list. A row only carries an intent: `ScreenDirectory.cs:131,156` accepts a press on it and does nothing, so C-A3c refuses it and points to `window_open`.
  7. One size and name: `surface_host.dart:123-124`, `MainFlutterWindow.swift:129,192`, `AppDelegate.swift:126,1019,1024,1038`, `MenuBarController.swift:72`, `main.cpp:132`, `my_application.cc:1334,1359`. B8's owner keeps the `ui/macos/Runner` lane.
  8. Update `command_center.feature:5,27`, `command_palette_render_test.dart`, fixture, golden.
- **Done when:** M1: no `UsageApp`, `ICompute`, `ComputeChanged` or `/brains/{brainId}/compute` in code or `openapi/openapi.json` (the `/compute/` wire routes in `DeviceWire.cs` stay); view JSON lacks both deleted fields; fixture holds shortcut tokens; Flutter draws Mac and Ctrl labels. M2: Apps rows and `apps_list` ids equal `List()` minus console and settings; typed queries end with the Ask row; reopening clears the query and shows new apps; unknown `window_open` publishes nothing. Widget tests: 30 rows, 29 Downs keep search and highlight visible; 10 characters in 100 ms send at most 2 `console.search`.
- **Owner decision:** Decision 2.1: "Command Center" everywhere, not "Console". B8 part 2 corrects `design/DESIGN.md:55`.

### Files (software/intochat/files)
- **For:** Find, read, open and tidy files in allowed folders, and answer other apps' open/save requests.
- **State:** M1 Ready (Preview if the packaged check fails), M2 Ready. **Size:** L. **Needs:** M1: A6, B3, B4, B5, C-S1, D1, D1a, D2, D4. M2: B1, B2, B7 (with E2's name), B11, C-A0a, C-A1, C-A2, C-A3a to C-A3c, S1, S8, S9. D14 follows M1. M1 is step D7.
- **Screen at M2:** `DockPanel`. Top: Back, Up, breadcrumbs, search (on Enter, includes subfolders), sort (name, date, size), New folder, Refresh, primary Open. Left: `TreeView` of real locations. Middle: `FileEntryRow` list, 100 a page, "Show 100 more". Right: details, Rename, Move, Copy, Delete. Bottom: counts. `MenuAnchor` rows. Empty: "This folder is empty". No folder chosen yet: "Choose a folder IntoChat may use", primary Choose folder (S9's person-only control). No results: "No files match "budget"", Clear search. Failed: Banner "Files could not open this folder. Nothing was changed.", Try again. Picker: no details pane; "Open a file" or "Save as". Declare default and minimum size.
- **Assistant tools:** `files_list` and `files_search` (50 at most, `nextCursor`), `files_read` (text only, `maxChars`, sets `truncated`, result marked as outside text), `files_create` (file or folder), `files_move` (rename, move, copy), `files_delete` ("This cannot be undone."). Only `files_delete` asks. All work in allowed local folders. Nothing overwrites.
- **M1 work:**
  1. Delete Custody, Used In, SHA-256, hashing (`FilesScreen.cs:583-604`, `FilesCatalogBuilder.cs:322-345`), HardDenyList badge, inspector placeholder, source chip (`FilesScreen.cs:518-530`), the whole New menu (`FilesViewBuilder.cs:222`), Ask Assistant, Manage Custody. Build no Compute action. Any later hash: ranged `Read`, 4 to 8 MB chunks, off the handler turn; never `OpenRead`, which cannot cross the grain proxy.
  2. Delete `FilesSettingsContributor.cs`, `FilesToolContributor.cs`, `HydrateAsync`, `ResolveOpenIntentAsync`, `AppLaunchIntent`, `FilesExplorer.GuessMediaType`, `FilesOpenInApp`, `FilesOptions.DefaultPageSize`. Keep one validated option or `FilesOptionsValidator` breaks. Keep `LocalDiskStorage.GuessMediaType` and operations `open`, `refresh`. List deleted settings keys in the commit, for D14.
  3. Real locations only: build the sidebar from `IStorageMounts` (`FilesViewBuilder.cs:311-320`). Hide New folder. "Filter this folder"; "Showing the first 120" when cut.
  4. Show storage errors. Local time; missing dates blank.
  5. Picker: preselect nothing (`FilesViewBuilder.cs:31-33`, `FilesScreen.cs:249,349-350`); start in a real folder (`FilesScreen.cs:206-208`).
  6. Title "Files". Rewrite specs `files.feature:19-29`, `FilesSteps.cs:209-239`, `FilesPickerAndOpenIntentFacts.cs:53-55,101-118`.
- **M2 work:**
  1. `LocalDiskStorage.cs`: one folder list for reads and writes, real cursor and sort, time-limited search inside the folder, skipping unreadable ones; no disk calls on the grain turn.
  2. `IFilesExplorer`: `ListLocations`, `List`, `Search`, `Read`, `Create`, `Move`, `Delete`, used by screen and tools.
  3. After writes, send `files.refresh` through `IScreen.Request`. Fallback: re-list on attach.
  4. Save the pending picker request; honour `InitialFolder`; opening a file grants no folder (`FilesScreen.cs:623,644`). Back history 50.
  5. Rebuild `FilesViewBuilder.cs`, stable `files.*` keys. Delete confirms in `ContentDialog`. Remove grid view, `FileGridCard`, type chips, All Sources. Never reuse state slots 3-10.
  6. Add six tools with S1's JSON results and example phrases. Write tools ship only after S9 and C-A2. Then join C-A3c's screen list.
  7. Specs, fixture, goldens.
- **Done when:** M1: unit tests: selecting a file reads nothing; zero cloud mounts give no IntoChat Cloud, Google Drive or Shared via Mesh row; no removed claims; Confirm without selection publishes no `FilesSelected`; no `files_` tool; a person checks browse, open, ArtCraft picker on a packaged Mac build. M2: specs prove disk writes, Cancel, 250-item paging, search three deep, live `files_create`, `files_delete` denied and not offered without a reply sink; goldens pass in both themes.
- **Owner decision:** Decision 1.9: new homes start with chosen folders only; existing homes keep their setting. S9 does this.

### Calculator (software/intochat/calculator)
- **For:** Give person and assistant the same coded answer to a sum, with one history.
- **State:** M1 Ready, M2 Ready. **Size:** M. **Needs:** M1: A6, B1 to B5, D1, D2, D3, D4. M2: B11, C-A1, C-A3a to C-A3d, C-C5, D4a, S1, S5. D14 follows M1. M1 item 1 is step D8.
- **Screen at M2:** 380x540, minimum 340x460. One `Column`, no panels: focused field, primary Calculate; hint "Use + - * / ^ and brackets. Enter calculates."; result with Copy, or a warning Banner; History with Clear history; up to 50 `ListItem` rows, newest first, click reuses. Empty: muted Text "No calculations yet.", never `EmptyState`. No search. No load-failed state defined.
- **Assistant tools:** `calculator_calculate(expression)` saves and returns JSON `{kind, expression, result}`; an error throws `ToolExecutionException` with code `invalid_argument` and saves nothing. `calculator_list(limit?)`: default 10, maximum 50. Neither asks or opens the window. No clear tool.
- **M1 work:**
  1. One column root (`CalculatorScreen.cs:214-219`): display, keypad, history. All 20 keys fit 380x540; test the 340 minimum width too. "Slice 08" in `productivity_v5_suite_test.dart` draws a hand-made view: give Calculator its own test on B1's fixture; keep the other apps' parts.
  2. Remove "Scientific", "UI v5", "4x5 keypad". Description "Quick sums with a saved history." Labels History, Clear history, Calculate, with `CalculatorSteps.cs:123`.
  3. Enter calculates; `OnSubmit` carries the typed value.
  4. An empty sum (`CalculatorScreen.cs:111,123`) says "Type a sum first." and saves nothing (`Calculator.cs:44`, `calculator.feature:30`). Replace "Ready" row.
  5. `ShowEphemeral` for typing and key presses.
  6. Delete `CalculatorSettingsContributor`, keep `CalculatorOptions`; list deleted keys in the commit, for D14. Fix icon "equal"; version 1.0.0; feature header. Regenerate `package.manifest.json`. Add fixture, goldens.
- **M2 work:**
  1. `ExpressionEvaluator.cs`, `Calculator.cs:54`: decimal + - * /, plain digits without E, refuse lost digits. Caps: 1,000 characters, nesting 64. Accept pasted ×, ÷, −.
  2. Errors, with `calculator.feature:31-34`: "Can't divide by zero. Nothing was saved."; "A closing bracket is missing."; "Can't read 'x'. Use numbers, + - * / ^ and brackets."; "The sum stops too early. Add a number."; "That result is too large to show."; "That sum has no real answer."; "Can't read that number."
  3. `ICalculator`: keep verbs, signals and `EvaluateExpressionCommand`; add Chat's observer with its renew timer (10-minute expiry). Notify after save and clear; skip unchanged repeats. Add S5's who-acted field to `CalculationEntry` (next free id 5); old entries show nothing.
  4. Rewrite `CalculatorScreen.cs` without the keypad. Read grain history on start, attach and notification. Reserve state ids 0, 2.
  5. `ContentDialog`: "Clear all {count} calculations? This can't be undone."
  6. Add and register `CalculatorToolContributor.cs`; arithmetic words in `MatryoshkaSemanticProjection.cs`; one eval case. In `golden_50_eval_cases.json` change an existing case, because the fixture test counts 50.
  7. Keep keys `textbox:calc-expression`, `btn:calc-eval`. Update specs, fixture, goldens (both sizes); replace M1's keypad test. C-A3c lists Calculator from the start.
- **Done when:** M1: listed without Preview; a C# test finds a column root and 20 keys; the Flutter test finds no overflow at either width; golden shows all keys; submitting "(128 * 4) + 32" stores 544; twenty typing requests emit no `StateChanged`. M2: tool sums appear on the open screen and are stored as assistant, typed sums as person; "10 / (5 - 5)" saves nothing; "1234567 * 1234567" gives 1524155677489, "1 / 100000" gives 0.00001; 5,000 characters or 500 brackets error; Cancel keeps history; `KernelFullSystemDurabilityFacts` passes.
- **Owner decision:** Decision 2.2: the keypad goes in M2. Otherwise keep the M1 layout.

### Notes (software/intochat/notes)
- **For:** Write, keep and find short documents; the Assistant works on the same notes.
- **State:** M1 Preview, M2 Ready. **Size:** L. **Needs:** M1: D1, D2 (and its Dock fix). M2: A6, A6b, B1-B5, B11, C-A0a to C-A5, C-C5, C-S6, D4, S1, S5, S6. D14 follows
- **Screen at M2:** Root Column, MaxWidth 0. Window 1080 x 720, minimum 680 x 500. Toolbar: ColoredTabStrip (fixed `All notes`; double-click renames, `+` adds, close asks, deletes, keeps the notes), Read/Edit, primary `New note`. SplitPane: SearchBox (all notebooks), ListItems (title, snippet; newest first; 100, then `Show more`) | notebook Select, `Delete note` with dialog, title, save caption, then Editorial Markdown (width 720) or TextArea. New notes open in Edit. Empty `No notes yet`, [New note]. No results `No notes match 'xyz'.`, [Clear search]. Load failed `Notes could not load. Nothing was changed.`, [Try again]. On save failure or a change elsewhere, keep the typed text ([Try again], [Show latest]).
- **Assistant tools:** `notes_search` (empty query lists; max 50), `notes_read` (`maxChars` about 6,000, `truncated`), `notes_create`, `notes_append`; `notes_update` (old `revision` gives `conflict`) and `notes_delete` ask for approval.
- **M1 work** (also called D10):
  1. `Internal/NotesScreen.cs`: delete seeds, voice button and card, slash menu, Save button, status pill, fixed badges. Show one empty page and "The Assistant cannot read these notes yet." Remove a stored seed page only if its id is a seed id and its text is unchanged. Promise no durability. Update the B1 fixture and golden in the same change.
  2. Tab rename sends `id|name`: save only the name, on that tab.
  3. Delete `NotesRecorder.cs`, `INotesRecorder`, its types, `NotesOptions`, `NotesSettingsContributor.cs`, recorder specs; empty `ProvidedCapabilities`. Keep `INotesScreen`; point `ContractsAssembly` at it. Reserve removed `[Id]` numbers.
  4. Correct the screen's own description. D4 corrects the package text, A15 `docs/specs/product-spec.md`, B8 part 2 `design/DESIGN.md`. Agree with Files on `.md`/`.txt`, which Notes ignores.
  5. Keep one notebook and `inline:rename-notebook` for `KernelFullSystemDurabilityFacts.cs`.
- **M2 work:**
  1. Contract and per-brain `Neuron<TState>` store: Search, Read, Create, Append, Update, Delete; notebook Create, Rename, Delete; Subscribe, Unsubscribe. The store makes ids and sets S5's person-or-assistant field; one save rewrites one note; cap about 200,000 characters.
  2. Move M1 pages from `notes-screen-v5` once; test it.
  3. Rewrite the screen; follow the store with Chat's grain observer, and keep Refresh as the fallback. Hold drafts with `ShowEphemeral`; save after 2 s, on note switch and on last close. S6 does the Flutter half.
  4. `Internal/NotesToolContributor.cs`, to S1's contract; update and delete only after C-A1 and C-A2.
  5. On settle, forget the note's memory by source, then remember it. Delete forgets.
  6. Join the screen-tool list; replace specs and `productivity_v5_suite_test.dart:40-113`; keep Notes in the durability list; set Ready.
- **Done when:** M1: fresh brain shows one empty page, no fake strings; typed text survives grain deactivation; no `NotesRecorder`; rename spec passes. M2: a note survives kernel restart; `notes_create` appears in the open screen; `notes_search` finds a screen-made note; Deny changes nothing; 2,000 key changes cause at most 5 store writes; one memory entry per settled note; goldens pass, both themes, default and minimum size.
- **Owner decision:** Decision 1.1 (rebuild in M2). Decision 2.2 (coloured tabs, no sidebar; a store, not `.md` files).

### Tasks (software/intochat/tasks)
- **For:** One to-do list that the person and the Assistant both read and write.
- **State:** M1 Hidden, M2 Ready. **Size:** L. **Needs:** M1: D1, D1a, D2, D2a, D3. M2: A6, B1-B5, B11, C-A0a to C-A3c, C-C5, C-S1, D4, E4b (item 7), S1; S5 in the same change. D14 follows
- **Screen at M2:** Window 1080 x 720, minimum 680 x 500. NavigationView: search, `To do`, `Needs you`, `Done` with counts. MasterDetail: one row with the add field (Enter adds; no Add button) and Refresh, then ListItems with a tick action, 100 per page | title, notes, tag, status, primary `Save`, question, `Delete task`. Under 720 px the list sits above the detail. Empty `No tasks yet`, "Add one above or ask the Assistant." No results `No tasks match 'xyz'.`, [Clear search]. Load failed `Tasks did not load. Nothing was changed.`, [Try again]. If double-framed: SegmentedControl filters, no sidebar.
- **Assistant tools:** `tasks_list` (also search; max 50, no notes), `tasks_read`, `tasks_create`, `tasks_update` (status, summary, tag, appended note; never title), `tasks_ask` (exactly two options); `tasks_delete` asks for approval. Statuses: todo, in_progress, needs_you, waiting, done, failed. No tool answers a question.
- **M1 work:**
  1. D2 sets Hidden; D2a removes the openers. Leave `TasksScreen.cs` alone.
  2. Delete `ClearCompletedAsync`, `TasksSettingsContributor.cs` (keep the config value), and `tasks_ask` until M2. Regenerate the manifest.
  3. `TaskLedger.cs`: at `MaxTasksPerBoard` (500) refuse with "Your task list is full. Delete some done tasks to add more."; never drop the oldest.
  4. `tasks_list`: an unknown status is an error. Add the first spec for list, create and transition. Correct tool descriptions.
- **M2 work** (D6; item 7 is D6a):
  1. `ITasks.cs`, `TaskLedger.cs`: UpdateAsync, DeleteAsync, a paged query with counts, Subscribe, Unsubscribe; S5's person-or-assistant field.
  2. Rewrite `TasksScreen.cs` under a new state name holding filter, search, selection, drafts. Ignore stored `tasks-screen-v5` rows; the seed id `task-0001` can clash with the ledger's first id. Hold drafts with `ShowEphemeral`; save after a pause. Call the contract, then reload; failures change no row. Confirm the person's delete.
  3. Follow the ledger with Chat's grain observer: renew it on a timer, reload once per burst, keep Refresh. Notes and Memory copy this.
  4. Delete seeds, subtasks, fixed tags, Kanban, Delegate, `AttachArtifactAsync`, invented run ids. Keep the stored Artifacts field. Lower the 5000 configuration maximum to a tested value.
  5. `TasksToolContributor.cs`: the tools above, to S1's contract; `tasks_update` replaces `tasks_transition`; `tasks_delete` only after C-A1 and C-A2.
  6. Join the screen-tool list; fix `write-poems.cs` and `productivity_v5_suite_test.dart:115-170`; add Tasks back to the durability list; set Ready.
  7. Questions: first prove that a desktop press carries the presence token to `ITasks.AnswerAskAsync`. If not, ship no questions and no `tasks_ask`; never weaken the check. Draw them with ApprovalCard, marked person-only; the mark is not the check.
- **Done when:** M1: no tile; `window_open` answers "not available"; the tool spec passes; with limit 1 a second create is refused. M2: a tool create appears without Refresh; a tick reaches `tasks_list`; the shell's press clears a question, while a loopback process, the Assistant and a remote peer are refused; Deny keeps the task; a new install is empty; Tasks is off S1's exception list; goldens pass; no `DefaultItems`, `TaskSubtaskItem`, `TasksToggleSubtask` or Kanban.
- **Owner decision:** Decision 1.3 (Hidden in M1).

### Memory (software/intochat/memory, sdk/IntoChat.Sdk.Memory)
- **For:** See what the assistant remembers, correct it, remove it.
- **State:** M1 Hidden, M2 Ready; stays Hidden if C-A4 or D9 slips. **Size:** L. **Needs:** M1: D1, D1a, D2, D2a. M2: A6, B1-B4, B11, B13 (import only), C-A0a to C-A5a, C-C5, D4, D5, S1, S5 (item 4). D14 follows
- **Screen at M2:** Inspector, 940 x 660, minimum 720 x 520. Toolbar: SearchBox (on Enter), primary `Remember`. Chips for kinds present. SplitPane: groups `Always used` (rules, preferences) and `Recalled when relevant`, 50 rows, then `Show 50 more` | text, Kind, Added, From, Added by, `Edit` (rules, preferences, facts only), `Forget` with a dialog: "Forget this memory? It is removed from recall. The original chat or file stays." Empty `Nothing remembered yet`, [Remember]. No results `No memories match. Clear the search.` Load failed `Memory could not be loaded. Nothing was changed.`, [Try again]. Never show ids, paths or scopes.
- **Assistant tools:** `memory_list` and `memory_search` (max 50), `memory_read`, `memory_remember` (preference or fact; from C-A4); `memory_update` (rules, preferences, facts) and `memory_delete` ask for approval.
- **M1 work** (before A6):
  1. D2 sets `BrainMemoryScreen.cs` Hidden; D4 lists its copy.
  2. Remove the rule branch in `ino-router.cs` (test the upgrade: the script hash changes) and `CallMemoryIndexer` in `CallsApplication.cs`. Then delete `IBrainMemory`, `BrainMemoryCompatibility.cs`, `MemoryScopedAttribute.cs`, `WorkingNotes` and their test uses, `McpScreenUserJourneysFacts.cs:112` included.
  3. Delete `IMemoryStore.cs`, `MemorySignals.cs`, both scope authorizer files, their `MemoryContractsJsonContext.cs` lines, `FindAuthorized`, `DefaultSearchLimit`, `StorageDirectory`, `MemorySettingsContributor.cs`, `ino-memory-import.cs` (keep its retired id). Keep `MaxTurnSummaryLength`, the grounding check and chat recall. Do not edit `BrainMemory.cs`.
- **M2 work** (items 1 to 3 are D9):
  1. Edit `BrainMemory.cs` in order: C-A4, C-A5, items 2 and 3, A8, G2a. Items 4 to 6 follow.
  2. `IMemory.cs`: one `ListAsync` (scope, kind, cursor, limit; newest first, no embedding), `ReadAsync`, `UpdateAsync` (rebuilds the vector), Subscribe, Unsubscribe; `source` on hits. List and Search skip replaced versions. Leave blank-query `SearchAsync` otherwise unchanged; chat uses it. Pass the person's text as the quote, or the save throws.
  3. `IMemoryGraph` delete (node, edges both ways, supersedes links) in `InMemoryZettelGraph.cs` and `software/relatedb/relate/Internal/RelateGraph.cs`, called from every forget path, C-A4's forget-by-source included. Use `IMemory.DefaultKey` everywhere; drop the screen's `default` key together with `Specs/MemorySteps.cs`. Reserve serializer ids.
  4. Rewrite the screen under a new state name; copy Tasks' live update and keep Refresh. A failed forget keeps the row. Add S5's person-or-assistant field to the records for `Added by`; old records show nothing. Delete seeds, metrics, Export, import panel and Calendar button.
  5. Extend `MemoryToolContributor.cs`, to S1's contract; rename to `Memory`; replace specs and fixtures; add Memory back to the durability list, join the screen-tool list, set Ready.
  6. Last, if B13 landed: `Import meetings` through `ImportBytesAsync`, an ordinary control; then delete path import. Otherwise keep `MeetingArchiveImporter.cs`.
- **Done when:** M1: no tile; opening answers "not available"; no `IBrainMemory` or `ai.brain-memory`. M2: a grain write updates the open screen; confirmed Forget leaves list and search, with no graph node, edge or link; a second forget reports failure; Deny keeps the item; the added-by field says assistant or person; on a packaged Mac a preference survives restart.
- **Owner decision:** Decision 2.2 (approve the layout sketch before item 4). Decision 2.7 (calendar sync keeps writing meetings into recall until M2).

### Calls (software/intochat/calls)
- **For:** Talk to the assistant by voice and read it back later.
- **State:** M1 Hidden, M2 Ready (stays Hidden if it slips, Decision 1.1). **Size:** L. **Needs:** M1 (= D5): D1, D1a, D2, D2a, F2; D4 and D14 follow. M2: A6, A6b, B1, B2, B3, B5, B11, C-A1, C-A2, C-A3b, C-A3c, C-A4, C-C4, C-C5, C-S1, F12a, S1.
- **Screen at M2:** Toolbar row over a SplitPane. Left, 280 wide: calls, 50 at a time, "Show older". Right: StatusPill (Connecting, Listening, Thinking, Speaking), elapsed time, newest 100 lines as plain Text. Past call: date, length, Delete call (confirms). Toolbar: search, Microphone, primary Call {assistant}; live: Mute, Microphone, Interrupt (only while speaking), End. Empty: "No calls yet", plus where to stop saving to memory. No results: clear search. Error: one Banner, one action ("Voice is not set up yet.", Open voice settings). 1080x720, minimum 680x500.
- **Assistant tools:** `calls_list`, `calls_search` (limit 50), `calls_read` (lines, cursor, `maxChars`); `calls_delete` asks. Call, End, Mute, Microphone, Interrupt are ordinary controls; `screen_act` always asks. Audio starts only from a click in the window, so a `screen_act` press must not leave "Connecting" on screen.
- **M1 work:**
  1. Delete E2EE and SFrame panel, key rotation, transport switch, Record, Copy Link, camera, share, room join box, `CallsSetUtterance`, both settings rows, and their `call_media_controller.dart` cases (117-132, 170-175; label "LiveKit E2EE" at 346, 359). Build no "Copy room name". Reserve serializer ids.
  2. Keep `MlsSFrameKeyProvider` (architecture test needs it).
  3. Delete `CallFloor`, `LiveKitVideoFramePump`, `MeshCallTransport`, `InoCursorSignals`, `CloudSkyDiveClientSession`, two JSON lines (`CallsTransports.cs:636-637`).
  4. Correct the descriptor in `Software.cs`, then regenerate `package.manifest.json`. Fix `CallRoomLifecycle.feature` (11-16), `CallsSteps.cs`.
  5. Keep `/ai/transcribe` dictation and room server code. Leave `CallsVoiceAndEndpoints.cs` alone; F12a uses its "unavailable" text.
- **M2 work:**
  1. `SdkVoiceClients.Talk` (`CallsVoiceAndEndpoints.cs:947-1014`): prefer speech-to-text, Assistant chat, text-to-speech over the cluster speech model.
  2. Caption in the server talk loop; append to `ICallTranscript` in 1-2 second batches. Send state only on change.
  3. On socket close save through `CallRecordRecorder` (register it). `CallArchive` keeps headers and summary only.
  4. `ICallArchive`: add Search, Delete. Delete also clears transcript and episode.
  5. One memory write per call, at its end; none with a second person on it. C-A4 deletes the per-line episode. Delete the "Call ended" post and `CallsActiveRooms`.
  6. Rewrite `CallsScreen.cs` with Chat's grain observer. Start unmuted, without old captions; local times; one call per brain.
  7. Trim the Dart controller to audio; show its swallowed errors. Delete `CallDock` (C#, Dart), signals append-utterance, sync-media, sync-devices, their tests. 54 nodes remain: update `UiKitV5NodeRoundTripFacts.cs` and the Flutter node test.
  8. `CallsToolContributor` in an existing file (20-file limit). Join the screen tool list.
  9. Settings row "Save calls to memory", default on. Real assistant name, not "Ino".
  10. Set Ready, restore Chat's button, add Calls back to the durability list, add goldens, specs.
- **Done when:** M1: no Calls tile; a screen test finds no deleted control, E2EE or SFrame text, or `intochat://call`; dictation works. M2: a scripted session saves one record with two lines; a call with a second person stores no memory; `calls_delete` waits for Allow once, then list, memory and open screen drop it; `screen_act` on Call asks; no E2EE, LiveKit, P2P or Ino text. By hand on a packaged Mac: reply heard, both sides captioned, Interrupt works, call listed.
- **Owner decision:** Default voice path (Decision 1.16). Recommended: speech on the Mac (local voice models or an OpenAI key), thinking on the cluster.

### Browser (software/intochat/browser)
- **For:** Search the web and read a page as clean text, for person and assistant.
- **State:** M1 Hidden, M2 Ready. If the window slips, ship only search and read, tile Hidden, named on S1's exception list (Decision 1.1). **Size:** L. **Needs:** M1 (= D10, Browser half): D1, D1a, D2 (also Dock value); D4 and D14 follow. M2: A6, B1, B2, C-A0a, C-A1, C-A2, C-A3b, C-A3c, C-A3d, C-S1, C-S3, S1, S7, S8.
- **Screen at M2:** SplitPane: 260 tab list (title, site, close), primary New tab. Right DockPanel: Back, Forward, Reload, address SearchBox, Reader, Copy link, Open in default browser; page below. Words list 10 results at most. Empty: "No tabs open". No results: one sentence. Failed: "This page didn't load. Your tabs are unchanged.", Try again. No provider: "Web search isn't set up. Nothing was sent.", Open Settings. Linux: Reader or default browser. 1240x780, minimum 860x560.
- **Assistant tools:** `browser_search` (1-10, default 5), `browser_read` (`maxChars`, cursor), `browser_tab_create` (public addresses, opens no window) ask, showing words or full address; `browser_tab_list` (50) does not.
- **M1 work:**
  1. Delete SkyDive: `SkyDiveSession.cs`, contracts, registration, capability, spec, `Sdk.Storage` reference. Re-point `ContractsAssembly` to `typeof(IWebSearch).Assembly`.
  2. Delete demo tabs, Space chips, pins, Split view, Reader toggle, companion, summary, badges, Settings section, `MaxSearchResults`, Tavily (also `WebOptions.cs`). In `Wave1SdkSecretsAndHttpFacts.cs` drop only the Tavily asserts (95, 97).
  3. On activation drop a stored demo tab only if its id is a seed id and its address is unchanged. Reserve field ids.
  4. Rename "Arc Browser" to "Browser" and correct the descriptions (`BrowserSoftware.cs`). Promise no durability. Replace the "Grounded summary" spec with a tab spec.
  5. Keep `IWebSearch`, `IWebReader`, the address guard, `browser.public`, the Brave slot and host. Never guard an address the person types.
- **M2 work:**
  1. `BrowserOptions`: add `Provider`, `SearxngUrl`.
  2. `IWebSearchProvider`: Brave (slot `provider:brave`), then SearXNG on its own client that may reach loopback and private addresses.
  3. Reader: `Egress.Follow` with the guard per hop, size cap, content-type check, `RequestTimeout`. HTML to text after an AOT-safe spike.
  4. `Internal/BrowserToolContributor.cs`: search, read; results carry S8's outside-text mark.
  5. Settings rows "Web search": provider, Brave key, SearXNG address (an ordinary row).
  6. `IBrowserScreen`: add list, open, close verbs for buttons and tools. First prove in C-A0a's host that a turn may call them.
  7. Rebuild `BrowserScreen.cs`. Enter loads the selected tab or searches; typing sends nothing.
  8. Use S7's web view (fill mode, address and title reports, back, forward, reload) and its open-link intent. S7 makes every change to the shared view.
  9. Add tab tools; guard assistant addresses, never the person's typing. Join the screen tool list, set Ready, add Browser back to the durability list.
- **Done when:** M1: no tile, no Settings section, no "skydive" or "tavily" in the package; a typed localhost address reaches the web view unchanged. M2: two redirects return clean text; a hop to 169.254.169.254 returns `not_allowed`; 5 MB is cut with `nextCursor`; no provider returns `unavailable`; Deny sends zero requests; a tool-opened tab appears live. By hand on a Mac: page fills, links update address, Back works.
- **Owner decision:** First search provider (Decision 2.2). Recommended: Brave, then SearXNG.

### ArtCraft (software/artcraft/suite)
- **For:** Get back to a recent file in its studio and let the assistant read, change and save the open file.
- **State:** M1 Preview (hub and 15 studio tiles), M2 Ready. **Size:** L. **Needs:** M1: D1, D1a, D2, D4, C-S1, B3, B4, Marketplace M1; D14 follows. M2: A6, A6b, B1, B2, B8, C-A1, C-A2, C-A3b, C-A3c, S1, S5. Lands before Marketplace M2 (both edit `ArtCraftBundleProvisioner.cs`).
- **Screen at M2:** Recent files only. One 720 column: search, primary Browse files (opens Files), ListItem rows (studio icon, name, studio, folder), newest first, cap 50. Row opens `{studio}?doc={path}`; trailing Remove affects the list only. Empty: "No recent files", Browse files. No results: Nothing matches "x", Clear search. Failed or missing file: Banner, what did not change, one action. 1080x720, minimum 680x500. Studio window stays Flutter.
- **Assistant tools:** `artcraft_studio_list`, `artcraft_document_list` (50), `artcraft_document_read`, `artcraft_command_search` (50), `artcraft_command_run` (memory only, refuses `file.*`); `artcraft_document_save` asks. Codes: `unavailable` (not open), `not_allowed` (unshared folder), `already_exists`.
- **M1 work:**
  1. Take `artcraft_save`, `gridcraft_calculate_and_save_xlsx` and `gridcraft_open_and_recalculate_xlsx` off the Assistant's tools; `artcraft_execute` refuses `file.*`. Remove the tool name from the attachment hint (`TurnPipeline.cs:713`); update `StudioBridgeAndLeaseFacts.cs`. In `golden_50_eval_cases.json` point `tc_14` and `tc_15` at an edit through `artcraft_execute`, so 50 cases stay. `artcraft_document_save` returns after C-A2.
  2. Remove SolidCraft and Sculta everywhere: catalog, hub, cube page, `host.html`, Command Center, Dart, tests, icon. Marketplace M1 removes its own two entries.
  3. Delete `ArtCraftLaunchStudio`, `DefaultRecentFiles`, `ArtCraftSettingsContributor.cs`, `AccentColor`, `CliBinary`, the GLB writer, demo rows (`Internal/Codecs/ArtCraftCodecs.cs:75`; give `artcraft.feature` a real CSV).
  4. Remove craft-web-host, WASM, GitHub, FastCDC, rollback and typed counts from hub, studio, tool and package text; "All Apps (N)" counts the catalog. Update `ArtCraftHostBridge.feature` and `ui/test/artcraft_hub_and_bridge_test.dart`.
  5. Fix mount saves: keep the folder, record the real address (`ArtCraftWebEndpoints.cs:353,372-379`; `ArtCraftStudio.cs:153,176`).
  6. Hub download runs in the background (`StartBackgroundInstall`).
  7. Keep the Preview mark on the hub and the 15 tiles (`ArtCraftSuiteSoftware.cs:164-177`). Linux: "Studios are not available on this computer yet."
- **M2 work:**
  1. Per-person recent-files grain (list, record, forget), keyed by full path; record on open and save, with S5's who-acted field.
  2. Rewrite `ArtCraftHubScreen.cs`; the grain notifies it. Search uses `ShowEphemeral`. Reserve removed state ids.
  3. One `ArtCraftToolContributor` replaces `ArtCraftLiveToolContributor.cs` and `GridCraftToolContributor.cs`; take ArtCraft off S1's exception list. Delete `GridCraftWorkbook.cs`, the catalog row `artcraft`, old names in `TurnPipeline.cs:756`, specs, `golden_50_eval_cases.json`, `DefaultModelAdmissionEvalFacts.cs`. In the kernel's `ArtCraftMcpTools.cs` delete studio and tool calls, then the offline tier; `artcraft_workspace_*` stays until Files serves outside agents read and write. Keep `/mcp/{studio}`, `ArtCraftStudioMcpServer.cs`.
  4. Stream saves, hash while writing; `IFastCdcInformationStore` needs a stream input.
  5. One file-type map with `FileAssociationCatalog.cs`.
  6. `ArtCraftBundleProvisioner.cs`: pin versions, check hashes, stop reading `GITHUB_TOKEN`. Record each version's hash; Marketplace reads it.
  7. Real studio titles. One "ready" message replaces the 250 ms retry.
  8. Hand-check 15 studios; drop failures; set Ready.
- **Done when:** M1: no banned words, solidcraft or sculta; 15 Preview tiles; the Assistant has no `artcraft_save` or `gridcraft_*`; PUT to `storage://<mount>/a/b/x.csv` lands there; FigCraft, GridCraft, PdfCraft open, save, reopen on a packaged Mac. M2: the Assistant has exactly six `artcraft_*` tools; an opened file becomes the first row; save leaves bytes unchanged until Allow once; `/mcp/figcraft` lists 7 tools; every listed studio passes the hand check.
- **Owner decision:** Delete the `gridcraft_*` code in M2, losing spreadsheet edits without an open window (Decision 1.25)? Recommended: yes, confirmed before M2.

### Markdraw (software/intochat/markdraw)
- **For:** Diagrams the assistant draws from a sentence and a person corrects.
- **State:** M1 Hidden, M2 Ready if M2 has room; if cut it stays Hidden, never Preview. **Size:** L. **Needs:** M1: D1, D1a, D2, D2a, D3. M2: A6, B1 to B5, B7, B11, C-A1, C-A2, C-A3a to C-A3d, C-C5, D4, S1, S5. D14 follows M1.
- **Screen at M2:** Full width, `CommandBar`. `MasterDetail`: list with search and box counts; detail is a `SplitPane`: server-made SVG in `MarkdrawCard` (pane height, not clickable), Boxes rows (label, link targets), editor: `InlineSave` label, Box/Decision, links, Add link, Remove box. Primary: New diagram. Also Add box, Export SVG, More (Rename, Delete diagram with `ContentDialog`, Refresh). Empty: "No diagrams yet"; "This diagram has no boxes yet.", Add box. No results: clear search. Failed: "Could not load diagrams. Nothing was changed.", Try again. Declare default and minimum window size. Enter saves, Esc deselects, search starts focused.
- **Assistant tools:** `markdraw_list` (50; matches titles, labels); `markdraw_read`; `markdraw_create` (title, boxes, links; no coordinates); `markdraw_update` (adds or changes by id, never removes; `conflict` on old `expectedRevision`); `markdraw_part_delete` (asks; names each item); `markdraw_export` (new local SVG, never overwrites).
- **M1 work:**
  1. D2 sets Hidden; D2a removes the openers and the file type.
  2. Delete `MarkdrawToolContributor.cs` (its canned answers go now), `MarkdrawSettingsContributor.cs`, their registrations, `MarkdrawComposeCardPayload`, `SeedRevisionAsync`, `MarkdrawSeedRevision`. List the deleted settings key in the commit, for D14. Regenerate the manifest.
  3. Spec scenario 2 (`Specs/MarkdrawSteps.cs`) becomes a grain scenario: old revision rejected.
  4. Remove this app's part of `productivity_v5_suite_test.dart`.
  5. Keep the grain, `ApplyRevisionAsync`, `MarkdrawOptions`, `MarkdrawCard`.
- **M2 work** (also called D13):
  1. `IMarkdrawCanvas`: title, changed-time (`TimeProvider`), S5's person-or-assistant field, remove link, batch update with optional expected revision. One grain per diagram; screen and tools use the same grain and ids.
  2. New index grain per brain: list, create, delete.
  3. Grain enforces `MaxNodesPerBoard` (default 500 becomes 200) and 400 links; clear missing-id errors.
  4. New `Internal/MarkdrawLayout.cs`: positions stored on write; rank by link direction, handle loops, unlinked boxes last.
  5. `MarkdrawSvgRenderer.cs`: fit content, arrowheads, decision shape, wrapped labels, id dictionary. Screen follows the theme; export is dark on white.
  6. Rewrite `MarkdrawScreen.cs`: state holds selected ids and search only; ignore stored `markdraw-screen-v5` nodes; build SVG on change, not in Render. On conflict or failure keep typed text; offer Reload. Keys: `btn:markdraw-new`, `-add-box`, `-export`, `-remove-box`, `list:markdraw-diagrams`, `box:<id>`, `save:markdraw-label`.
  7. Live update: the screen follows the grains with Chat's grain observer. Renew it on a timer, join bursts into one update, keep Refresh as the fallback.
  8. New tool contributor to S1's contract, six schemas; `markdraw_part_delete` only after C-A2.
  9. Export to the first local mount, `ConflictPolicy.Rename`; show file and folder.
  10. `ic_markdraw_card.dart`: fill height, drop "Rev #", inner box. Update its three tests.
  11. Set Ready; join the screen-tool list; add Markdraw back to the durability list.
- **Done when:** M1: no tile, tool or menu entry; openers answer "not available". M2: a tool-made diagram shows its named boxes, without overlap; create then read match; an open screen shows a tool's change; restart keeps data; Deny keeps the box; Export writes the SVG the message names; two exports make two files; 200 boxes stay under 2 MiB; goldens pass, both themes.
- **Owner decision:** Decision 1.1: build only if M2 has room; Markdraw is the first app to cut.

### Marketplace (software/intochat/marketplace)
- **For:** Install and uninstall what IntoChat can download: ArtCraft studios now, knowledge packs later (G6, G7, G11).
- **State:** M1 Hidden, M2 Preview (Ready only once downloads are hash-checked). **Size:** M. **Needs:** M1: A3, D1, D1a, D2, D3, and A5's choice between #1115 and #1125. M2 items 1 to 6: A6, A7, B1 to B4, C-C5, D3b. M2 items 7 to 10: ArtCraft M2, B7, B11, G4a, S1.
- **Screen at M2:** Filter row (All / On this computer) over `MasterDetail`: searchable list (icon, title, one line; version or percent), detail pane. Primary: Install, or Open once installed; quiet Uninstall. Detail says "Downloaded from GitHub. The download is not checked yet." only when no hash is recorded for that version. Uninstall asks with `ContentDialog`: "The app's files are deleted from this computer." Empty list: one plain sentence and one next step. No results: "Nothing found", "Try another word.", Clear search. Failed: Banner "Could not download GridCraft. Nothing was installed.", Try again. Default 1040x720, minimum 720x520; panes stack under 720. Enter: primary action. Esc closes the dialog.
- **Assistant tools:** `marketplace_list(installed?, cursor?, limit?)`: read-only, 50 at most. No install or uninstall tool in M2. `screen_act` is refused (never list).
- **M1 work:**
  1. D2 sets Hidden. Keep the package loaded: it hosts the launcher list and `AppVisibilityPolicy`.
  2. In `MarketplaceScreen.cs` delete signals and handlers set-skill-filter, select and request-uninstall; `AllowancePolicy` with its checks and test (`Wave8MarketplaceAndPresetsFacts.cs:103-130`); texts written to `State.Status`; the Zone C badge and panel.
  3. `MarketplaceStoreCatalog.cs`, this lane only, three edits: the Qdrant words (473, 480); the SolidCraft and Sculta cards; the TinyASR card with `IsZoneCIsolated` and `LicenseSpdx`.
  4. Correct `Software.cs:64`; regenerate the manifest. Leave packs, presets, trust edges, install-by-link and `IAppStore`.
- **M2 work** (items 1 to 6 are D11; they land before G1 and G4a):
  1. Rewrite `MarketplaceScreen.cs`. Rows: `IInstalledApps.List` tiles a provisioner handles (15). An id without a provisioner cannot be installed. Status and version: `GetStatus` only, read once per refresh.
  2. State: filter, search, selected id, pending uninstall id, last error. Never reuse old serializer ids. Search uses `ShowEphemeral`. Keys: `marketplace.filter`, `.search`, `.row.{id}`, `.install`, `.open`, `.uninstall`.
  3. Install does not await `EnsureInstalledAsync`; a grain timer re-reads while `HasViewObservers`. No Cancel button. Keep the studio download path.
  4. Same change: delete `MarketplaceStoreCatalog.cs`, old signals, consent and link sheets, undo, `MarketplaceTabViews`.
  5. Delete `DefaultSources` (`BuiltInKnowledgePacksAndPresets.cs:101-124`) with its test (`Wave8MarketplaceAndPresetsFacts.cs:58-71`). Pack list, presets and trust edges in that file are G1's.
  6. Replace `AppStoreExperience.feature`, `MarketplaceSteps.cs:170-266`, `marketplace_v5_store_test.dart` and the four-tab fact (`Wave8MarketplaceAndPresetsFacts.cs:73-101`).
  7. Uninstall: add `RemoveAsync` to `ISoftwarePackageProvisioner`. In `ArtCraftBundleProvisioner.cs` delete from every lookup folder (`IArtCraftStudio.cs:253-302`) and clear the cached `_statuses` entry. A failed download removes its empty studio folder.
  8. Add `MarketplaceToolContributor.cs`, to S1's contract.
  9. Restore E2E with a stubbed download.
  10. Set Preview. G owns the screen from G6.
- **Done when:** M1: no tile; openers answer "not available"; the package holds no `community-tinyasr`, `Zone C` or Qdrant. M2 specs: Install returns at once, then percent, then version; failure leaves no folder; Cancel keeps, Uninstall deletes; tool matches rows; ten search signals write no state; no "verified", "Signed" or "1.6.0"; goldens pass at both sizes. A person checks install and uninstall on a packaged Mac build.
- **Owner decision:** Decision 1.5: delete the typed catalog, with connector and built-in cards. Decision 2.2: System category, no Dock slot.

### DevTools (software/hanzhad/devtools)
- **For:** IntoChat's builders open the developer pages this build serves and, with the developer host (Aspire, `--dev`), see services, read a log and restart one.
- **State:** M1 and M2 Preview; always Developer category, listed only in developer mode. **Size:** M. **Needs:** M1: D1, D2, D3; lands before A6. M2: B1, B2, B4, B11, C-A3b, C-A3c, D3a, E4b, S7. D14 follows M1.
- **Screen at M2:** Full width: `HeaderBar` "DevTools", secondary Check again; `SplitPane`. Left: `ListItem` rows; only developer-host rows show a state, Aspire's word. Right: the page in a `Viewport`. Developer-host rows add Log and Restart. No primary button or search. Empty: "This build serves no developer pages." Failed: "Developer host did not answer.", or Banner "Could not restart {name}. Nothing was changed.", Try again. Declare default and minimum window size.
- **Assistant tools:** none beyond the screen tools (a developer adds `devtools`; `screen_act` asks). Aspire's `list_resources`, `list_console_logs` and `execute_resource_command` appear while the host runs; the last has no approval yet.
- **M1 work:**
  1. Delete `Internal/DevToolsNeurons.cs`, `Internal/CiRunnerHttpClient.cs`, `Internal/DevToolsOptionsValidator.cs`, `Contracts/DevToolsContracts.cs`. Same change: `DevToolsSoftware.cs` becomes plain `ISoftware`, `NeuronTypes = [DevToolsScreen]`, `ContractsAssembly` from `IDevToolsScreen`, no options, capabilities, CI key or settings section; drop the `Sdk.Secrets` reference. Regenerate the manifest. List the deleted settings key in the commit, for D14.
  2. Delete spec scenario 1; rename the feature; update scenario 2.
  3. `DevToolsScreen.cs`: remove the fixed "Active" texts (170, 180, 189), "Assistant Ready", "Checks: N", shell commands. `OrleansContributors.cs:13`: remove the Healthy text.
  4. Show errors with `StatusKind.Error`.
  5. Drop the `http://127.0.0.1:5310` fallback. Missing address or port 0: "Page address is not known in this build.", no web view.
  6. Fix descriptions. A15 corrects `README.md:102,133` and `isolation-and-custody.md:27`.
- **M2 work** (also called D12):
  1. S7 passes the kernel address as `baseUri`, so relative paths load. Land after it.
  2. Delete the three fixed cards. Rows come from `IDevStackServiceContributor`, registered where `os/IntoChat.Kernel/Hosting/` decides to serve pages: `RuntimeHostExtensions.cs:212-217`, `DevUiHosting.cs:42-49`. Remove `OrleansSoftware.cs:92` and the Passenger contributor. Aspire dashboard becomes a row. Never probe the kernel's own pages over HTTP.
  3. Return relative paths; delete `ResolveKernelBaseUrl`, `ResolveRelativeUrl`.
  4. Rebuild Render; delete grid, Back to Stack, diagnostics, hints. Selecting does not re-read; Check again keeps the selection.
  5. Build both Aspire payloads with a serializer (`DevToolsScreen.cs:378-421`). Short timeout; static rows first. Unparsable reply: failed state, no Log or Restart.
  6. Log: last 200 lines in a grain field, shown with `ShowEphemeral`, never in state. State keeps the selected id; never reuse field ids 1-3. Delete the click counter.
  7. Keep `StatusSummary` and `AssistantAccessible`, marked obsolete.
  8. Keys: `devtools.check`, `devtools.row.{id}`, `devtools.log`, `devtools.restart`.
  9. Replace the DevTools part of `slice10_apps_v5_test.dart` with a fixture.
- **Done when:** M1: tile only with `IntoChatOS:DeveloperMode=true`; no pool or CI names; no `Viewport` at port 0. M2, stub tool provider: four specs (no rows, static row, log and restart, failure); with no Aspire and the dashboards off in configuration, no row says "Active"; service `a"b` restarts with one call; logs are not saved; every page opens on a packaged Mac build.
- **Owner decision:** Decision 2.7: ask the builders before M2 whether to rebuild it or use Aspire's dashboard; outside agents are not refused when developer mode is off. Decision 2.2: developer mode is off in packaged builds.

### Data Studio (software/intochat/data-studio)
- **For:** Look inside a SQLite file, or your own memory graph, with read-only queries; a developer tool.
- **State:** M1 Hidden, M2 Hidden. Rebuild after M2, as Preview. **Size:** L (M1 slice S). **Needs:** M1 item 1: none; it lands before A6 and A7. Rest of M1: D1, D1a, D2, D2a, D3, D3a. D14 follows M1. M2: none. Rebuild: A6, A7, B13, C-A2, S1.
- **Screen at M2:** None. Rebuild: SplitPane; left Sources (ListItem, Remove asks once) and Tables (TreeView); right HeaderBar, multiline Query box, DataTable; StatusBar; row Drawer with every column. Primary: Run. Empty: "Add database file". No results: "No rows matched." Error: Banner. Declare window sizes.
- **Assistant tools:** None at M1 or M2. Rebuild: `data_studio_source_list`, `data_studio_table_list` (at most 50), `data_studio_query_run` (asks, because rows may go to a model off this computer; default 20 rows, at most 50, 200 characters per cell, hard total cap). No tool adds or removes a source.
- **M1 work:**
  1. `Internal/DataStudioScreen.cs`: delete the direct SQLite run and path lookup, and `Microsoft.Data.Sqlite` from the csproj. A6 stores everyone's state in the `orleans.db` it opens. In the same change delete the spec's screen scenario and the Data Studio steps of `KernelFullSystemDurabilityFacts.cs` (75-79, 108-111): both run SQL through that path.
  2. Set Stage Hidden. Delete the vector and graph tabs (D3a has removed the Qdrant source, its spec lines and fakes), engine table, hand-typed tree, connect dialog, seeded rows and the Secrets reference. Keep the open signal and one EmptyState.
  3. Delete saved charts (`IDataStudio.cs`, `DataStudio.cs`) and their two spec lines; reserve serializer id 0. Keep the routing scenarios.
  4. Delete the "Default Max Rows" options, validator and contributor; use plain `ISoftware`.
  5. Delete lines 35-101 of `ui/test/data_studio_and_memory_v5_test.dart`; keep the Memory half.
  6. Fix any text still claiming CSV or Cypher 25, in the csproj as well; one version number. Regenerate the manifest.
  7. Keep `ic_graph_canvas.dart` and `GraphCanvas` (Markdraw uses them).
- **M2 work:**
  1. No screen work. D12 changes DevTools only; leave the Postgres and SQLite engines as they are.
  2. Check `screen_list` and `screen_read` do not offer `data-studio`.
  3. Architecture test: nothing in the package opens a file under `<home>/state`.
  4. After M2, the rebuild: verbs ListSources, AddSource, RemoveSource, ListTables, Query replace the three query verbs. Picked files are copied under the home; `InspectSqliteFileAsync` opens only those. View shows 100 rows, 8 columns; rows stay out of saved state. Queries stop at 30 seconds. `SqlReadOnlyGuard` stops refusing valid reads. Postgres `QueryReadOnlyAsync` and SQLite `ExecuteAsync` refuse with "not supported" instead of returning an empty result or 0; first check that no caller in the cloud repository relies on the empty answer. Category Developer.
- **Done when:** M1: no tile; `window_open` and `screen_read` answer "not available"; the package holds no `orleans.db`, `workspace.db`, `Microsoft.Data.Sqlite`, `PIN-Vault`, `Qdrant`, `CSV`; `Resolve("x.sqlite").AppId` is `files` (D2a); the routing scenarios and the manifest test pass. M2: items 2 and 3 pass. Rebuild: UPDATE is refused and the copy's hash is unchanged; people see only their own sources.
- **Owner decision:** Decision 1.4: Hidden in M1 and M2, because the built-in SQLite source is an empty in-memory database. Decision 2.1: the name, "Data Studio" or "Databases", is open; nothing changes while it is Hidden.

### Spaces (software/intochat/spaces)
- **For:** Team channels with an assistant that sees only that space. Until pairing exists, the package serves only as the friends directory.
- **State:** M1 Deleted, M2 Deleted (window only; the package stays loaded for Calls and the OS relay). **Size:** M. **Needs:** M1: D1, D1a; lands in one change with D2, which edits the shared end-to-end tests. Item 6 waits for C-S1. D2a, D3 and D14 follow. M2: A6, D3, S5.
- **Screen at M2:** None. It returns after M3 as a new screen: channel list, message feed (pages of 50), composer, members drawer. Primary: Send. Empty: "No spaces yet", "New space". Unreachable: Banner, "Try again"; a failed send stays as "Not sent" with Retry. Channels are Chat shared rooms, not a second chat engine.
- **Assistant tools:** None at M1 or M2. On return: `spaces_list`, `spaces_read`, `spaces_message_list`, `spaces_message_search`; `spaces_message_send` and `spaces_member_delete` ask. Invites, joining, and adding or removing the assistant get no tool.
- **M1 work:**
  1. Delete `Internal/SpacesScreen.cs`, its registrations in `SpacesSoftware.cs`, `ISpacesScreen` and the UI import in `ISpace.cs`.
  2. Delete scenario 3 of `spaces.feature` with its steps, and counter `SpacesMessages` (`IntoChatTelemetry.cs`).
  3. Delete the channel "skill" export (`Space.cs`, `ISpace.cs`) with scenario 2; reserve state id 5. Delete channel kinds `BroadcastFeed`, `VoiceStage`, `CanvasPin`; keep `TextThread = 0`.
  4. Delete `SpacesSettingsContributor.cs`, `SpacesOptions` and its validator; use plain `ISoftware`.
  5. Package and csproj description: "Friends list and friend codes. No window." D3 regenerates the manifest.
  6. Settings, after C-S1: remove the switch "Allow Room-Safe AI in Shared Spaces" with its handler; reserve serializer id 17.
  7. `ui/test/productivity_v5_suite_test.dart` names Spaces only in a test title. D2 removes the name; do not edit the file here.
  8. Remove unused csproj references, each proven by a build.
  9. Otherwise leave `Space.cs`, `SpaceInviteSigner.cs` and scenario 1 alone.
- **M2 work:**
  1. Specs for `FriendDirectory`: a code from brain A redeemed on brain B makes both friends; a used code fails; misses lock out; unfriend clears both sides.
  2. Test that Calls admits a friend and refuses a stranger through the real `FriendsFriendCheck`.
  3. Apply Decision 1.24 to the unused Space grain. Keep it until answered; no other step waits. If yes: remove `Space.cs`, `SpaceInviteSigner.cs`, `ISpace.cs`, scenario 1; repoint `ContractsAssembly`; edit `WaveCMeshAndCryptoRatchetFacts.cs:110-112`. If kept: refuse a second `InitializeAsync`, stop joins replacing members by name, and re-create a missing key group.
  4. Retitle the package "Friends" and regenerate the manifest; keep id `intochat/spaces`.
  5. In B9a's session, mark the Spaces frames in the design file as not built. Send the correction to `docs/specs/product-spec.md` to A15.
- **Done when:** M1: no `spaces` in tiles or `screen_list`; `window_open` for `spaces` and `app.spaces` answers "not available"; saved pins and tabs vanish (D2a); no Settings pane has "Spaces", "Room-Safe" or "Friend Invite Code"; scenario 1, manifest test, architecture tests and Kernel AOT publish pass. M2: friend and Calls tests pass.
- **Owner decision:** Decision 1.2: delete the window. Decision 1.24: delete the unused Space grain; recommended, after searching the private cloud repository for `ISpace`.

### Gallery (software/intochat/gallery)
- **For:** Pictures as thumbnails; that job moves into Files later, so the app is deleted.
- **State:** M1 Deleted, M2 Deleted. **Size:** S. **Needs:** M1: D1, D1a; lands in one change with D2, which edits the app lists, the shared end-to-end tests and eval case `tc_06`. D2a follows. M2: B9a (design frames only).
- **Screen at M2:** None. Pictures are plain rows in Files: type icon, name, size, "Open in PhotoCraft". No thumbnails and no stand-in pictures.
- **Assistant tools:** None at any milestone. Asked for Gallery, the assistant says: "There is no Gallery app. Your pictures are in Files."
- **M1 work:**
  1. Delete `software/intochat/gallery` with its entries in `IntoChat.slnx` and `os/IntoChat.Kernel/IntoChat.Kernel.csproj`.
  2. Same commit, delete `MediaGrid` and `MediaGridItem` on both sides of the wire: `sdk/IntoChat.Sdk.UI/Controls/Media.cs`, `sdk/IntoChat.Sdk.UI/Node.cs`; under `ui/lib`: `ic_media_grid.dart`, `controls.dart`, `ui_models.dart`, `data_nodes.dart`, `layout_node_parser.dart`, `layout_view_host.dart`; the row in `design/figcraft.connect.json`.
  3. `tests/IntoChat.Tests.Unit/UI/UiKitV5NodeRoundTripFacts.cs`: 56 nodes become 55, in the counts and the test name. Remove the node from `ui/test/neuron_ui/ic_view_host_v5_all_56_nodes_test.dart` and rename that file. Calls M2 later makes it 54.
  4. Remove `gallery` from `MatryoshkaSemanticProjection.cs`.
  5. `AppAliases.cs`: keep the `widgetbook` and `uikit` rows; mark `uikit` Retired.
  6. Delete counter `GallerySmartSearches`, the `gallery` entries in `ic_asset_resolver.dart` and `ic_icon.dart` (keep `images`), `gallery.svg` and `gallery.png`. D2 removes this app's view from `slice10_apps_v5_test.dart`. Send the `GEMINI.md` mention to A15.
  7. Keep `GalleryEntry` and `ImageGalleryCard`; they are unrelated.
  8. Files spec: a .png row shows "Open in PhotoCraft" and its open intent carries the path.
- **M2 work:**
  1. None in code. In B9a's session, retire the Gallery frames in the design file.
  2. After M2, in Files: a "Pictures" filter, kernel-served thumbnails and a large preview. This needs a thumbnail route with an access test, a resize method and a lazy grid.
- **Done when:** M1: `git ls-files software/intochat/gallery` is empty; outside `docs/` and the design file, no `IMediaGallery`, `MediaGrid` or `Smart Gallery`, and `app.gallery` only in `AppAliases.cs` and the refusal tests; 55 nodes pass; `generate_wire.dart --verify`, flutter analyze and flutter test pass; `window_open` for `gallery`, `app.gallery` and `uikit` answers "not available"; saved pins and tabs for them vanish (D2a); AOT publish passes. M2: nothing further.
- **Owner decision:** Decision 1.2: delete the whole app; picture thumbnails come later in Files.

### Mesh Devices, later "Devices" (software/intochat/mesh)
- **For:** Pair your computers and the shared cluster, see which can be reached, and choose what each may use.
- **State:** M1 Deleted, M2 Deleted (screen only; the package stays loaded for its group encryption). Ready at M3, in E7 and E8. **Size:** S now. **Needs:** M1: D1, D1a, E1; lands in one change with D2, which edits the shared end-to-end tests. D2a and D3 follow. M3: B4, C-A3c, C-S1, E2, E2a, E3, E4, E4b, E5, E7, E7a, E8, S1.
- **Screen at M2:** None. M3 `Internal/DevicesScreen.cs` reads `IMesh.Status()`. Groups: This device, Your devices, Shared boxes, Other people; empty groups are not drawn. One state word per row: Connected, Not reachable, On, Off. Primary: "Pair a device"; secondary: Refresh. A row opens a Drawer: facts, share switches, Remove (asks once). Pair dialog: "Show my code" (copy, 10 minutes, no QR) or "Enter a code". Empty: "No other devices yet." Sharing off: Banner "Device sharing is off.", "Turn on" (an ordinary switch, Decision 1.13). Load failed: Banner, "Try again". Declare window sizes. Settings, General gets a "Pair a device" row (E7).
- **Assistant tools:** None at M1 or M2. M3, `Internal/MeshToolContributor.cs`: `mesh_list` (name, relation, state, last seen) and `mesh_read` (adds path, shares, limits), read-only, never returning a code, key or address. Pairing, shares and Remove are person-only. Screen tools never reach this app.
- **M1 work:**
  1. Delete `Internal/MeshDevicesScreen.cs`, `Contracts/IMeshDevicesScreen.cs`, their `MeshSoftware.cs` registrations and the QRCoder reference.
  2. Delete the fake scenario in `Specs/PeerTrustAndRevocation.feature` and its `MeshSteps.cs` steps; keep the trust scenarios.
  3. Delete counters `MeshDevicesPaired` and `MeshGpuTokPerSec`, with the assert at `WaveCMeshAndCryptoRatchetFacts.cs:132`.
  4. Leave the shared tests to D2. It deletes the mesh option block in `KernelProcessHarness.cs` and this app's view in `slice10_apps_v5_test.dart`.
  5. Delete the "Personal Mesh Synced" notification (`MeshSyncWorker.cs`), `MeshDirectEnvelopeTransport.cs` with its registration, and `MeshOptions.cs:28-71` (unused helpers only; the options that E5, E8 and H need stay).
  6. Keep the mesh icon mappings.
  7. Package title "Device link". Change the title and the text that promises a screen and a QR code in the descriptor in `MeshSoftware.cs`, never by hand in the manifest; D3 regenerates it.
- **M2 work:**
  1. No screen work. S10 draws the Devices frame and pair dialog; nothing waits for it.
  2. List control keys and person-only marks for E7 in the package note.
  3. Apply Decision 1.24 to the unused device-sync code (`Runtime/Mesh/Sync/*`, `ZeroKnowledgeMailboxClient.cs`, `IMeshSync.cs`, and its tests). Keep it until answered; no other step waits.
- **Done when:** M1: no `mesh` tile or `screen_list` entry; `window_open` for `mesh` and `app.mesh` answers "not available"; no `7F3A`, `142.5`, `Friends on Mesh`, `Pair Device`, `Benchmark GPU`, `Open Mesh Devices` or `mesh-devices-screen` in `software/`, `tests/`, `ui/`, and saved pins and tabs vanish (both after D2a); trust specs pass. M2: the package note lists every control key and the four person-only controls of E7.
- **Owner decision:** Decision 1.2: delete the invented screen. Decision 1.24: delete the unused device-sync code? Nothing queues data for it, which points to delete. Decision 1.13: may an agent turn on device sharing? Until answered the switch is ordinary.

---

## Part 6. Decisions for the owner

Approving the plan accepts every recommendation below. Answer only where you disagree, plus the list that follows. Risky actions, listed in 3.8, each need their own yes. "Waits" names the steps that depend on the decision. Codes such as C-S1 are step cards in Part 4 and R6 is a rule in Part 2; you can answer without opening them.

**Needs an answer, no safe default**

- M0: the other working session stops or moves (1.21).
- M0: permissions to work, and the launch date. Later, a word for each landing and publish (1.7).
- M0: who reads three security changes, and a yes to close pull requests (1.8).
- M0: a person with shell access to both cluster boxes, and quiet hours (1.21).
- M1: is the local network used only by the team's machines (1.17)?
- End of M1: a promise about cloud-repository releases (1.21).
- From M2: a second Mac and a person; in M4 also a phone hotspot (1.21). At any time: an Apple Developer ID (1.21). By M3: a relay server (1.14), or the third-party VPN stays. If wanted: a large model download (1.18).

**Has a default, but check it early:** 1.2, 1.3, 1.5, 1.6, 1.9, 1.10. Decision 1.1 is the largest, but holds up only M2.

### Group 1. Changes the scope, or cannot easily be undone

#### Decision 1.1 How many apps are rebuilt into finished apps in M2?
- **Question:** Notes, Browser, Calls and Markdraw are mostly fronts today. Finish all, some, or none?
- **Recommended:** Notes and the two Browser tools (search, read a page), yes. The Browser window, Calls and Markdraw only if M2 has room. Cut in this order: Markdraw, Browser window, Calls, Marketplace, Notes. A cut app stays Preview or Hidden.
- **Cost:** the app lists come on top of M2's step cards. Doing all of them may make M2 about twice as long.
- **Waits:** the M2 lists of those four cards; the Browser part of S7.

#### Decision 1.2 May the Gallery app, the Spaces window and the Mesh Devices screen be deleted, not just hidden?
- **Recommended:** yes. The Spaces and Mesh packages stay loaded for other parts. E7 builds a new "Devices" screen in M3. Picture thumbnails come later, in Files.
- **Waits:** D2, D2a, C-S5, the M1 lists of those three cards, E7.

#### Decision 1.3 Which apps are visible in the first build (M1)?
- **Recommended:**
  - Ready: Chat, Settings, Setup, Command Center, Files, Calculator.
  - Preview: Notes, ArtCraft (hub and 15 studio tiles), DevTools (developer mode only).
  - Hidden: Tasks, Memory, Calls, Browser, Markdraw, Marketplace, Data Studio.
  - Deleted: as in 1.2.
- Changing one is easy, but Tasks can be Preview only if D6 lands in M1.
- **Waits:** D2.

#### Decision 1.4 Data Studio: hide it, or connect its SQL tab?
- **Recommended:** hide it in M1 and M2. Rebuild later.
- **Waits:** nothing. D12 covers DevTools only.

#### Decision 1.5 May code that is dead or replaced be deleted?
- **Recommended:** yes. Git history keeps everything. It covers:

| What | Step |
|---|---|
| About 19 settings switches that do nothing, Automatic Model Routing, Live Thinking, Reset Cache, Delete Account, the unused approval gate | C-S1, C-S6, C-A1 |
| Usage app, `ICompute`, `/brains/{brainId}/compute`; Qdrant; connector tools with canned answers | C-S5, D3a, D3b |
| The typed Marketplace catalog (about 34 cards), install by link, `DefaultSources` | D11 |
| Ten knowledge packs, presets, Resonance contracts and their two scripts | G1 |
| Postgres sidecar launcher, `LocalPostgresHost`, fetch scripts | A6 |
| Browser test helpers; the kernel launcher half of the Swift code | D2's joint change, A14 |
| The port 7443 tier and the mock WireGuard; `/cluster/metrics/reset` | E3, E5, F11 |
| Public SDK members `Column.Extents` (breaks outside apps that use it) and `ICapabilityIndex` | B4, S2 |
| Duplicate token copies, the Dark Mode switch, settings rows nothing reads | B9, B6, D14 |
| 16 `software.json` files, `software/intochat/engineering`, `ICloudIntegrationBroker`; the older memory store `IBrainMemory` | D3, Memory M1 |

- **This yes does not cover the cloud SDK types.** They stay until someone answers for the cloud repository (1.21, R13).
- **Each of these is settled by its own decision, not here:** the Gallery app (1.2); the Space grain (1.24); the old device-sync code (1.24); the `gridcraft_*` tools (1.25).
- **Separate choice, seven unused connector packages** (gmail, github, linear, salesforce, 1password, vaultwarden, clickhouse). Recommended: keep them, off by default.
- **Waits:** the steps above.

#### Decision 1.6 Where does each device keep its data?
- **Options:** a small database file inside the app, or a separate database program shipped with it.
- **Recommended:** the file: SQLite on every device, the cluster included (R1). Postgres only when a connection string is set. Chats and settings that earlier runs kept in a Postgres do not come along: E2 gives the home a new brain id and no rows are moved.
- **Changes:** this reverses commit `eaf4272d5f` of 2026-12-30, so tell its author first. It also narrows the founders' choice against SQLite for the platform.
- **Waits:** A6, A6a, A6b, A6c, A12a, F13, F18.

#### Decision 1.7 How does the work reach `master`, and what is the preview?
- **Recommended:** every step is committed on `mac-optimizations` (R16). One draft pull request makes the automatic checks run. It lands on `master` before each pre-release: A16a at the end of M1, A16 in M4. Landing after M2 and M3 too is advised. The M1 pre-release is the preview.
- **Needs an answer now:**
  - May agents push to `mac-optimizations`, open the draft pull request, start `ci`, and start the release run that publishes nothing?
  - May they use this Mac's screen for checks?
  - Does a launch shortly after 11 January 2027 still stand? The plan sets no date and does not promise M1 by then.
- **Needs your word each time:** each landing and each publish. After a landing the branch restarts with one forced push, unless you allow merge commits for this pull request.
- **Waits:** A2, A4, A16a, A16, and the nightly part of A11.

#### Decision 1.8 What happens to the 44 open pull requests made by agents?
- **Recommended:** sort them, in this order:
  1. Ten security and CI ones first: #1119, #1126, #1136, #1117, #1111, #1110, #1108, then #1131, #1125, #1128.
  2. Then those that pass the checks and do not overlap this plan.
  3. Overlapping ones are handed over, with a one-week limit. The rest are closed.
- **Needs an answer:** your yes to close pull requests, and a named person who reads #1126, #1136 and #1117. CI runs on Linux only.
- **Waits:** A3, A5. A8 needs #1133 and #1143 decided.

#### Decision 1.9 Which files may the Assistant and the apps touch on a new install?
- **Options:** the whole disk, as today (`FullLocal` at `HostAccessNeuron.cs:28`), or only folders the person picks.
- **Recommended:** only chosen folders, on new homes, before any tool that writes files ships. This arrives in M2 (S9); the M1 build still opens the whole disk. Existing homes, yours included, keep the whole disk, and the Assistant reads there without asking. If you keep the whole disk for new homes too, `files_read` must ask each time.
- **Your own installation:** say so if you want it limited too. Then S9 also moves existing homes to chosen folders, or makes reading ask on them.
- **Waits:** S9, the write tools in Files M2, the Files step in Setup.

#### Decision 1.10 Which model answers, and may a chat move to a cloud account?
- **Recommended order, by mode:**
  - Private only: cluster, this computer; never cloud.
  - Private first: cluster, this computer, cloud.
  - Balanced: the same, but deep reasoning goes to the cloud first.
  - Cloud first: cloud, cluster, this computer.
- **Rule:** the chat names the model that answered, and never moves silently.
- **Please confirm this order.** It is used until you say otherwise. Today the cluster always wins.
- **Waits:** S3 and S4 (both M1), F12a.

#### Decision 1.11 How much may the Assistant do by itself inside apps?
- **Recommended:**
  - It may read and press controls on an allowed list of screens, starting with Settings and Calculator. Every press asks.
  - Core jobs get at most six tools per app (R14). They ask only before delete, overwrite, spending, sending data out, installing, or using the microphone.
  - No "call anything" tool.
- **Option:** "Allow for this chat" (C-A1a, M4). Built only if you ask for it, and never for Settings.
- **Waits:** C-A3b, C-A3c, C-A1a.

#### Decision 1.12 Is every private chat remembered automatically?
- **Options:** yes, or only when asked.
- **Recommended:** yes, with a size cap, "forget this thread" and "remember that".
- **Changes:** what is kept about a person. It is also in backups and in every private prompt.
- **Waits:** C-A4, then C-A5, C-A5a, D9, A8, G2a, G3.

#### Decision 1.13 Which actions may only a person do, never an agent?
- **Recommended:** the list in R6: approvals and task questions; pairing and shares; secrets; restore, and where backups go; marking "Worked"; exporting, importing or publishing knowledge packs; finishing setup; folder access. The last two widen today's rule (S9).
- **Changes:** once E4b lands, outside agents on this computer lose 14 actions, for example `GitPush` and approving skills. Read the audit afterwards and lift the marks you do not want.
- **Extras you may add:** the cluster address and "Use this cluster"; restart to update; the Calls controls; the SearXNG address; "Import meetings"; turning on device sharing. Until you answer they are ordinary controls, which the Assistant must still ask to press.
- **Waits:** C-S1, E4b, C-A3c, S9.

#### Decision 1.14 Networking: accept Iroh, and run a relay?
- **Options:** our own relay (it helps across networks), public relays, or same network only.
- **Recommended:** accept Iroh, which connects devices directly (ADR-0009). Run one relay on a server already rented, shipped Off by default. Public relays serve only people who switch them on.
- **Needs from you:** the server, a DNS name, TCP 80 and 443, UDP 7842, and a person to run it.
- **Without a relay:** the third-party VPN stays, and F15a cannot run.
- **Waits:** E1, E3 to E5; for the relay E6a, the hotspot run in E11, and F15a.

#### Decision 1.15 What does pairing give the other side?
- **Recommended (R2, R4):**
  - Your own device: everything.
  - A shared box, such as the cluster: nothing from your brain.
  - Another person: nothing, until you switch on each share, with a limit.
  - Knowledge packs never install themselves.
- **Waits:** E7, E8, H1, G11.

#### Decision 1.16 Calls: where does the speech run?
- **Options:** speech on the Mac and thinking on the cluster, or the cluster's speech model.
- **Recommended:** the Mac. It needs local voice models or an OpenAI key. The cluster model cannot caption the person or be interrupted. F3a is then not built.
- **Waits:** Calls M2, F3a, the Calls part of F12a.

#### Decision 1.17 Who may use the cluster before pairing exists?
- **Options:** anyone on the local network, names not proven; or only the owner's computer.
- **Recommended:** the local network, if only the team's machines are on it. **Please confirm that is true.** Until F15a, anyone on that network can use the cluster under any name, prompts from unpaired computers cross it unencrypted, and the whole kernel listens on it.
- **Later:** F15a (M4) closes the open network, on your go-ahead and with every team device paired.
- **Waits:** F11, F12, F15a.

#### Decision 1.18 Try the faster model build on the cluster?
- **Cost:** the cluster probably loses Muse (the model that reads pictures), image making and always-loaded voice; about 170 GB of weights per box; possibly a patched image.
- **Recommended:** nothing downloads without your yes. If tried, switch only if one stream is at least 30% faster, and quality and memory hold.
- **Waits:** F4a (optional).

#### Decision 1.19 May the frozen framework be changed once?
- **Recommended:** yes, last, in its own commit: one framework file, two files outside it, one test. It fixes lost learning weights, and a sandboxed app that can disconnect others' links.
- **Also yes:** correct the documents to the framework's real size (13 files, 539 lines), held by a test (A15, G13). Mark benchmark numbers without a harness as unverified (G13).
- **Waits:** G14 (optional: built only if you also name it under 1.23), part of G13.

#### Decision 1.20 Do backups sent to another machine contain your secrets?
- **Recommended:** no by default, with a switch. A backup saved as a local file does include them. Brain and publisher keys are always inside (R12).
- **Waits:** H2, and the default in H3. A12b can be built either way.

#### Decision 1.21 Names and access only you can give
- **The other working session** commits its work on its own branch (recommended), moves, or stops. Waits: A1, A2.
- **A person with shell access to both boxes, and quiet hours.** Waits: F2, then F2a, F2b, F3, F4, F5, F13, F15, F17, F18, F18a, F19.
- **Apple Developer ID.** Waits: the signing half of A13. Until then the app stops saying "signed".
- **A promise that no cloud-repository release is cut from our pre-release.** Waits: A16a.
- **Who answers for `intochat/cloud`.** No step waits; R13 applies until then.
- **A second Mac, a phone hotspot and a person.** Waits: A12b, E7, E11, G10, H5, A16. Also someone with a Windows and a Linux desktop; without them those packages ship untried by a person.

#### Decision 1.22 May an agent edit the design file and draw missing frames?
- **Recommended:** yes, for `design/IntoChat.figcraft`, through the design tool. S10 lists the missing frames. No app step waits for a drawing.
- **Waits:** B9a, B10, S10.

#### Decision 1.23 Keep or cut the late, optional pieces?
- **Recommended:** first to go are G9, G11, G12 and G14. In H, cut only H6. Also optional: D6a, D14a, F3a, F4a, E6a, B9a, B10, S10, C-A1a. Approving the plan starts only B9a, B10 and S10 (1.22). Name any other you want; E6a also needs the server (1.14). If M4 runs late, C-A6, C-A7b, C-A7c, C-A8 and C-A1a are cut next, as one group. Cutting E6a also cuts F15a and the hotspot run in E11. Keep B12, as a one-page screen checklist. Never cut A1 to A7, A10, C-A0, C-A1, E2, E4b, E3 to E5 or E7.
- **Waits:** nothing else.

#### Decision 1.24 Delete service code that nothing uses?
- **Space grain** (`ISpace`: leftover code for shared team spaces, with its invite signer; no screen uses it). Recommended: yes in M2, after a search of the private cloud repository. If kept, it has three faults to fix.
- **Old device-sync code** (`Runtime/Mesh/Sync/*`, `ZeroKnowledgeMailboxClient.cs`, `IMeshSync.cs`). No firm recommendation. Nothing queues data for it, which points to deletion.
- **Calls room server code.** No recommendation. It stays unused until someone answers for the cloud repository.
- **Waits:** only the deletions in Spaces M2 and Mesh Devices M2. Approving the plan accepts the first. The other two are kept until you answer.

#### Decision 1.25 May the `gridcraft_*` tools be deleted for good?
- **Question:** They come off the Assistant in M1. Without them it cannot edit a spreadsheet unless the window is open. Is that acceptable?
- **Recommended:** yes, delete them in M2. If no, they return only after C-A2, with approval.
- **Waits:** the deletion in ArtCraft M2.

### Group 2. Goes ahead as recommended unless you object

#### Decision 2.1 Names
- **"Vault"** is the name of the key pane everywhere. To change it, say so before C-S1.
- **"Command Center"**, not "Console". **"Browser"**, not "Arc Browser". **"Devices"**, not "Mesh Devices". The Spaces package is titled "Friends".
- **Assistant:** Setup keeps the mascot and a name field. Please confirm, or choose plain "assistant".
- **"Data Studio" or "Databases":** no recommendation. It stays while Hidden.

#### Decision 2.2 Apps
- **Notes:** coloured tabs, no sidebar; kept in the app's store, not in `.md` files.
- **Memory:** you approve a layout sketch before the rewrite (Memory M2).
- **Calculator:** the keypad fits its window in M1 (D8) and is removed in M2.
- **Files:** the SHA-256 row goes, and no action replaces it. Reading a file does not ask, because 1.9 limits the folders on new homes.
- **Chat:** the microphone stays, and the text is reviewed before sending (C-C3). Long chats are trimmed from M2 (C-A9), unless you want it in M1.
- **Setup:** cloud keys stay a choice of model source. From M2, keys are typed only in the key sheet.
- **Settings:** Export and Verify are hidden until A12b.
- **Browser:** Brave search first, SearXNG second.
- **Marketplace:** System category, no Dock slot.
- **DevTools:** developer mode is off in packaged builds, on in source runs and with `--dev` (D2).

#### Decision 2.3 Look and feel
- Keep light and dark mode, palettes and Reduce Motion. Retire density (B6, B9a, B12).
- `design/DESIGN.md` wins over the apple-design skill (B12).
- Reference pictures are approved with the container command (B2).

#### Decision 2.4 Cluster
- When it is full: a fair queue, then a clear message (429). A second voice caller hears who holds the line (F12).
- Speed tuning stops at the first setup that meets the adopt rule, or after a week (F4, F5).
- A second cluster gets DeepSeek, FLUX and voice by default. Muse is optional (F17).
- Voice loads on demand only if F3a is built and it starts in 20 s or less.
- Everyone sees use per device; no caps (F13, F14).
- A person confirms a found cluster (F10, in M1), and updates it with the script from F18.

#### Decision 2.5 Sharing, networking, storage
- The mesh stays off on a desktop until the first pairing (E7).
- The pairing code is copied as text. No QR code until there is a phone app.
- Storage on the cluster: 10 GiB per device, two backups kept. Both sit on the cluster's own disk; if that disk fails, both are lost. It is off until the cluster's owner switches it on (E8, E7a).
- A new machine gets read permission with one command. Unused manifest routes stay closed.
- Restore is a command run while the app is stopped (R12).

#### Decision 2.6 Models and learning
- Subscription bridges are text only and for the person's own computer. Claude Code and Codex come in M4 (C-A7b, C-A7c). Gemini entries are removed (C-A7a). Vendor terms are checked first. Say if you need vendor subscriptions, Antigravity included, before M4.
- The embedding model (about 330 MB) downloads on first use (C-A5a).
- Only a person pressing "Worked" counts as a proven result (G3).
- The fast-path stub is removed in G1. G9 is built last, and only if you name it under 1.23.

#### Decision 2.7 Open points
| Question | If you say nothing |
|---|---|
| `artcraft_save` and both `gridcraft_*` tools overwrite files without asking. May the Assistant use them in M1? | Taken off in M1. Saving returns after C-A2 as `artcraft_document_save`, which asks |
| Calendar sync writes meetings into memory while the Memory app is Hidden. Switch it off? | It stays on until M2 |
| How much slower may plain chat get with tools attached (C-A3d)? | C-A3d measures, then you agree the limit. Above it, the read and press tools ship off |
| If B13 is late, keep the 698-line `MeetingArchiveImporter`? | Keep |
| Refuse outside agents DevTools when developer mode is off? | Not refused |
| Rebuild DevTools, or use Aspire's dashboard? | Ask the builders before DevTools M2 |
