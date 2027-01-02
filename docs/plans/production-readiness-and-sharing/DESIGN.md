# IntoChat next iteration: production readiness, honest UI, a shared Spark cluster, own networking, one knowledge loop

- **Status:** Draft, waiting for the owner's approval. Nothing in this document is built.
- **Date:** 2027-01-02
- **Read at:** the master was first written against `mac-optimizations` at `05e5e1ffa6`; the workstream files were read one commit later, at `c12f420992`.
- **Related:** [VISION.md](../../../VISION.md) · [docs/v2/README.md](../../v2/README.md) · [AGENTS.md](../../../AGENTS.md) · [design/DESIGN.md](../../../design/DESIGN.md)

How this was produced: fifteen areas of the repository were read and each reading was checked by a second, independent reader. Eight workstream designs were written from those findings; each was attacked by a reviewer against the code and the fixes were folded in. A fresh reader then tried to plan from the whole design, and a second checked the files against each other. **Nothing was built or run.** Every fact is read from code, git history or public documentation, unless it says "measured on the machine". Facts about pull requests and CI status come from one listing and were not re-checked.

---

## 1. Intent and why

The owner wants one plan that does four things together:

1. **Polish mostly what already works.** Do not rebuild stub apps into full products. Fix shared causes once, make every screen tell the truth, delete trash.
2. **Make the product ready for real use.** Data that survives a restart, a release that builds, one clean trunk.
3. **Use the two GB10 boxes to their potential.** The two Lenovo ThinkStation PGX machines (the "Spark cluster") should be faster where measurement shows they can be, and shared by the team through IntoChat itself.
4. **Take real steps toward the v2 vision.** The product's own networking in place of a third-party VPN, and sharing of compute, storage and knowledge. Real steps means things that are used at the end of this iteration, not v2 primitives that nothing calls.

Who it is for: a team of two to five people who build and use IntoChat themselves, on Macs first, with Windows and Linux kept working.

Why now: on 2027-01-02 the owner lifted the earlier release scope (chat and settings only, agreed 2026-12-20) and brought sharing and networking into this iteration.

## 2. What the assessment found

These are the findings that shape the design. Each workstream file gives the file and line.

| Area | What the code shows today |
| :--- | :--- |
| Saved data | Chats, settings and the memory ledger are kept in memory unless a separate Postgres process exists. No release bundles one. When it is missing the kernel falls back to memory without saying so (`os/IntoChat.Kernel/Hosting/RuntimeHostStorageConfiguration.cs:33-37`). Measured on a team Mac on 2027-01-02: the running kernel had no database connection and no data folder. |
| Release | The client release workflow on this branch does not parse. Per one listing, not re-checked: CI runs only for `master`, `master` is red for a lint error, and 44 agent pull requests are open, seven of them security fixes. The nightly browser job runs zero tests and reports success. No signing credentials are configured, while the app says updates are signed. |
| UI | The visual language is sound. Much of what looks bad comes from a few shared causes: a row of controls becomes a wrapping layout unless its author sets extents (94 rows; about a dozen change under the fix, the exact list is not reliable), vertical extents are parsed and ignored, pages have no frame or maximum width, and Appearance settings are sent by the server and thrown away by Flutter. |
| Apps | Six apps (Spaces, Markdraw, Gallery, Browser, Data Studio, Mesh Devices) and parts of others show demo data beside a real backend they never call. Several screens state things that are not true (pairing codes, "Installed & verified", "E2EE", "100% grounded"). Tests pass by finding the demo strings. |
| Assistant | The tool approval loop is open: the request is shown and the answer goes nowhere. Chat episodes never reach memory, because a neuron's signal only reaches its own empty synapse table. One vendor subscription bridge is wired, text only. Skills are not loaded into turns. The built-in Assistant cannot read or act on app screens, while any outside agent on the MCP endpoint can. |
| Networking | No third-party VPN is integrated in the code; its address range is merely allowed. The product's own mesh is scaffolding: a real Rust Iroh library that the app never starts, a node identity derived from the clock, a pairing screen with hardcoded codes, and an mTLS listener on port 7443 that is never bound. |
| Spark cluster | It stores none of a user's data; it is a LAN inference gateway. The only access check is "the caller's address is private". Discovery trusts the first UDP reply. Voice is one call for the whole cluster. Defaults contain personal paths, a user name and LAN addresses. The cluster cannot be rebuilt from the repository. |
| Speed | The last report in the repository gives 27.6 tokens per second single stream and 73 at four streams; the flags have changed since and no raw results exist. Speculative decoding was committed once, together with two other changes, and removed two hours later. The "0 of 358 accepted" figure has no log behind it. Public sources confirm the method names exist; nobody has published a verified single-stream figure for two of these boxes. |
| DigitalBrain | As a knowledge sharing framework it is a design plus one tested merge engine that the product does not call. No product code creates a weighted link, nothing learns from use, the fast path that should answer without a model is a stub, export of a brain's own expertise returns nothing, install only flips a flag, and the ten shipped knowledge packs are three-note placeholders with invented counts and signatures. |
| Identity | Every default install has the same brain id, `owner` (`sdk/IntoChat/Software/IntoChatOSNames.cs:5`). Three workstreams need to tell people and devices apart; none can until this changes. Any process on the loopback address is treated as the person. |

## 3. Goals, non-goals, anti-goals

**Goals**

- G1. Every install keeps its data across a restart, on every way the kernel can be launched, and says so truthfully.
- G2. One green trunk, a release that builds for macOS arm64, Windows x64, Linux x64 and Linux arm64, and a package-and-boot check.
- G3. Shared UI causes fixed once; a picture loop that makes a visual regression visible in a pull request.
- G4. Chat, Settings and the Assistant do what they show: approvals work, chats are remembered, attach works, every control is real.
- G5. Every package that was assessed is in one declared state: bound to its backend, marked Preview, hidden, or deleted. No listed screen states something untrue, and a check keeps it so. (Eight packages were not assessed; workstream D names them.)
- G6. Each install has its own durable identity. Two installs can pair inside the app. A paired peer reaches a service on the other through the product's own tunnel, with access decided per device and per scope.
- G7. The Spark cluster serves the team fairly and truthfully, is tuned by a recorded experiment, and its setup is written down in the repository well enough to follow. (A rebuild from nothing is documented, not proven.)
- G8. One closed knowledge loop that a person can watch between two installs: something verified on one becomes a signed bundle and changes the other's next answer, and can be removed.
- G9. The v2 and vision documents state what really exists.

**Non-goals (this iteration)**

- Rebuilding Spaces, Notes, Browser, Gallery, Data Studio or video calls into full products.
- A redesign of all twenty screens, or redrawing the seven FigCraft pages that are not bound to tokens.
- The v2 primitives that nothing would use yet: `MeshValue`/`MeshRef`/`MeshCow`, erasure coding, reciprocity ledgers, the causal ledger, mixnets, blinded relays, attestation, wallet, commons.
- Multi-silo Orleans, a cluster of kernels across the two boxes, team brains with shared private memory, sync of memory between a person's devices.
- Shared rooms and messages between people. Spaces stays hidden.
- A desktop app attached to a kernel on another machine.
- A phone client, Windows and mobile code signing, store uploads.
- Calibrated decision heads, a shared vector alignment, routing a chat turn by synapse weights.
- A pool that spreads one request over several people's GPUs.

**Anti-goals (the iteration has failed if any of these is true at the end)**

- Anything on a listed screen claims something that is not true.
- Data is lost on restart, or the app claims durability it does not have.
- A remote peer, or any local process without the presence token, can act as the person.
- The Assistant can approve its own tool calls, or press a control that pairs, grants, imports or reveals a secret.
- A speed figure is reported without the raw results that produced it.
- Knowledge that leaves a machine contains the user's own prompt text without the user having seen and approved it.

## 4. Constraints

From [AGENTS.md](../../../AGENTS.md), binding on every step:

- `framework/src` is frozen. No step needs a change there. One optional bug fix is an owner decision (section 10, decision 6).
- Configuration only under `IntoChatOS:Software:<owner>:<name>`.
- Every UI surface is a C# `Screen<TState>` rendered by Flutter. Colours and type come only from the exported tokens.
- Wire types in `sdk/IntoChat.Sdk.Cloud` and `sdk/IntoChat.Sdk.Connectors` stay backward compatible.
- Native AOT with no suppressions; `TimeProvider`; no `ConfigureAwait(false)` in grains; superseded code is deleted in the same change.
- Work lands by pull request to `master`.

Working conditions found during the assessment:

- Another session was committing to this working tree while it was read. One session per working tree is step A1.
- The private `intochat/cloud` repository was not available. Section 6.13 says what happens while nobody answers for it.
- The FigCraft and Passenger MCP endpoints answer only when the app runs with `--dev`.
- About thirty steps need a person for their proof: shell access to the cluster, a second machine and a real router, a Mac screen, the FigCraft file, signing credentials. Each workstream file marks them.

## 5. Approaches considered

**1. One spine, then everything on it (chosen).** Fix the base. Fix the shared UI causes and make every screen honest. Build identity, pairing and per-peer scopes once in the product's own mesh. Sharing of compute, storage and knowledge then each become a scope on the same pairing. Speed tuning runs alongside as a measured experiment. Cost: networking is the slowest part, and use from outside the home network waits for it. Gain: nothing is built twice, and it is the first real step of v2.

**2. Quick share on the LAN, mesh later.** A login and a queue on the cluster's gateway, and a third-party VPN for remote use. Gain: the team shares the cluster in days. Cost: it keeps the outside VPN the owner wants gone, and the access work is redone when the mesh arrives.

**3. App-by-app redesign waves.** Redesign all twenty screens and fully wire every app. Gain: the biggest visible change. Cost: it rebuilds apps nobody uses yet, which is the opposite of "polish what works", and sharing lands last.

The owner handed the choice of method to the designer. Approach 1 was chosen by the designer, with one thing taken from approach 2: the cluster gets a fair queue and named callers on the LAN before pairing exists (workstream F, steps F11 to F14), built on a seam that pairing later fills.

## 6. Decisions that cut across workstreams

These settle the places where the workstream designs disagreed or overlapped. They are the designer's calls unless marked as an owner decision.

**6.1 One state store on every device.** Grain state is kept by an in-process SQLite store, on desktops and on the cluster's kernel. The Postgres provider stays for anyone who supplies a connection string. Memory storage is used only on explicit request; otherwise the kernel refuses to start and a person can see why. This reverses a commit of 2026-12-30 and narrows a founders' decision of 2026-10-17, so it is owner decision 1.

**6.2 One identity model, in place before the first build that keeps data.** Step E2, in milestone M1:

- At first run each install creates a **device id** and a **device signing key**, sealed by the existing custody layer in one key store, and asks once for a **display name**.
- Each new home gets a **unique brain id** in place of the shared `owner`. Because no install keeps data today, existing homes need only their file-level items moved; there are no rows to migrate. If E2 slips behind the first durable build, preview data may be reset.
- The key store also holds the Iroh seed, the brain key, and a **publisher key** that signs knowledge bundles, each as its own record. The publisher key belongs to the brain, that is to the person, not to the device; its public half is named on the signed device card.
- Mesh peers are keyed by device id, never by brain id.
- There are three kinds of peer. **Own device:** the same person's second machine; full trust. **Shared box:** a headless machine such as the cluster's kernel; the person's machine holds scopes on the box, and the box gets no access into that person's brain and is not trusted as a publisher. **Another person:** nothing by default; each share is an explicit switch with a limit.

**6.3 One transport.** The Rust Iroh library is kept and finished. The decision is recorded as ADR-0009 and the "pure .NET with WireGuard" line in the v2 document is corrected. One new protocol, a stream tunnel, carries HTTP, server-sent events and WebSocket to the kernel of a paired peer, and ends only at that kernel. Callers get one seam that returns an HTTP handler and a WebSocket connection for a device id; there is no local listening port. The never-bound mTLS listener on port 7443, the old envelope protocol and the mock WireGuard fields are deleted; wire types in the cloud SDK are kept and marked obsolete (6.13).

**6.4 One way to decide access.** The far end of a tunnel knows the caller from the QUIC handshake and reads that peer's scopes and limits from its own peer record. Signed grants are not sent through the tunnel. Six scopes, owned by workstream E: `compute.infer`, `compute.voice`, `compute.image`, `storage.backup`, `knowledge.read`, and an internal `mesh.envelope` that only an own device holds and that is never shown as a share. A request that arrives by tunnel is refused unless the route declares a scope the peer holds. One exception: an unpaired node may reach only the pairing hello route, rate limited, and only while the person has opened a pairing window. The tunnel's connection is marked with a non-loopback address so that every existing "loopback means owner" check fails closed.

**6.5 Peers and scopes survive a restart.** The peer directory is a small file-backed store beside the key store, loaded at kernel start (step E2a). It does not depend on grain storage.

**6.6 Things only a person may do.** "In person" means the caller holds the kernel's presence token: the desktop shell, or a command run by the kernel's operating-system user, which is how a machine with no screen is managed. A process that merely connects on the loopback address is an agent. Person-only actions are: answering a tool approval; opening a pairing window and confirming a pairing; changing or revoking a peer's scopes; consenting to a bundle import; answering the secret prompt; exporting an archive that includes vault secrets; starting a restore; choosing where backups go and deleting a backup held on another machine; and publishing to a shelf. Nothing else is person-only, and everything else an agent can do today is unchanged. One check, built in step E4b, is used by every workstream; E4b also makes the existing person-only attribute require the presence token, since today it admits any loopback caller. Separately, a mark keeps the Assistant's screen tool away from those controls; the mark is never the check itself.

**6.7 One bundle format for knowledge.** The signed `.intochatskill` bundle. `PortableKnowledgeGraph` and its three uncalled methods are deleted. In this iteration a knowledge bundle carries text only (rules, notes, question-and-answer recipes); import refuses bundles with scripts, compiled heads or weight blobs.

**6.8 One readiness property.** A screen declares `Ready`, `Preview` or `Hidden`. Hidden sets the existing `Headless` flag so the screen is unlisted, and every way of opening a screen refuses one whose declared stage is Hidden. A package with no screen is on or off by the existing `Enabled` switch. There is no further mechanism.

**6.9 Who owns a shared file or concept.**

| Shared thing | Owner | Others |
| :--- | :--- | :--- |
| Native mesh library in packages and in the kernel tarball | A (A10) | E reviews the Rust change |
| Chat episodes into memory | C (C-A4) | G drops its own fix (G2) |
| `BrainMemory.cs` | Edited in this order: C-A4, C-A5, D9, A8, G2a | A8 owns the index rebuild after a restart; C-A5 owns the embedding model, a stable fallback and the per-brain key; D9 adds a real delete and a Refresh |
| `ChatScreen.cs` | C | G's "Worked" button after C wave 2 |
| Memory screen | D binds it (D9) | G adds the draft action afterwards |
| Settings package | C | A, B, D, E, F and H add rows through C's pane structure; small edits B needs there are made by B and reviewed by C's lane |
| Mesh Devices screen | E (E7), including its picture fixture | D hides it until then; the cluster appears there as a peer row; F's cluster card stays in Settings |
| Cluster unit file | F (F18) | A's step A9 is a pointer to it; A owns home resolution |
| Cluster discovery | F hardens the existing UDP path (F7, F10) | E's discovery by peer id replaces it at E9 |
| Scope declarations on the gateway's routes | F (F15) | E9 and F15 land together; E9's proof is chat through the tunnel |
| Shard and manifest routes | Closed until H1 rewires them to the peer record | E5 does not open them |
| Knowledge packs, skill import, dead skill routes | G | D deletes nothing there; C builds no second import |
| `MarketplaceScreen.cs` | D11 first, then G from G6 | |
| Dock order | D (D2, with D1's uniqueness test) | |
| Copy scanner | B (B11) | D4 supplies the list of untrue claims and uses it |
| Vision, AGENTS and ADR corrections | A (A15), once, at the end | Everyone sends corrections; E1 writes ADR-0009; F5 rewrites its own report |
| macOS runner, including the Local Network usage text | B | A's launcher cleanup goes through B |
| `ScreenAttribute` | D (D1) first | B's page changes after |
| Native "pick file / save file" control | B (B13) | C and G use it |
| The person-only check and kernel HTTP security | E (E4a, E4b), with the security pull requests merged in A3 | F stops listening on every interface at F15a |

**6.10 Usage.** The Usage app and its local meter, which has no implementation, are deleted. Billing lives in Settings. Use of the cluster is counted per device and kept as a small daily total in the cluster's own state store, so it survives a restart, and is shown in the cluster card in Settings. No prompt text and no request log are kept.

**6.11 The third-party VPN.** Its address range stays allowed, as a visible entry in the site configuration and not a built-in default, until the two-machine test outside the LAN has passed (E11). Then the gateway stops listening on every interface (F15a). A way to reach the boxes that does not depend on IntoChat is kept for repairs for good: the tunnel cannot help when the kernel is down.

**6.12 What a backup holds.**

- In the archive: the state database, the content store, graph files, the brain key and the publisher key, the knowledge registry, installed packs and shelf content.
- Never in the archive: the device signing key, the Iroh seed and the peer store.
- Vault secrets such as provider keys: included when the archive is written to a local file; left out by default when it is sent to another machine, with a switch. This is owner decision 11. The machine-bound root key is never copied or replaced.
- Restore is an offline command run with the kernel stopped; there is no restore screen in this iteration. Into an empty home, the machine becomes a new device and pairs again. Over a home that holds data, after a person-only confirmation, the machine keeps its own device identity and pairings and only the brain's data is replaced. A restore is a move, not a copy: two live installs with one brain id are not supported, and the command and the Settings backup row both say so.
- Step A12 fixes the format in M2, with a stated key-derivation cost, a least passphrase length and a header that carries no names. Workstream H reuses it unchanged.

**6.13 What runs on the cluster, and the cloud repository.**

- The head box runs the bare kernel from the linux-arm64 kernel tarball, started by systemd and updated by a pinned script that a person runs. No supervisor and no self-update. The worker box runs no kernel. So the cluster is **one** IntoChat device to pair with and to back up to.
- A first pre-release is cut at the end of M1 (step A16a) on a preview channel; the cluster installs from it.
- Nobody has answered for the private cloud repository. Until someone does: every type in the cloud SDK projects is kept (unused ones marked obsolete); fail-loud storage ships in desktop and cluster builds while container images keep their current behaviour; cloud-topology defaults stay as they are. No merge waits on the cloud repository.

## 7. Workstreams

Each workstream has its own file with the steps, the seams to reuse, a "done when" for every step, and the review findings folded in. Steps are numbered with the workstream letter (A1, B3, E7). Workstream C has four groups: C-C (chat), C-S (settings), C-A (assistant) and C-V (acceptance). A step added by a review keeps the number of the step it follows, with a letter (E4a).

| | Workstream | What it delivers | File |
| :-- | :--- | :--- | :--- |
| A | Base | Saved data by default and a visible failure otherwise; one home folder; a backup that can be restored; a green trunk with the security fixes; a release that builds four targets and the kernel tarball with the native library inside; a boot check; two pre-releases; document corrections | [A-base.md](A-base.md) |
| B | UI kit and shell | A picture loop (fixtures and goldens); a row default that stops text fields pushing toolbars apart, proven on the fixture screens; a page frame; Appearance that reaches Flutter and the native window chrome; client-resolved shortcut and device names; shell fixes; tokens and JSON in agreement; a copy check for C# screens; the pick-file control | [B-ui-kit.md](B-ui-kit.md) |
| C | Daily loop | Chat and Settings made true; the approval loop closed and person-only; chats remembered; the Assistant able to read and act on an allowed list of screens within the 12-tool limit; orchestration pause, cancel and resume; an honest subscription bridge | [C-core-loop.md](C-core-loop.md) |
| D | Honest apps | The readiness property; every assessed package bound, marked Preview, hidden or deleted; untrue statements removed with a check; Tasks, Files, Calculator and Memory bound | [D-honest-apps.md](D-honest-apps.md) |
| E | Networking spine | ADR-0009; identity and unique brain id; the person-only check; a long-lived node; the stream tunnel with default deny; deletion of the old paths; LAN discovery, an optional relay and a measured path status; real pairing including a machine with no screen; scopes and revocation; tests across two processes, a real NAT and two machines | [E-trust-spine.md](E-trust-spine.md) |
| F | Cluster inference | A bench tool and result format; a recorded trial of speculative decoding and context size; a correct gateway; named callers, a fair queue and per-device use; a truthful cluster card; neutral defaults, unit files and a runbook | [F-spark.md](F-spark.md) |
| G | Knowledge loop | Prompt text out of the Knowledge layer; a "Worked" mark as the verified outcome; a pack draft the user edits; export that is scanned and signed by a stable publisher key; import that verifies, applies into a pack scope and can be removed; proof between two installs by file; optionally a narrow fast path and a shelf on a shared box | [G-knowledge.md](G-knowledge.md) |
| H | Storage on the cluster | The backup from A12 sent to the paired cluster kernel over the tunnel under `storage.backup` with a quota, listed and restorable on another machine | [H-storage.md](H-storage.md) |

Workstream H answers the owner's question about storing data on the boxes. It is deliberately small: encrypted backup archives per device (two kept), pushed and pulled. A shared file store, sync between devices and erasure coding are not in it. It was designed after the other seven and has had one review pass.

## 8. Order and milestones

The long pole is networking. Critical path: trunk (A1 to A4), one home (A7), identity (E2), saved data (A6), native library (A10), first pre-release (A16a); then the person-only check (E4b), peer store (E2a), node (E3, E3a), tunnel (E4, E4a), old paths deleted (E5), pairing (E7, E7a), scopes (E8); then the consumers (E9 with F15, workstream H, G11), the two-machine test (E11) and the release proof (A16).

Lanes mostly touch different folders: A (`os`, `eng`, workflows), B (`ui`, `sdk/IntoChat.Sdk.UI`), C (chat, settings, assistant), D (the other packages), E (`native`, mesh), F (`software/nvidia`, `eng/spark`), G (knowledge, marketplace). A handful of files are shared; section 6.9 fixes who owns each and in what order they are edited.

| Milestone | Contains | A person can |
| :--- | :--- | :--- |
| **M0 Trunk** | A1 to A4 | Branch from a green `master` that holds the Mac work and the security fixes |
| **M1 Honest preview** | A5, A6 to A7a, A10, A13 (wording), A16a; E1, E2, E10; D1 to D5; C wave 1; B1 to B6; F1, F2, F6 to F10 | Install a pre-release Mac build that keeps chats across a restart, has its own identity, marks or hides what is not ready, follows the chosen theme, and talks to a cluster that reports its real state |
| **M2 Daily loop and LAN cluster** | C wave 2; E4b; D6 to D14; A8, A11, A12, A14; B7 to B13; F3 to F5, F11 to F14, F16 to F18; G1, G2a, G3, G4, G4a | Use the Assistant with working approvals and memory; share the cluster on the LAN with a fair queue and see which devices are using it; read a speed report with its raw results |
| **M3 Pairing** | E2a to E9, E12; F15 | Pair a Mac with the cluster inside the app and chat through it with no typed address, with access decided per device |
| **M4 Sharing and release** | G5 to G13; H; E11; F15a, F19; C wave 3; C-V1; A15, A16 | Back a Mac up to the cluster and restore it; pass a verified answer from one install to another as a signed file; reach the cluster from outside the LAN if a relay is set up; update two Macs in place |

## 9. Size, honestly

The eight workstream files hold about 155 steps: roughly 45 small, 85 medium and 26 large. About a third of them were added by the reviews. The sizes come from reading code, not from doing the work, so treat them as rough. Four workstreams gave their own totals (C 7 to 9 agent-weeks, E 8 to 10, G stage one 6 to 8, H 3 to 4); the other four hold about 85 steps, 17 of them large, and gave none. These figures are sizes for planning, not promises.

A fair reading: all of it is **several months** of work for a small team with coding agents, even with five or six lanes, because about thirty proofs need a person and the networking steps cannot be run in parallel with each other. No date is promised. M0 is days. M1 is the first point worth showing to anyone outside the team.

If it must be shorter, cut in this order:

1. G9, G11, G12 and G14 (the fast path, the shelf on a shared box, pack updates through the merge engine, the optional framework fix).
2. F4 and F5 beyond the first trial of the built-in draft head.
3. D12 and D13: hide Data Studio and Markdraw instead of binding them. (Gallery is already hidden.)
4. B9a, B10 and B12 (bringing the FigCraft file up to the shipped values, reference pictures, the rubric note).
5. Reach from outside the LAN: the relay part of E6 and the NAT part of E11. The third-party VPN then stays for remote use.
6. C's wave 3: C-A6, C-A7b, C-A7c, C-A8 and C-A1a (orchestration resume, more subscription bridges, skills as specialists).
7. Workstream H.

Do not cut: A1 to A7, A10, E2, E4b, E3 to E5, E7, and the closing of the approval loop (C-A0, C-A1).

## 10. Decisions only the owner can make

Each has a recommendation. Approving this design accepts the recommendations below; say which ones you want changed. Work that does not depend on a decision starts without it.

1. **Where a device keeps its state.** SQLite inside the kernel on every device (recommended), or finish bundling a Postgres-wire process. The recommendation reverses commit `eaf4272d5f` of 2026-12-30; its author is told first.
2. **What the preview is.** Recommended: no date for the whole iteration; the pre-release at the end of M1 is the preview.
3. **Peers.** Confirm the three kinds in 6.2: own device gets everything; the cluster is a shared box that gets nothing from your brain; another person gets nothing until each share is switched on with a limit. Confirm that shared rooms between people wait for a later iteration.
4. **Transport.** Accept Iroh and delete the port 7443 tier (recommended). Which relay carries traffic when two devices cannot connect directly: one self-hosted relay on a server already rented (recommended), the public relays as an opt-in for the first week, or no relay and LAN only.
5. **Licence to delete.** About nineteen settings toggles that do nothing, the Usage app, the Qdrant package, connector tools that return canned text, the ten placeholder knowledge packs, about thirty-four store cards that cannot be installed, the dead half of the macOS launcher. Recommended: delete all; everything stays in git history. Also a verdict on the open pull requests: merge the security and CI ones first, hand the overlapping ones to the workstream that owns the files, close the rest.
6. **The frozen framework.** May the documents state its real size (13 files, 539 lines, not 11 and 307)? May one bug be fixed there: a link sent from outside that should inhibit arrives as always on. The fix is one framework file, two files outside it and a test. Recommended: yes to both, the fix as its own pull request, last. The benchmark numbers that have no harness in the repository: recommended, mark them unverified.
7. **How much the Assistant may do on its own.** May it read and press controls on an allowed list of app screens (recommended, starting with Settings and Calculator, with the person-only rule in 6.6)? Whether every reply in a private thread is remembered automatically (recommended, with a cap and "forget this thread"). What counts as verified: a person pressing "Worked" (recommended). The narrow fast path: build it last or drop the stub (recommended: drop the stub now, build the fast path only if time remains).
8. **Cluster policy.** Access on the LAN before pairing exists (recommended: LAN trust with device names, provided only the team's machines are on that network). What a request gets when the cluster is full (recommended: wait in a fair queue, then a clear refusal). What a second voice caller gets (recommended: a busy answer naming the device that holds the call). Whether the cluster may switch to the fused-draft checkpoint if it wins the trial (recommended: only if at least 30% faster single stream, quality holds and memory holds; it may cost vision, images or always-loaded voice). What speed is good enough to stop tuning. Which models a second cluster downloads by default.
9. **Design authority.** May an agent edit the FigCraft file so its colours match what the app ships (recommended)? The designer's reading is that the file's current values would fail the contrast rule that CI applies to the shipped values. Which Appearance options remain visible (recommended: theme, mode and Reduce Motion; retire density). The apple-design skill as a review checklist under `design/DESIGN.md`, not an authority over it (recommended).
10. **Working conditions.** Stop or move the other session on this working tree. Signing credentials for macOS (recommended: Developer ID this iteration; until then the app stops saying "signed"). Whether a pre-release here may trigger a release of the cloud repository (recommended: no). Shell access to the cluster for the trials. **Who answers for the cloud repository**; until someone does, 6.13 applies.
11. **Secrets in a backup that leaves the machine.** When a backup is sent to the cluster, are provider keys and tokens inside it, behind the passphrase? Recommended: no by default, with a switch; a local backup file includes them.
12. **Smaller decisions that go ahead as recommended unless you object.** Mesh turns on for a desktop when it first pairs. Developer mode is off by default in packaged builds, so DevTools is not shown to everyone. Subscription bridges are text only and offered only on the signed-in person's own machine; check each vendor's terms before the product goes beyond the team. The embedding model downloads on first use. Cluster voice loads on demand if a cold start takes 20 seconds or less. Everyone on the team can see which devices are using the cluster; no caps. Two backup archives are kept per device.

## 11. Calls the designer made

The owner should know about these; none needs an answer unless it is wrong.

- The row fix is made in the Flutter host, not in the 94 call sites. A row with no child that should stretch behaves as today.
- Because one view is shared by every client of a brain, the server sends neutral tokens for shortcuts and device names and Flutter resolves them; tokens are carried only in named label properties, never scanned for in user text. The client does not report its operating system.
- The native titlebar stays the only titlebar on macOS.
- The Assistant gets three fixed tools (search, read a screen, act on a screen) inside the existing limit of twelve, and no free-form "call any neuron" tool.
- Emitting a signal does not reach other neurons in the hosted runtime. In this iteration one app calls another through its typed contract, as every working path already does. Routing by synapses is not introduced.
- A machine with no screen is paired by a command run on the box that prints a code.
- Knowledge is shared as text first, because memory recall is the only thing a chat turn reads today. Weights are used, if at all, in one place where the product would read them: the confidence of a recipe.
- Private things stay under the brain scope of memory; installed things live under a pack scope that only the import pipeline writes; removing a pack forgets that scope.
- Identity lands before the first build that keeps data, so nothing has to be migrated.
- The cluster is one IntoChat device, on the head box. The worker box runs no kernel.
- Speed work is an experiment with stop rules, not a target. No figure is promised.
- The design lives in `docs/plans/production-readiness-and-sharing/`, following the repository's plans folder.

## 12. Left to the builder

- Names of types, files and tests within the seams each step names.
- The internal shape of the file-backed peer store, the key file and the tunnel header.
- How each step is split into pull requests, within the rule that one pull request leaves the product working.
- Test structure: which facts are package specs and which need the new integration host that loads chat, assistant, memory, ui and settings together.
- The bench tool's prompt set and the exact flags of each trial, within the protocol in workstream F.
- Wording of user-facing text, within the banned-term list and the tone of `design/DESIGN.md`. The owner reviews copy at each milestone.

## 13. How it is verified

- Every step ends in something a person can see or a test can prove; each workstream file states it per step and says when a person or a second machine is needed.
- The gates in [AGENTS.md](../../../AGENTS.md) section 4 run before a step is reported done: Release build, architecture tests, affected unit tests, the Native AOT publish where the kernel, dependency injection or serialisation is touched, and the Flutter wire, analyse and test commands where `ui`, `design` or `sdk/IntoChat.Sdk.UI` is touched.
- About thirty proofs cannot run in Linux CI and need a person: the macOS shell changes, restores, pairing, the two-machine test across a real router, and everything on the cluster.
- Each milestone ends with an acceptance pass by the owner on a packaged build.

## 14. How this lines up with DigitalBrain and v2

The owner asked how DigitalBrain as a general knowledge sharing framework fits with shared compute, shared storage and the apps. If the whole design is built, the honest statement at the end of the iteration is:

- **One pairing, one peer record, several scopes.** Compute, storage and knowledge sharing use the same device identity, the same pairing and the same revoke button. They differ only in scope.
- **Knowledge reaches a model as text.** Installed rules and notes are put in the prompt of whichever model answers (local, then the paired cluster, then cloud). Answering an exact repeated question with no model at all is an optional last step (G9), not a given.
- **Knowledge moves between people as a signed file.** Moving it between paired peers, and a shelf of bundles on a shared box, are the optional step G11. A shared box does not hold a team brain.
- **The Assistant can read and act on an allowed list of screens**, with typed tools kept for high-value actions. Apps do not route by synapses, and the documents should stop saying they do.
- **Real v2 progress:** an identity per device, pairing without a server, per-scope access, a tunnel between paired kernels (direct on the LAN; through home routers only where a relay is set up or the router allows it), a family GB10 cluster shared as an inference service, encrypted backup to a home box, and signed knowledge files. **Not yet:** everything listed under non-goals.

Cuts 1, 5 and 7 in section 9 each remove one of these. Workstream A's last step restates the vision and v2 documents to match what was actually built, in one pass.

## 15. Relationship to the app product briefs

A second draft, [docs/plans/app-product-briefs](../app-product-briefs/00-index.md), was written the same day from the owner's other session. It says what each app is for, how it should look, how an agent uses it, and what state it is in at M1 and M2. It builds on this design and changes none of its milestones.

- This design owns the shared work: the base, the kit, the daily loop, networking, the cluster, the knowledge loop, and the mechanism that marks a screen Ready, Preview or Hidden.
- The briefs own each app's state and look. Where they differ from workstream D's decision table (for example Tasks and Memory hidden at M1, and the Gallery, Spaces and Mesh Devices windows deleted and not hidden), D shows both, and the per-app state follows the briefs once the owner approves them.
- The briefs ask for Notes, Browser, Calls and Markdraw to be rebuilt to Ready at M2, which this design lists as a non-goal. That is a decision for the owner in the briefs, and it is a second block of work of about the size of M2.
- The briefs list shared work that no step here covers. Two items are adopted here: trimming a long chat to the model's window (step C-A9) and confirming a discovered cluster before use in M1 (step F10). The rest is planned with the briefs.
