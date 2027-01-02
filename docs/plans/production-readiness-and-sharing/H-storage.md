# Workstream H: Storage on a Spark

- **Status:** Draft, part of [DESIGN.md](DESIGN.md). Nothing in this file is built.
- **Milestone:** all steps (H1, H1a, H2 to H6) fall in **M4 Sharing and release** (DESIGN.md section 8). H1 can start when E5 and E8 are merged (both M3). Nothing in H is usable before E4b, E7a, E8 and A12.
- **Read at:** DESIGN.md was first written against `mac-optimizations` at `05e5e1ffa6`; this file and the other workstream files were read one commit later, at `c12f420992`.
- **Review level:** designed after the other seven workstreams, with one review pass, done on 2027-01-02. Its findings are in "Review status" and are folded into the text and the steps. A reconciliation pass on the same day brought the file in line with the rewritten DESIGN.md. A second pass, also on that day, applied the rulings R17 to R48 and fixed what a recheck found between the files. The last section lists what each pass changed.
- **How it was produced:** read from code, from the findings on storage and on the v2 gap in the assessment, kept outside the repository, and from the designs of the other workstreams. The review pass opened every code file that a step names. It also read [A-base.md](A-base.md), [E-trust-spine.md](E-trust-spine.md), [C-core-loop.md](C-core-loop.md), [B-ui-kit.md](B-ui-kit.md), [G-knowledge.md](G-knowledge.md) and [F-spark.md](F-spark.md). Nothing was built or run. Two facts were looked up in public documentation during the review (facts 25 and 26). The relay facts come from workstream E's lookups and are marked where they appear.

## Goal

The owner asked whether installing IntoChat on the Spark cluster uses its storage for data, and wants resource sharing to include storing data.

The answer today is no. A Spark stores none of a user's data. It is an inference gateway on the LAN.

At the end of this workstream one thing is true and provable: a person backs up a desktop to the paired Spark from Settings, the Spark holds an encrypted copy that cannot be opened without the person's passphrase, within a limit set per device, and the person restores that copy on another machine with the passphrase and finds their chats.

That is all. It is the smallest storage feature that a person would use, and it rides on the same pairing, peer record and revoke button as compute and knowledge sharing (DESIGN.md section 14).

Three terms, as DESIGN.md section 6 fixes them:

- **The Spark** is one IntoChat device: the kernel on the cluster's head box. The worker box runs no kernel and holds no backups (6.13).
- The Spark is a **shared box** (6.2). A person's desktop holds scopes on it, `storage.backup` among them. The Spark holds no scope on the desktop and reads nothing from that person's brain. Every request in this workstream goes from a desktop to the Spark.
- **The Spark's owner** is whoever runs commands on that box as the kernel's operating-system user, which under F18's unit is a service user. Such a command can read the presence file, so it counts as the person on the box (6.6).

## What is true today

Each line was read from code unless it says otherwise.

| # | Fact | Evidence |
| :-- | :--- | :--- |
| 1 | The Spark package has inference routes only. No storage, backup or file route exists in it. | `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs:19-55` |
| 2 | Every kernel, a Spark's included, maps a shard and manifest server under `/mesh/v1`: HEAD, GET and PUT for a shard, PUT and GET for a manifest. | `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs:57-62`; mapped at `os/IntoChat.Kernel/Hosting/RuntimeHostExtensions.cs:293` |
| 3 | No request can reach those routes today. Each handler asks for a client certificate and answers 401 without one, and the listener that would supply certificates is never bound. The route group itself is mapped as anonymous, so the certificate check is the first refusal a caller meets. | `os/IntoChat.OS/Custody/Host/Mesh/MeshEndpointFilters.cs:38-39`; `os/IntoChat.OS/Custody/Host/Mesh/MeshKestrelExtensions.cs:17, 46` (defined; no caller outside the file); `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs:55` |
| 4 | The shard routes take the data owner and the storage limit from a signed grant that the caller sends: `grant.IssuerBrainId` is the folder, `grant.MaxStorageBytes` is the limit. | `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs:73, 80, 89-99` |
| 5 | A shard PUT is safe to repeat. The body's SHA-256 must equal the id in the URL, an existing shard is left alone, the write goes to a temporary file and is renamed, and the limit is checked under a lock. | `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs:91-96`; `os/IntoChat.OS/Custody/Host/Mesh/FileSystemMeshShardStore.cs:16-45, 159-171` |
| 6 | The store keeps each owner's shards in a folder named by a hash of the owner id. One owner cannot name another owner's folder. Nothing in the folder says whose it is. | `os/IntoChat.OS/Custody/Host/Mesh/FileSystemMeshShardStore.cs:131-141` |
| 7 | The store cannot list or delete anything. Its interface has six methods: put, get, has, used bytes, put manifest, get manifest. | `sdk/IntoChat.Sdk.Storage/Mesh/EncryptedBrainManifest.cs:23-31` |
| 8 | The store keeps one manifest per brain id. A new one must carry the same owner key and a higher sequence number. There is no history. | `os/IntoChat.OS/Custody/Host/Mesh/FileSystemMeshShardStore.cs:74-114` |
| 9 | A whole shard is held in memory on the way in and on the way out. The route's own cap is 64 MiB (but see fact 26). | `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs:19, 105-118`; `os/IntoChat.OS/Custody/Host/Mesh/FileSystemMeshShardStore.cs:47-57` |
| 10 | Used bytes are found by listing the owner's folder on every write, once in the route and once in the store. One lock serialises all writes for all owners. | `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs:92`; `os/IntoChat.OS/Custody/Host/Mesh/FileSystemMeshShardStore.cs:14, 31, 143-157` |
| 11 | A client for the shard and manifest routes exists and has no caller. Only its envelope method is used. | `software/intochat/mesh/Runtime/Mesh/Domain/MeshPeerClient.cs:30-78`; callers only at `software/intochat/mesh/Runtime/Mesh/Transport/IrohMeshTransport.cs:30` and `software/intochat/mesh/Runtime/Mesh/Domain/MeshDirectEnvelopeTransport.cs:13` |
| 12 | The shard sealer derives its keys from the machine's custody master key and the brain id. Only tests call it. | `os/IntoChat.OS/Custody/Host/Mesh/ZeroKnowledgeShardSealer.cs:21-52`; `tests/IntoChat.Tests.Unit/Custody/PersistedCustodyAndBrainStateGoldenFacts.cs:72-76` |
| 13 | The peer record already has a field for allowed scopes, a byte limit and a request limit. | `sdk/IntoChat.Sdk.Cloud/Mesh/IMesh.cs:12-24` |
| 14 | The mesh options name a shard folder, a per-peer byte limit (10 GiB) and a per-shard limit. Nothing reads them. The options type is in the mesh package. The kernel project references that package; `os/IntoChat.OS` may not. | `software/intochat/mesh/Contracts/MeshOptions.cs:14-18`; `tools/IntoChat.Aspire/AppHost/Hosting/AspireSoftwareProjector.cs:147` (a projection only); `os/IntoChat.Kernel/IntoChat.Kernel.csproj:127` |
| 15 | The scope names in code are shard read, shard read-write, envelope relay and owner edge. `storage.backup` does not exist yet. | `sdk/IntoChat.Sdk.Identity/Mesh/CapabilityGrantVerifier.cs:10-16` |
| 16 | The shard store lives under the state folder of the home. On a Spark the unit sets only the old home variable, which the kernel's resolver does not read, so by code the shard folder falls back to the default home. | `os/IntoChat.Kernel/Hosting/RuntimeHostExtensions.cs:252-266`; `os/IntoChat.OS/Custody/Host/Custody/BrainStoreOptions.cs:6-7`; `eng/spark/intochat-spark.service:19` |
| 17 | The local backup builds the whole archive in memory, reads user files from the wrong folder with a cap of 256 files, and encrypts once with a key kept in a file next to the data. | `software/intochat/settings/Internal/Storage/BackupExportWorker.cs:129-198, 377-389` |
| 18 | Nothing restores. The second button in Settings decrypts the archive and reads its manifest. | `software/intochat/settings/Internal/Storage/BackupExportWorker.cs:223-262`; `software/intochat/settings/Internal/SettingsScreen.cs:521-562`; `software/intochat/settings/Internal/Panes/SettingsVaultAndAccessPanes.cs:178` |
| 19 | Vault secrets are sealed under the custody root key. That key is in the macOS Keychain, in DPAPI on Windows, or in a file under the custody folder on Linux. Chats and other grain state are not sealed under it; no code that writes grain state takes the root key. | `os/IntoChat.OS/Custody/Identity/Vault/VaultNeuron.cs:51, 118, 184`; `os/IntoChat.OS/Custody/Host/Custody/CustodyHosting.cs:34-56`; a search for users of `IMasterKeyCustody` finds the vault, the brain key signer and the machine key protector only |
| 20 | The Mesh Devices screen has a "Share Backup Storage" switch. It only flips a value in screen state. | `software/intochat/mesh/Internal/MeshDevicesScreen.cs:203, 359-360` |
| 21 | The storage SDK has an upload-session type, but its sessions live in memory for ten minutes and belong to the file mounts of the Files app. | `sdk/IntoChat.Sdk.Storage/StorageUploadSessions.cs:5-11` |
| 22 | Settings already has a backup panel in its Files pane and a seam through which other packages add rows to a pane. DESIGN.md and the rulings call this pane the Storage pane: in code the section is named Files and its heading starts with "Storage". | `software/intochat/settings/Internal/Panes/SettingsVaultAndAccessPanes.cs:145, 166-178, 205` |
| 23 | Settings screen state is one persisted record shared by every client of the brain. | `software/intochat/settings/Internal/SettingsScreen.cs:167` |
| 24 | A second set of routes is written against the same shard store: the marketplace's mesh skill routes. Nothing maps them. | `software/intochat/marketplace/Runtime/Workspace/Marketplace/MeshSkillEndpoints.cs:13-26, 64-72`; a search finds the class name only in its own file |
| 25 | The mesh peer client is registered with no timeout of its own, and the egress wrapper creates it by name without setting one. The .NET default for `HttpClient` is 100 seconds for the whole request. | `sdk/IntoChat.Sdk.Connectors/Http/MeshEgress.cs:99-107`, `sdk/IntoChat.Sdk.Connectors/Http/Egress.cs:184-188` (code); Microsoft Learn, `HttpClient.Timeout` (public documentation, looked up in the review) |
| 26 | No product code raises the server's request body limit for the mesh routes. Kestrel's default is 30,000,000 bytes, about 28.6 MiB, so the 64 MiB cap of fact 9 cannot be reached. | A search for `MaxRequestBodySize` finds it set per route only in the marketplace and ArtCraft packages (code); Microsoft Learn, `KestrelServerLimits.MaxRequestBodySize` (public documentation, looked up in the review) |
| 27 | Used bytes count `*.shard` files only. A temporary file left by a write that was killed is not counted, and nothing removes it. | `os/IntoChat.OS/Custody/Host/Mesh/FileSystemMeshShardStore.cs:143-157, 159-187` |
| 28 | The local export writes into a `backups` folder inside the home. Nothing deletes an old archive file. | `software/intochat/settings/Internal/Storage/BackupExportWorker.cs:117-121, 200-213`; `software/intochat/settings/Internal/SettingsScreen.cs:495-518` |
| 29 | Settings is marked as an owner surface. Its secret handler shows a refusal when the vault port does not accept the caller as present. The kernel's loopback proof can mint a person for a caller on the loopback address in Open posture, so "present" today is wider than DESIGN.md 6.6 allows. The owner-surface mark is not the person-only attribute, and no file in the Settings package carries that attribute. | `software/intochat/settings/Internal/SettingsScreen.cs:164, 361-372`; `os/IntoChat.OS/Custody/Identity/Edge/EdgeProofs.cs:57-72`; the person-only attribute is defined at `sdk/IntoChat/Contracts/AccessAttributes.cs:17`, and a search of `software/intochat/settings` finds no use of it |
| 30 | The kernel already has one subcommand that talks to the running kernel on the same machine. | `os/IntoChat.Kernel/Program.cs:7-11`; `os/IntoChat.Kernel/Hosting/SkillCliCommand.cs:8-30` |
| 31 | The only tests of this area are store tests. No test calls the shard routes. | `tests/IntoChat.Tests.Unit/Mesh/Wave8PersonalAeadAndMeshSyncFacts.cs:70, 113`; `tests/IntoChat.Tests.Unit/Mesh/CapabilityGrantVerifierFacts.cs:90` |
| 32 | The background export worker can reach a screen in two ways only: a notification, and a "latest result" record the screen reads. It has no way to push progress. | `software/intochat/settings/Internal/Storage/BackupExportWorker.cs:60-64, 350-375` |

What DESIGN.md and the other workstreams fix for this one. These are designs, not code. They are numbered S1 to S16 so that they are not mistaken for the steps of workstream D.

| # | Statement | Where |
| :-- | :--- | :--- |
| S1 | E5 deletes the port 7443 tier and does not open the shard and manifest routes. They stay mapped, declare no scope and are refused until H1 rewires them to read the data owner from the peer record. H1 also removes the grant reading from every shard and manifest handler, the two shard grant scope names and the revocation epoch check. If H is cut, E8 removes them instead and the routes stay closed. Workstream E owns the scope list, which holds `storage.backup`, and keeps the byte limit in the peer record. | DESIGN.md 6.4 and 6.9; steps E5 and E8 |
| S2 | Each install has a device id and a device signing key, sealed by custody in the key store: one folder inside the home that holds custody-wrapped, owner-only records. The Iroh seed, the brain key and the publisher key are records in the same store. The brain key and the publisher key are records separate from the device key and the Iroh seed. Each new home gets a unique brain id. This lands in M1. The far end of a tunnel finds the caller's peer record by the node id of the handshake; the caller states no id. | DESIGN.md 6.2 and 6.4; steps E2 and E4 |
| S3 | The brain key and the publisher key belong to the brain, that is to the person. They travel in a backup, so a restored install shows its chats and signs as the same publisher. The device signing key, the Iroh seed and the peer store never travel. | DESIGN.md 6.2 and 6.12 |
| S4 | Revoking a peer removes its record from the peer directory. | Step E8 |
| S5 | A box with no screen is managed by kernel subcommands that call local admin routes. For a person-only action the caller must hold the kernel's presence token: the command is run by the kernel's operating-system user and reads the presence file. F18's unit sets the home and the setting, named by E4b, that makes the kernel write a presence file readable only by the service user. E7a's commands and every person-only command on the box run as that user. A process that only connects on the loopback address is an agent. One check, built in step E4b, decides this for every workstream. E4b also provides it as a library call that an offline command can use with the kernel stopped. | DESIGN.md 6.6; steps E4b, E7a and F18 |
| S6 | The tunnel middleware counts requests per device per minute on every tunnel request and answers 429 above the limit. The limit is taken from the scope. `storage.backup` has a high request limit and a byte quota. | Steps E4 and E8 |
| S7 | Relay mode is off by default. n0's public relays are described by n0 as rate limited and for development use (E's lookup, not checked again here). | Step E6 and its relay part |
| S8 | A12 fixes the archive format in M2, with a stated key-derivation cost, a least passphrase length and a header that carries no names. H reuses it unchanged. The machine-bound root key is never copied or replaced; vault values are wrapped again under the passphrase. Vault secrets are in an archive written to a local file, and are left out by default of an archive sent to another machine, with a switch (owner decision 11). Restore is an offline command, run with the kernel stopped; there is no restore screen in this iteration. It has two cases. Into an empty home, the machine becomes a new device and pairs again. Over a home that holds data, after a person-only confirmation, the machine keeps its own device key, Iroh seed, peer store and root key, and only the brain's data is replaced. For an offline command, person-only means that it is run by the kernel's operating-system user; E4b provides that check as a library call. A restore is a move, not a copy: the command prints that before it starts, and the Settings backup row shows the same sentence and the command to run. | DESIGN.md 6.12 and 6.6; steps A12 and E4b |
| S9 | Three mechanisms, which are not the same thing. (1) E4b's presence check in the handler is the person-only check. (2) The existing person-only attribute admits a loopback caller today; E4b changes it so that it requires the presence token. (3) A row in Settings whose action only a person may take carries C-S1's person-only mark, a reserved key prefix, and the Assistant's screen tool refuses marked controls and secret fields. The mark only keeps the screen tool away from a control. It is put on the same controls as the check and is never the check. | DESIGN.md 6.6; steps E4b, C-S1 and C-A3c |
| S10 | The pick-file control is used by workstreams C and G. H does not use it. | DESIGN.md 6.9; step B13 |
| S11 | The knowledge shelf keeps bundle bytes in the file-backed content store, not in the shard store. The mesh skill routes of fact 24 are dead code; G deletes them in G1 (M2). | Step G1 |
| S12 | F plans nothing for storage except two entries in F16's example site file: the disk floor and the store folder settings that H1a defines. The head box runs the bare kernel from the linux-arm64 kernel tarball under F18's unit, with one home, and is updated by F18's pinned script, run by a person. | DESIGN.md 6.13; steps F16 and F18 |
| S13 | E4 gives callers one seam that returns an HTTP handler and a WebSocket connection for a device id. There is no local listening port and callers never get an address. | DESIGN.md 6.3; step E4 |
| S14 | There are three kinds of peer: own device, shared box, another person. Pairing a Spark always creates a shared box. Nobody marks a Spark "own device". | DESIGN.md 6.2 |
| S15 | The person-only list is final. Among its entries: changing or revoking a peer's scopes; exporting an archive that includes vault secrets; starting a restore; choosing where backups go; deleting a backup held on another machine. Nothing else is person-only. "Back up now", listing, checking and the daily switch are ordinary actions. | DESIGN.md 6.6 |
| S16 | Workstream C owns the Storage pane of Settings. A supplies the true storage status text through a contract and makes its own row edits. H adds its backup row. C's lane reviews both. | DESIGN.md 6.9; step A6a |

## Approach

### The shape in one paragraph

Workstream A's step A12 produces one encrypted archive file on the desktop. H cuts that file into fixed pieces, sends each piece to the paired Spark through the tunnel from step E4, and then records the archive on the Spark as an ordered list of pieces. The Spark keeps the pieces in a folder that belongs to the calling device. A second machine, once paired and allowed to read, lists the archives, fetches the pieces, checks them, and hands the rebuilt file to A12's restore.

### Choice 1: reuse the shard routes for the bytes, add a small archive record, leave the manifest routes closed

Three options were compared against the code.

| Option | For | Against |
| :--- | :--- | :--- |
| A. Reuse shard routes and manifest routes as they are | No new route | The manifest has one slot per brain and demands the same signing key every time (fact 8). Keeping two archives, or continuing after a restore on a machine with new keys, both fail. Owner and limit come from a grant, which DESIGN.md 6.4 removes (fact 4). |
| B. One new archive route that appends by offset to a file | Simple to reason about; writes straight to disk | Everything is new code. The existing store, its tests and the existing client stay without a caller. A second storage layout appears beside the first. |
| **C. Shard routes for the pieces, plus a new archive record (chosen)** | The tested parts are used as they are: a repeatable PUT checked by hash, a limit check, an atomic write, a per-owner folder, a HEAD that tells the client what is already there (facts 5, 6). The client has its first caller (fact 11). Each request is small, so a dropped connection costs one piece. Pieces are files, so an interrupted upload survives a restart of either side. | The store needs delete and list (fact 7). An abandoned upload leaves pieces behind that must be cleaned up. |

Option C is chosen. The archive record is new and small: an id, a time, a total size, a piece size and the ordered piece ids. It is not signed. The tunnel has already proven which device is calling, and the archive proves its own integrity with the passphrase key when it is opened. The record takes no free text from the client: no label, no host name, no note.

When H1 starts, the shard handlers still read a signed grant (fact 4). E5 has deleted the port 7443 tier and has not opened these routes: they declare no scope and every caller is refused (S1). H1 is the step that opens the three shard routes, and it opens them with the owner and the limit taken from the peer record (Choice 2). In the same step it takes the grant reading out of all five handlers, and removes the two shard grant scope names and the revocation epoch check that served the grant (S1). If H is cut, E8 makes that removal and nothing opens the routes.

The manifest routes stay closed. H has no use for them, they have no caller, and the bytes they write are not counted against any limit. H1 gives them no scope and, with the grant reading gone, their handlers can only refuse. Whether to delete them is an owner decision (H-5).

Content-defined chunking is not used. Every export is encrypted with fresh random values, so two archives share no bytes and there is nothing to deduplicate. Fixed pieces are enough. The session type in fact 21 is not used either: its sessions are lost when the kernel restarts, and a Spark restarts on every update.

### Choice 2: the data owner is the device id from the peer record

This obeys DESIGN.md 6.4 ("signed grants are not sent through the tunnel") and 6.2 ("mesh peers are keyed by device id, never by brain id"). It replaces fact 4.

- The Spark learns the caller from the QUIC handshake and finds that device in its own peer directory (S2). The folder is named from that device id, with a fixed prefix (`backup:` and the device id). The limit is the byte limit in that record.
- The device id cannot be claimed by another device: the caller states no id, and the record is found by the node id of the handshake (S2). H relies on that and adds no check of its own.
- The scope sits on one side only. The device's record on the Spark carries `storage.backup`; the Spark's record on the device carries nothing, because the Spark is a shared box (S14). The Spark never calls the desktop.
- A brain id is the wrong key. After a restore, two machines can hold the same brain id (see "Two machines with one brain" under Risks). Keyed by brain id they would share one folder, and each machine's clean-up would delete the other's archives.
- The caller supplies two things only: a piece id, which must equal the hash of the bytes, and an archive id that the Spark itself issued.
- A request that does not arrive through the tunnel is refused. There is no LAN path for storage before pairing. Workstream F's interim rule (a name sent as a label) is not enough here, because a label is not proof (DESIGN.md 6.2) and the label would decide whose data is returned.
- Revoking a peer closes its access. It does not delete its archives. Revoking removes the peer record (S4), and the folder name is a hash (fact 6), so the host writes a small owner note into each backup folder: the device id, the display name at the last write, and the times of the first and last write. Without it the Spark's owner could not tell whose archives a folder holds after a laptop is lost and revoked, which is the main restore case.

### Choice 3: a new machine reads the old machine's archives through a read permission that the Spark's owner gives

A restored machine is always a different device to the Spark. A second machine has its own device id. A wiped machine gets a new one at first run, because the device key is sealed in a file inside the home (S2) and is never in an archive (S3). So "read my own folder" never covers a restore.

The design adds one action on the host that only a person may take: **let device Y read the archives of device X**. It is a command, in the pattern of the commands E7a adds for listing peers and setting scopes, and it is admitted by the same person-only check (S5). It changes what a paired device may reach, so this file reads it as "changing a peer's scopes" in DESIGN.md 6.6. Device Y then sees X's archives in its own list, marked as made by X and read only. Y can fetch them. Y cannot delete them.

The first design moved X's files into Y's folder. The review changed that to a read permission, for two reasons. A move of many files is not one step: a crash in the middle leaves records that name pieces in another folder. And it would change the only stored copy at the moment that copy matters most. A read permission changes no stored byte and can be taken back.

X's archives stay until the Spark's owner deletes them. They do not count against Y's limit. The runbook tells the Spark's owner to delete them once the new machine has a complete backup of its own.

A wrong permission does limited harm: the reader gets ciphertext that needs a passphrase, plus the dates and sizes of the archives.

A permission without a command (the new machine proves it knows the passphrase) is possible and is listed as an option for the owner (H-2). It is more protocol and is not recommended for this iteration.

### Choice 4: H adds no second layer of encryption, and says plainly what the Spark's owner can do

The archive is encrypted on the desktop by A12 before any byte leaves: a key derived from a passphrase, AES-GCM per chunk. The Spark receives pieces of that ciphertext. H does not encrypt again.

The existing shard sealer is not used. It takes its keys from the machine's custody master key (fact 12). An archive sealed that way could not be opened on a new machine, which is the one case a backup exists for.

What a person with a shell on the Spark can see and do. The text in Settings (H3) says the same in fewer words.

| They can | They cannot |
| :--- | :--- |
| See which device stored an archive, by id and display name, when, how large, and how often. Sizes and times show how much a person uses the app. | Read the contents without the passphrase. |
| Try passphrases against a copy for as long as they like. Nothing limits the number of tries. The only defences are the strength of the passphrase and the cost of the key derivation, both stated by A12 (S8). | |
| Keep a copy after the person deletes an archive. A delete is a request to a box that other people run. | |
| Delete an archive, or hand back an older one. The person sees the date of what they fetch; nothing else warns them. | Change an archive without the fetch or the open failing: every piece is checked by hash, and the archive by its key. |

What is inside the ciphertext matters for the second row. By DESIGN.md 6.12 every archive holds the state database, the content store, graph files, the knowledge registry, installed packs and shelf content, and the brain key and the publisher key. A guessed passphrase therefore gives the chats and files, and the two keys: whoever holds them can act under the person's brain id and sign knowledge bundles as that person. Provider keys and tokens from the vault are not in an archive that H sends unless the person turned the switch on (owner decision 11, H-3). With the switch on, a guessed passphrase gives those too. The machine's root key is in no archive.

Two small rules keep the host from holding more than it must. The archive record has no free text (Choice 1), and A12's archive header carries no names (S8). The backup folders are created readable by the kernel's OS user only.

### What a person needs to restore on a new machine

1. IntoChat installed and started once on the new machine.
2. The passphrase. Nothing else opens the archive. No key from the old machine is needed.
3. A way to get the archive: pairing with the Spark (E7, E7a) and the read permission above.
4. Someone with a shell on the Spark for the pairing code and the read permission.
5. A terminal on the new machine. The restore is A12's offline command, run with the kernel stopped. There is no restore screen in this iteration (S8).

Not needed: the old machine, its disk, or its Keychain.

**What a restore does to keys.** DESIGN.md 6.12 settles what the first design left open between A12, E2 and H.

- The archive carries the brain key and the publisher key. The restored install runs under the old brain id, shows its chats and signs as the same publisher (S3).
- The archive carries no device signing key, no Iroh seed and no peer store. The restored machine is never device X again. To the Spark it is device Y, the device that paired in order to fetch.
- The restore never copies or replaces the machine's root key (S8). A machine that was started and paired before the restore can still open its own key store afterwards.
- A12's restore has two cases (S8). Into an empty home, the machine becomes a new device and pairs again. Over a home that holds data, after a person-only confirmation, the machine keeps its own device key, Iroh seed, peer store and root key, and only the brain's data is replaced. A machine that has paired in order to fetch has a home that holds data, so H's flow uses the second case. It stays device Y and stays paired with the Spark, and the read permission, which names Y's device id, still holds.

The flow:

| Step | Who | What |
| :-- | :--- | :--- |
| 1 | The person | Install, start once, give the display name. The machine is device Y. |
| 2 | The person and the Spark's owner | Pair Y with the Spark. The Spark's owner lets Y read X's archives. Both can be done in one sitting. |
| 3 | The person | In Settings: list, fetch one archive to a folder outside the home, check it with the passphrase. The row then shows the sentence that a restore is a move and the command to run. |
| 4 | The person | Quit IntoChat, so that the kernel is stopped. Run A12's restore command with that file, as the operating-system user the kernel runs as, and confirm that the brain's data in this home is replaced. |
| 5 | The person | Start. The machine runs under the old brain id and shows its chats. It is still device Y and still paired with the Spark. No second pairing and no second read permission are needed. |
| 6 | The person | Make a first backup from this machine. The Spark's owner then deletes X's archives and revokes any record left over. |

DESIGN.md 6.12 settles what the first pass left open: a restore over a home that holds data keeps the device key and the peer store. The flow above therefore takes one pairing, and the runbook is written for it. The fallback is the empty home: move the home aside, run the restore into the empty home, start as a new device and pair again. The read permission is then needed again only to list the old machine's archives. H4 has a proof line for the flow and one for the fallback.

A restore is a move, not a copy. Two live installs with one brain id are not supported. A12's restore command prints that before it starts, the Settings backup row shows the same sentence with the command to run (S8), and H's runbook repeats it.

What comes back and what does not:

| Thing | After restore |
| :--- | :--- |
| Chats, settings, memory, graph files, stored files | Back (the state database, the content store and the graph files; DESIGN.md 6.12). H changes nothing inside the archive. |
| The knowledge registry, installed packs and shelf content | Back (6.12). |
| The brain id, the brain key and the publisher key | Back (6.12). Without them the restored rows are there and the app does not show them. H4's test proves this end to end. |
| Secrets in the vault (provider keys, connector tokens) | Back only if the archive was sent with the switch on. Otherwise they are typed again, and the row says so. |
| Device identity (device id, device signing key, Iroh seed) and the list of paired peers | Never restored. They are never in the archive. Restoring them would make two machines claim to be one device. The machine keeps the ones it has when the restore runs over a home that holds data (S8). |
| Model files | Not in the archive. They are downloaded again. |
| The passphrase, if forgotten | Nothing can be restored. No copy of the key exists anywhere. The row says this before the first backup. |

### Limit, and what happens when the disk fills

- The limit is per device and is the byte limit in the peer record (fact 13). Step E8 sets it. A device paired to the Spark holds `storage.backup` on it (S14). The recommended default limit is 10 GiB, the value already in the options (fact 14); the Spark's owner changes it per device with E7a's command (H-1). Between two people's desktops nothing is stored by default (DESIGN.md 6.2), and H gives that case no screen.
- Used bytes are every piece in the device's folder, recorded or not. Archives that a device may only read do not count against it.
- Before sending, the client asks for the list, the bytes used and the limit. If the new archive does not fit, it says so before sending anything: how much is needed, how much is free, and that the Spark's owner can raise the limit.
- The host checks again on every piece, as the store does today. Over the limit, the piece is refused and the archives already stored are untouched.
- The host also refuses new pieces when free space on the store's disk would fall under a floor. A Spark's disk is shared with model files and with the kernel's own database, and a backup must not fill it. The floor has a built-in default and can be set in the site configuration. It stops backups from filling the disk. It does not stop a model download from filling it later; that is outside H.
- The limits of all devices can add up to more than the disk. The Spark owner's command (H1a) prints each device's use and limit, the totals, the free space and the floor, so that this can be seen.
- Pieces that no archive record names are removed by the host when the device has written nothing for seven days. The rule is by the device's last write, not by the age of a piece: an upload over a slow link can take longer than a day, and its first pieces must not be removed while later ones are still arriving. The client can also ask the host to drop its own unrecorded pieces at once, and does so before it starts an upload it cannot resume.
- Temporary files left by a killed write (fact 27) are removed by the same clean-up when they are older than an hour.
- Archives of a revoked device stay until the Spark's owner deletes them. The command lists them by the name in the owner note.

On the desktop: the archive file is written to local disk before it is sent and is kept until the Spark has recorded it. H2 then deletes it, because nothing else does (fact 28). A fetch for restore checks for free space first and says that the restore itself needs about as much again.

### Retention

DESIGN.md section 7 and decision 12 say that two backup archives are kept per device. The first design kept three and offered a setting from 1 to 10. The review cut that back.

- The client keeps the newest two complete archives per device: the latest, and the one before it in case the latest was made from bad data. The number is a constant, not a setting.
- A new archive is sent in full and recorded first. Only then is the oldest removed.
- If the new one does not fit beside the kept ones, the client removes the older one first, as long as one complete archive always remains. It never removes the last complete archive to make room.
- Every archive is a full copy. There is no increment. With two kept and one on the way, the limit must be about three times the archive size. Nobody has measured an archive yet.

### Resumable upload and download, and slow links

- Piece size is 4 MiB. It is fixed for one upload and written in the archive record. The host caps a piece for these routes at 8 MiB, far under what the server accepts (fact 26), because each piece is held in memory (fact 9).
- One piece at a time. Uploads share the tunnel with chat requests to the same Spark; several pieces at once would take the whole uplink.
- The client sets its own time limit per piece: ten minutes. It builds its HTTP client on the handler that E4's seam returns (S13), so it does not inherit the 100 second default (fact 25). With that default a 4 MiB piece needs a steady 0.34 Mbit/s or it fails, and it would fail again on every retry, so the upload would never move. Ten minutes allows about 56 kbit/s.
- Upload: the client keeps a small local note beside the archive file (piece size, pieces the host has confirmed). After a dropped connection, a closed laptop or a restarted Spark, the same local file produces the same piece ids and the upload continues where it stopped. Without the note the client asks HEAD for each piece (fact 5). The recording call is the final check: the host answers with the ids of any pieces it does not hold, and the client sends those.
- If the local file is gone, a new export has new bytes. The client asks the host to drop the old unrecorded pieces before it starts.
- The tunnel counts every request per device per minute, with the limit taken from the scope, and `storage.backup` has a high request limit beside its byte quota (S6). The client waits and retries on a busy answer. A 10 GiB archive is about 2,560 pieces, so the request limit still caps the rate: one request carries at most one 4 MiB piece. The figure is E8's; this file states none.
- Download: pieces are fetched in order into a part file. Each is checked against its id. After a break the client continues from the last whole piece.
- Relay. Relay mode is off by default (S7); a backup then runs only on the LAN or where a direct path exists. Through a relay the upload is slower, not different. The row in Settings shows whether the path is direct or relayed before the person presses the button. No speed is promised and none was measured.

### What the user sees

A row in the backup panel of Settings, added through workstream C's pane structure (DESIGN.md 6.9):

- Where: the paired device that stores the backup, by its display name, and the path (direct or relayed).
- Last backup: time and size. Space: used of limit, number of archives kept. All read from the Spark, none from saved screen state.
- **Back up now**. Progress (bytes sent of total) is shown when the pane is drawn and on a refresh. A notification arrives at the end or on failure. A live bar is not promised: the worker has no way to push to a screen today (fact 32).
- **Include provider keys and tokens**, a switch, off by default (owner decision 11). The line beside it says what on means: the secrets then sit on the other machine behind the passphrase.
- **Restore**, which lists the archives this device may read (date, size, which device made them), downloads one to a folder outside the home and checks it with the passphrase. It fetches and checks. It does not restore, and there is no restore screen in this iteration (DESIGN.md 6.12). After the check the row shows the sentence that a restore is a move, not a copy, and the command to run with the kernel stopped, with the path of the fetched file and the steps for this machine. The sentence is A12's (S8).
- A delete action on each of this device's own archives.
- Plain text about what the other device's owner can and cannot see, and that a lost passphrase cannot be recovered.

The passphrase is typed for one action and is never kept in screen state (fact 23).

**What only a person may do (DESIGN.md 6.6).** The list in 6.6 is final (S15). Four of its entries touch this row:

- choosing where backups go: the target chooser;
- deleting a backup held on another machine: the delete action;
- exporting an archive that includes vault secrets: the secrets switch, and a send made while it is on;
- starting a restore: A12's offline command, which is not a control in this row.

The target chooser, the delete action and the secrets switch carry C-S1's person-only mark, so the Assistant's screen tool stays away from them. The mark is never the check (S9). Their handlers call the one check from step E4b: the caller must hold the kernel's presence token. So does the **Back up now** handler when the secrets switch is on. A process that only connects on the loopback address is an agent and is refused; the check in code today would admit it (fact 29). H places the existing person-only attribute nowhere.

Nothing else in the row is person-only. **Back up now** with the switch off, the list, the fetch, the check and the daily switch are ordinary actions and carry no mark.

On the Spark, two of the owner's commands are person-only: the read permission, which changes what a paired device may reach, and the delete of a device's archives. They read the presence file as the kernel's operating-system user (S5) and are refused to a loopback caller that has no token. The list command is an ordinary action. Every one of these commands is refused through a tunnel.

### Scheduling

Manual first. A daily backup is step H6, optional and the first to cut. It needs the archive key with nobody present to type the passphrase. A12 fixes its format in M2 and H reuses it unchanged (S8), so H6 asks for no format change: it is built only if the format, as A12 fixed it, lets a derived key be kept sealed and reused. Otherwise it is dropped. It runs only when the path is direct, unless the person allows relayed backups. A daily run has nobody present, so it never includes vault secrets, whatever the secrets switch says: exporting an archive that includes them is person-only (DESIGN.md 6.6).

### Where the code goes

| Part | Place | Why |
| :--- | :--- | :--- |
| Routes, store, clean-up, local admin routes | `os/IntoChat.OS/Custody/Host/Mesh/` | The shard routes and store are there already, and E7a puts its local admin routes in the same file. Plain file work; no package reference needed. The new store interface stays here too: only the host uses it. |
| Archive record and list as wire records, their JSON context, the client port | `sdk/IntoChat.Sdk.Storage/Mesh/` | The host and the client both need the wire records. The Settings and mesh packages both reference this SDK. A12's archive format is in this SDK too. |
| Upload and download client | `software/intochat/mesh/` | The tunnel seam and `MeshPeerClient` are there. |
| Row, buttons | `software/intochat/settings/` | Workstream C owns the package and the Storage pane. H adds its backup row, and C's lane reviews it (S16). |
| Subcommand | `os/IntoChat.Kernel/Hosting/` | Beside E7a's mesh subcommand. |

The Settings package calls the client through the port in the SDK. It does not reference the mesh package.

H's own data on the Spark is plain files: pieces, records, owner notes, read permissions. That does not break DESIGN.md 6.1. The one state store is for grain state. These files are bulk ciphertext and must be readable before grains exist, like the peer directory of 6.5. The desktop's choices (target, the secrets switch, the daily switch) are Settings state and live in the one state store.

## In scope / Not in scope

**In scope**

- Sending the A12 archive from a desktop to the paired Spark, under the `storage.backup` scope, within a per-device limit.
- Listing, fetching and deleting a device's own archives.
- Resume after a break, in both directions.
- Keeping the newest two archives.
- A read permission from one device's archives to another device, given by the Spark's owner.
- A row in Settings: back up now, last backup, size, where, the secrets switch, and fetch and check for a restore.
- A proof across two machines.
- Optional: a daily backup.

**Not in scope**

- A shared file store, a folder on the Spark that shows up in the Files app, or team storage.
- Sync between a person's devices. A restore moves a brain; it does not merge two.
- Erasure coding, or copies spread over several peers. The cluster is one backup target: the worker box runs no kernel and holds no copy (DESIGN.md 6.13).
- Deduplication across people or across archives, and incremental backups.
- The brain manifest, the shard sealer, and the mailbox and delta code in the mesh package.
- A desktop acting as a backup host. The routes live in every kernel, so nothing in the design prevents it, but it gets no screen and no proof here.
- The archive format, the passphrase, what goes into the archive, and the restore itself. Those are A12, under DESIGN.md 6.12.
- Pairing, scopes, the tunnel, the peer directory and the person-only check. Those are E.
- A line about backups on the Spark cluster card. F plans none (S12); the Spark owner's command covers it.
- A setting for how many archives are kept, and a chooser for where a fetched archive is saved.
- Running a full kernel brain on the Spark for a user. The Spark stores files for a device; it does not host that person's chats.

## Steps

Seven steps: 1 small (H6), 6 medium (H1, H1a, H2, H3, H4, H5), 0 large. All are in M4 (DESIGN.md section 8; R16 as amended moves no step of this workstream). H6 is optional. The second pass added no step and dropped none.

### H1. Host side: backup pieces and archive records keyed by the paired device

**What**

The starting point is the state after E5 (S1): the three shard routes and the two manifest routes are mapped, declare no scope and are refused. The shard handlers still read a signed grant for the owner and the limit (fact 4).

1. Owner and limit. Take the caller from the tunnel's peer feature. The owner id handed to the store is `backup:` followed by the device id. The limit is the byte limit in that peer record. If the client-certificate check of fact 3 is still on these handlers, remove it from them too. A request with no tunnel peer is refused.
2. Grant clean-up. Remove the grant reading from every shard and manifest handler: the three shard handlers and the two manifest handlers (`os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs:72, 79, 88, 123, 143`). Remove the two shard grant scope names, `mesh.shard.rw` and `mesh.shard.read` (`sdk/IntoChat.Sdk.Identity/Mesh/CapabilityGrantVerifier.cs:12-13`), with the rule that lets one stand for the other (`:192-195`). Remove the revocation epoch check from the grant verifier (`:169-172`), and the policy member and the failure value once nothing else reads them (`:62`, `:45`). Tests that exist only for these go with them. Whatever of the verifier, the trust policy and the grant header helpers has no reader left after E5 and this step is deleted in the same pull request. The epoch fields of the cloud SDK's wire types, and the epoch that the mesh neuron keeps, are not the shard check and stay (see Risks). If H is cut, E8 makes this removal and the routes stay closed.
3. Scope. Declare `storage.backup` on the three shard routes. Give the two manifest routes no scope, so they stay refused. Their handlers now read no grant and touch no store: a request that reached one would only be refused.
4. Piece cap. The kernel passes 8 MiB when it maps the routes, in place of the 64 MiB default. The kernel also reads the shard folder option for the store's root when it is set, so a site can put backups on a chosen disk. The kernel reads the options because `os/IntoChat.OS` cannot reference the mesh package (fact 14).
5. The archive record and five routes under `/mesh/v1/backups`, all declaring `storage.backup`:
   - record an archive: the host checks that every named piece exists in the caller's folder, that all but the last have the stated piece size and that the sizes add up; it answers with the ids of any missing pieces; otherwise it assigns the id and the time. Recording the same ordered list twice returns the first record, so a retry after a lost answer makes no second record;
   - list: the caller's own records, the records it may read (H1a), bytes used, the limit, and whether the host is refusing new pieces for lack of disk;
   - get one record, with its piece ids;
   - delete one of the caller's own records, and the pieces that no other record of the caller names;
   - drop the caller's unrecorded pieces.
6. HEAD and GET of a piece look in the caller's own folder. GET also looks in a folder the caller may read, and there only at pieces that a record names.
7. The owner note: on every write the host stores the device id, the display name and the time in the device's backup folder (Choice 2).
8. Store: add delete, record read and write, record list and the owner note, under the same lock as put. The new interface is in `os/IntoChat.OS` beside the store; the published `IMeshShardStore` does not change. Backup folders are created readable by the kernel's OS user only.
9. Ids. A piece id must parse as the existing piece id type. An archive id is issued by the host in one fixed form (32 hex characters). Anything else is answered 400 before any path is built.
10. Register `storage.backup` as an enforced scope through E8's registration seam, so that the storage switch can appear on the devices screen.

**Reuse**

- Shard routes and their hash check: `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs:57-59, 69-103`; body reader with a byte limit at `:105-118`; the `maxShardBytes` parameter at `:43-47`.
- Store: put with limit and repeat-safe write at `os/IntoChat.OS/Custody/Host/Mesh/FileSystemMeshShardStore.cs:16-45`; per-owner hashed folder at `:131-141`; used bytes at `:143-157`; atomic write at `:159-171`.
- The two exception types and the store interface that stays as it is: `sdk/IntoChat.Sdk.Storage/Mesh/EncryptedBrainManifest.cs:5-12, 23-31`; piece id type `sdk/IntoChat.Sdk.Storage/Mesh/ShardCid.cs:25-44`.
- Limits on the peer record: `sdk/IntoChat.Sdk.Cloud/Mesh/IMesh.cs:16-18`. Options: `software/intochat/mesh/Contracts/MeshOptions.cs:14-18`.
- Registration and mapping: `os/IntoChat.Kernel/Hosting/RuntimeHostExtensions.cs:265-266, 293`.
- From E4: the `RequireMeshScope` metadata and the tunnel peer feature (device id, scopes, limits). From E8: the scope list and its registration seam. From E3a: the two-kernel harness. These are E's designs; none exists in code yet.
- What the grant clean-up removes: the scope names and the check in `sdk/IntoChat.Sdk.Identity/Mesh/CapabilityGrantVerifier.cs:10-16, 163-177, 192-195`; the authorisation the five handlers call, `os/IntoChat.OS/Custody/Host/Mesh/MeshEndpointFilters.cs:35-53`; the verifier tests that use the shard scope names, `tests/IntoChat.Tests.Unit/Mesh/CapabilityGrantVerifierFacts.cs:31-84`.
- Existing store tests as the pattern: `tests/IntoChat.Tests.Unit/Mesh/Wave8PersonalAeadAndMeshSyncFacts.cs:70-144`. No route test exists to change (fact 31).

**Files**

- `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs`
- `os/IntoChat.OS/Custody/Host/Mesh/MeshEndpointFilters.cs` (the grant authorisation that the shard and manifest handlers stop calling, and the certificate check if it is still there)
- `sdk/IntoChat.Sdk.Identity/Mesh/CapabilityGrantVerifier.cs` (the two scope names and the epoch check)
- `os/IntoChat.OS/Custody/Host/Mesh/FileSystemMeshShardStore.cs`, and a sibling file for records and the new interface
- `sdk/IntoChat.Sdk.Storage/Mesh/` (wire records and their JSON context)
- `os/IntoChat.Kernel/Hosting/RuntimeHostExtensions.cs`
- `tests/IntoChat.Tests.Unit/Mesh/` and `tests/IntoChat.Tests.E2E/Kernel/`

**Done when**

- Store tests show: delete removes a piece and frees its bytes; a record is refused when a named piece is missing and the answer lists it; recording the same list twice yields one record; with two records that share a piece, deleting one leaves the shared piece and the other record readable; the owner note holds the device id and name after a write; a folder of another store user (an owner id without the prefix) is never listed or changed.
- A two-kernel test (E3a, peers seeded through the E2a store, the host seeded on the device as a shared box) shows: a device with the scope stores and reads back a piece; a device without the scope gets 403; the same request made directly to the kernel's port, from loopback and from a non-loopback address, is refused; device B asking for a piece that device A stored gets 404; a piece whose bytes do not match its id is refused; a piece over the limit in the device's peer record is refused and the list is unchanged, whatever a grant header on the request claims; after the host restarts, the list is the same; a manifest request through the tunnel from a device that holds `storage.backup` is refused, with and without a grant header; the same shard request sent the other way, from the host to the device, is refused.
- A test sends piece ids and archive ids that hold dots, slashes, encoded slashes, upper case, and too few or too many characters. Each is answered 400 and the store's root holds no new file or folder.
- A search of the repository, with its output in the pull request, finds neither shard grant scope name, no grant reading in `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs` and no revocation epoch check in the grant verifier.
- The architecture tests show no new reference from `os/IntoChat.OS` to a software package.

**Size:** M

**Depends on:** E2 (device id and display name, M1), E2a (peer directory), E4 (tunnel, peer feature, scope metadata, default deny), E5 (the port 7443 tier deleted, these routes left closed), E8 (the scope list, its registration seam, the byte limit in the peer record; if H is cut, E8 makes the grant clean-up of item 2 instead), E3a (harness), G1 (M2: it deletes the mesh skill routes, the other reader of the shard scope names). On the Spark itself also A7 and F18, so that the store lands under the one home (fact 16).

### H1a. Host side: disk floor, clean-up, and the Spark owner's commands

Added by the review. It was part of H1, which was too large for one medium step.

**What**

1. Disk floor. A new piece is refused, with its own answer (507), when free space on the store's disk after the write would be under the floor. The floor is an option under `IntoChatOS:Software:intochat:mesh`, named `BackupDiskFloorBytes`, with a built-in default of 50 GiB. That figure is a guess; the site configuration on the Spark sets the figure to use from the model sizes. The store folder is the existing `ShardStorageDirectory` option under the same key (fact 14), which H1 starts to read. H1a defines these two settings, and F16's example site file carries them (S12). The floor's name is fixed here and not left to the builder, because F16 writes it in M2, before this step is built. Free space is read through a small seam so a test can fake it.
2. Clean-up, at kernel start and once a day, by the injected clock: remove temporary files older than an hour; remove unrecorded pieces in a backup folder whose owner note shows no write for seven days. It touches only folders that hold an owner note. It never touches a recorded piece.
3. Read permission. A small file in device Y's backup folder lists the devices whose archives Y may read.
4. The Spark owner's subcommands, in E7a's pattern, through local admin routes that declare no scope, so a tunnel caller is refused. The routes trust no address. Two of the three are person-only (DESIGN.md 6.6); their routes call E4b's check, and the command reads the presence file as the kernel's OS user (S5). The list route is an ordinary action: H adds no presence check to it, and it is admitted the way E7a's own listing route is.
   - list, an ordinary action: per device the name, the device id, whether it is still paired, each archive's time and size, bytes used, the limit, unrecorded bytes, and who may read whose archives; then the totals, the sum of the limits, free disk and the floor;
   - delete one archive, or everything of one device. Person-only: it deletes a backup;
   - allow and stop reading: device Y may read the archives of device X. Person-only: it changes what a paired device may reach.
5. A runbook section for the Spark's owner: the commands; that they must run as the service user the kernel runs as under F18's unit, because only that user can read the presence file (S5); how to delete a lost device's archives; and how to rebuild an archive by hand from the plain files when the kernel is down (join the pieces in the order the record gives).

**Reuse**

- The subcommand entry and its loopback call: `os/IntoChat.Kernel/Program.cs:7-11`, `os/IntoChat.Kernel/Hosting/SkillCliCommand.cs:8-30`.
- From E7a: the `mesh` subcommand and the local admin routes in `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs`. From E4b: the person-only check and the way a command reads the presence file. E's designs; not in code yet.
- The clock the routes already take: `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs:46, 53`.
- The store and the owner note from H1.

**Files**

- `os/IntoChat.OS/Custody/Host/Mesh/` (floor, clean-up, permission file, admin routes)
- `os/IntoChat.Kernel/Hosting/` (subcommand), `os/IntoChat.Kernel/Program.cs`
- `software/intochat/mesh/Contracts/MeshOptions.cs` (the floor option)
- `docs/guides/` (runbook section; exact place left to the builder)
- `tests/IntoChat.Tests.Unit/Mesh/`, `tests/IntoChat.Tests.E2E/Kernel/`

**Done when**

- With a faked free-space reading under the floor, a new piece is refused with 507, a piece that is already stored still answers as stored, and fetch and list still answer.
- With a fake clock: an unrecorded piece is still there after six days without a write and gone after seven; an unrecorded piece in a folder that was written to yesterday stays, whatever its own age; a recorded piece is never removed; a temporary file older than an hour is removed.
- Two-kernel test: before the permission, device Y's list does not show X's archive and a GET of its pieces answers 404. After it, Y's list shows the archive as made by X and read only, Y fetches every piece, and Y's delete of that record is refused. After the permission is taken back, 404 again.
- After X's peer record is removed, the list command still shows X's archives under X's last display name, and the delete command removes them and frees the bytes.
- Every admin route called through a tunnel is refused. The delete route and the allow and stop routes, called from the loopback address without the presence token, are refused; called by the subcommand, which holds the token, they answer. The list route answers the subcommand; H's code puts no presence check on it.
- A test binds the floor key and the store folder key, written as F16's example site file writes them, to the options and reads both values.

**Size:** M

**Depends on:** H1; E4b (the person-only check, M2); E7a (subcommand pattern and local admin routes). On the Spark itself also F18, whose unit sets the presence-file setting and the service user (S5). F16 (M2) carries the floor and the store folder in the example site file, under the keys this step defines. H1a does not wait for F16, and F16 does not wait for H1a.

### H2. Client: send an archive to a paired device

**What**

1. Add a small port in the storage SDK: targets (paired devices that give this device `storage.backup`, with used and limit), send, progress, cancel, list, fetch, delete.
2. Implement it in the mesh package. Ask E4's tunnel seam for the HTTP handler of the target's device id (S13) and build the piece client on it, with a ten-minute limit of its own (fact 25). The client never sees an address or a port. Remove the grant parameter, and the helper that writes the grant header, from the three shard methods and the two manifest methods of `MeshPeerClient`: no handler reads a grant after H1. Add the archive-record calls.
3. The archive to send. When a target is chosen, the export worker asks A12's writer for an archive without vault secrets, unless the person turned the switch on (owner decision 11). An archive with vault secrets is made only for a send that passed E4b's check in H3's handler. A job that comes without that, a daily run included, gets an archive without them. The worker then calls the port with that file. H writes no archive code; the option is A12's.
4. Refuse to send a file that does not start with A12's archive header. Nothing but an A12 archive ever leaves through this client.
5. Send: ask the host for the list; if there is no local note to resume from, ask it to drop unrecorded pieces; check space; cut the file into 4 MiB pieces; send one piece at a time, skipping those the note or a HEAD shows as stored; wait and retry on a busy answer (429, 503); stop with the numbers on a limit answer (413) or a full-disk answer (507); report progress; allow cancel; then record the archive, and send any pieces the host reports missing.
6. The local note beside the archive file: piece size and the pieces confirmed. The file made for sending is kept until the record is written. Then the file and the note are deleted. A local export that the person asked for is a separate file, which holds the vault secrets (S8); H2 does not touch it.
7. Retention: after a successful record, delete the caller's own archives beyond the newest two, under the rules in "Retention".
8. Count bytes and time with the existing backup meters.

The client never sees the passphrase. It is handed a finished, encrypted file.

**Reuse**

- `software/intochat/mesh/Runtime/Mesh/Domain/MeshPeerClient.cs:30-58` (has, put, get a shard), the two manifest methods at `:60-78`, header helper to remove at `:104-109`.
- Piece id: `sdk/IntoChat.Sdk.Storage/Mesh/ShardCid.cs:25-30`.
- The port pattern, an SDK interface implemented by the mesh package and used by Settings: `sdk/IntoChat.Sdk.Cloud/Mesh/IMeshSettingsPort.cs:36-42` with `software/intochat/mesh/Runtime/Mesh/KernelMeshSettingsPort.cs:15-19`.
- The queue and worker that run an export off the screen: `software/intochat/settings/Internal/Storage/BackupExportWorker.cs:45-65, 84-112`. A12 rewrites this file first; H2 adds the call after it.
- Meters: `sdk/IntoChat/Telemetry/IntoChatTelemetry.cs:140-142`.
- From E4: the tunnel client seam. E5 deletes the certificate client registered at `software/intochat/mesh/MeshSoftware.cs:96-103`; H2 registers its client on E4's seam in its place.
- From A12: the archive file on disk, its header, its reader, and the writer option that leaves vault secrets out.

**Files**

- `sdk/IntoChat.Sdk.Storage/Mesh/` (the port)
- `software/intochat/mesh/Runtime/Mesh/Domain/MeshPeerClient.cs`
- `software/intochat/mesh/Runtime/Mesh/Backup/` (new)
- `software/intochat/mesh/MeshSoftware.cs` (registration)
- `software/intochat/settings/Internal/Storage/BackupExportWorker.cs` (make the archive for sending, then call the port)
- `software/intochat/mesh/Specs/`, `tests/IntoChat.Tests.E2E/Kernel/`

**Done when**

The two-kernel tests here run with the durable state store on, not with memory storage as E3a's own tests do, because A12's export takes a snapshot of it.

- Kernel 1 exports an archive and sends it to kernel 2. The list on kernel 2 shows one archive of the same size. The pieces in kernel 2's store, joined in the order of the record, are byte-equal to the local file. A12's verifier opens the joined file with the passphrase and refuses it with a wrong one.
- With a secret stored on kernel 1 and the switch off, A12's reader finds no vault entry in the archive that was sent. With the switch on, it finds one.
- A plain file without A12's header is refused by send, and kernel 2 receives no request.
- The test stops kernel 1 after some pieces, starts it again and sends again: no piece that kernel 2 already held is sent a second time (the test counts PUT requests on kernel 2), and the archive is recorded once.
- The test restarts kernel 2 in the middle of an upload: the upload completes after it is back.
- A test server that delays each piece by more than 100 seconds still receives the whole archive. (A unit test of the client against a slow handler; it does not need two kernels.)
- With a limit smaller than the archive, send fails before any piece is sent and names needed and free bytes. With three sends in a row, the list holds the newest two. After a recorded send, the file made for sending and its note are gone.
- A marker string written into a chat on kernel 1 is not found in any file under kernel 2's store. This line is a cheap extra. It proves little by itself if the archive is compressed; the verifier line above is the proof that only ciphertext left.

**Size:** M, at the upper end.

**Depends on:** H1; A12 (the archive file, its header, the passphrase key, the verifier, the option that leaves vault secrets out); E4 (the tunnel client seam, keyed by device id); E5 (the certificate client gone); E3a (harness); A6 (the durable store the tests run on).

### H3. Settings: the backup row

**What**

1. In the backup panel of Settings add the row described in "What the user sees": target, path, last backup, size, used of limit, archives kept, **Back up now**, the secrets switch, **Restore**.
2. With no paired device that offers storage, show one line that says so and points to the devices screen. Show nothing that is not read from the port.
3. Progress is read from the port when the pane is drawn and on a refresh action. The existing notification arrives at the end or on failure.
4. Person only (DESIGN.md 6.6). The target chooser, the secrets switch and the delete action carry C-S1's person-only mark. Their handlers call E4b's check and refuse a caller that does not hold the presence token. The **Back up now** handler calls the same check when the secrets switch is on, before it queues the job. None of them relies on the check of fact 29, and the mark is not the check. **Back up now** with the switch off, and the list, fetch and check actions under **Restore**, are ordinary actions and carry no mark.
5. Text: what the other device's owner can see and do, what they cannot, that a lost passphrase cannot be recovered, what is not in a backup, and that deleting on the other device is a request. The line about secrets follows owner decision 11: a sent archive always holds the brain key and the publisher key, and holds provider keys and tokens only when the switch is on. The row also carries the sentence that a restore is a move, not a copy, and the command to run; the sentence is A12's (S8).
6. H edits nothing else in the Storage pane. C owns the pane. The lines that name database engines that are not in use are A's to correct: A supplies the true storage status text through a contract (A6a) and makes its own row edits. H adds its backup row only, and C's lane reviews it (S16).

**Reuse**

- Panel and rows: `software/intochat/settings/Internal/Panes/SettingsVaultAndAccessPanes.cs:145, 166-178`; the seam for rows from other packages at `:205`.
- Export signal and handler: `software/intochat/settings/Internal/SettingsScreen.cs:127-131, 495-518`.
- Completion notices: `software/intochat/settings/Internal/Storage/BackupExportWorker.cs:350-375`.
- From E4b: the person-only check.
- From C: the pane structure and the person-only mark (C-S1), the screen tool's refusal (C-A3c), and the rule that a passphrase travels in the action only, never in screen state (fact 23). From B: fixtures (B1), the copy check (B11).

**Files**

- `software/intochat/settings/Internal/Panes/SettingsVaultAndAccessPanes.cs`
- `software/intochat/settings/Internal/SettingsScreen.cs`
- `software/intochat/settings/Specs/`
- a fixture for workstream B's picture loop, in B1's format

**Done when**

- A spec with a fake port shows: the row lists the target by name with used and limit; with no target it shows the empty line; **Back up now** queues one job; the job asks for an archive without vault secrets unless the switch is on; a failure shows the reason.
- A spec asserts that the persisted screen state holds no passphrase after a backup and after a check.
- A spec shows that the target chooser, the secrets switch and the delete action carry the person-only mark, and that **Back up now** and the list, fetch and check actions do not. A scenario in C's integration host (step C-A0a) shows, for the kinds of caller C-A0a offers that do not hold the presence token, that such a caller cannot choose a target, turn the secrets switch on, send while the switch is on, or delete an archive, and that its list action is answered. One more line, using E4b's test helper, shows that the same handlers refuse a loopback caller that has no presence token and accept a caller that has it.
- The fixture renders in both default themes in the picture loop.
- A person on a packaged build sees the last backup time, the size and the Spark's name after a backup. This needs a person and a paired Spark.

**Size:** M

**Depends on:** H2; E4b; C-S1; C-A0a and C-A3c for the refusal scenario; B1, B11; E6 for the path line; E8 for the scope and limit shown; A12 for the sentence and the command the row shows. The row lands on top of A's edits to the same pane (A6a) and is reviewed by C's lane.

### H4. Fetch on another machine and hand over to A12's restore

**What**

1. Client: list the archives this device may read; check free disk space; fetch one, piece by piece, into a part file; check each piece by hash; continue after a break; check the total size; rename.
2. The fetched file goes to a restore folder outside the home: a folder beside the home, on the same disk, whose full path the screen shows. It stays outside the home so that a restore, which replaces or fills the home, never runs over its own input. The pick-file control of B13 is not used (S10): this file is written by the kernel on the machine where it is needed.
3. Check the fetched file with A12's verifier and the typed passphrase. Say clearly: complete or not, opens or not.
4. Hand over. H adds no restore code and no restore screen. After the check the row shows the sentence that a restore is a move, not a copy, and the command to run with the kernel stopped, with the path of the fetched file and the steps for this machine. Starting a restore, and confirming that a home's data is replaced, belong to A12's offline command and are person-only (DESIGN.md 6.6 and 6.12): the command is run by the kernel's operating-system user, and E4b provides that check as a library call. The fetch and check controls are ordinary actions.
5. The runbook for a new machine, following the flow in "What a person needs to restore": install, start once, pair with the Spark, have the Spark's owner give the read permission, fetch, check, quit IntoChat, run A12's restore command and confirm, start, make a first backup, have the Spark's owner delete the old archives. The machine keeps its device id and its pairing through the restore (S8), so the runbook has one pairing. It gives the empty-home route as a fallback, where the machine becomes a new device and pairs again. It says that a restore is a move: the old machine must not keep running on the same data.

**Reuse**

- `software/intochat/mesh/Runtime/Mesh/Domain/MeshPeerClient.cs:50-58` (get a shard); the port from H2.
- A12's archive reader and verifier in `sdk/IntoChat.Sdk.Storage`, and A12's restore command.
- The verify flow in Settings: `software/intochat/settings/Internal/SettingsScreen.cs:521-562`.
- The read permission and its command from H1a.

**Files**

- `software/intochat/mesh/Runtime/Mesh/Backup/`
- `software/intochat/settings/Internal/SettingsScreen.cs` and `software/intochat/settings/Internal/Panes/SettingsVaultAndAccessPanes.cs`
- `docs/guides/` (one short runbook; exact place left to the builder)
- `software/intochat/mesh/Specs/`, `software/intochat/settings/Specs/`, `tests/IntoChat.Tests.E2E/Kernel/`

**Done when**

These tests need only two kernels at a time, so E3a's harness is enough: kernel 1 is stopped once its archive is stored.

- Kernel 1 writes a chat and sends an archive to kernel 2, then stops. Kernel 3 starts with an empty home, pairs with kernel 2 and lists nothing. After the read permission from device 1 to device 3 is given on kernel 2, kernel 3 lists the archive, fetches it, and the file is byte-equal to the one kernel 1 made. The file is outside kernel 3's home.
- The test breaks the fetch in the middle: it continues from the last whole piece.
- A piece changed on kernel 2's disk makes the fetch fail with a message that names the piece. A wrong passphrase fails the check with a clear message.
- Restore. Kernel 3 is stopped. A12's restore command replaces the brain's data in kernel 3's home from the fetched file, with the confirmation given. The test runs the command as the operating-system user that owns the home, which is what E4b's library check asks of an offline command. Kernel 3 starts and **shows the chat made on kernel 1**. Its brain id is kernel 1's. Its device id is not device 1's.
- After that restore kernel 3 still has the device id it paired with, and its peer store still holds kernel 2. It lists the old archive without pairing again and without a new read permission, and a new backup of its own is then recorded.
- The fallback. With kernel 3's home moved aside, the restore runs into the empty home. Kernel 3 starts with a device id it did not have before and cannot list until it has paired again. After a new read permission it lists the old archive.
- The bold line is the proof that the restored install runs under the old brain id (S3). If it does not hold, the fault is in A12 or E2, and H4 cannot be reported done.

**Size:** M

**Depends on:** H1a, H2, H3; A12 (verifier, the restore command and its two cases, the brain key in the archive); E2 (the key store that receives the brain key and the publisher key records, with its seam proven for both cases of a restore); E2a (the peer store that a restore over data keeps); E4b (the library check the restore command uses); E7 and E7a (pairing, also on a box with no screen).

### H5. Proof across two machines

**What**

A written checklist and a recorded run, with a person, two desktops and the Spark.

1. On machine 1: write a chat with a marker sentence, store a memory, one attached file and one secret. Back up to the Spark from Settings, with the secrets switch off.
2. On the Spark: run the list command and note bytes used for machine 1. Search the stored files for the marker sentence. Rebuild the archive by hand from the pieces, as the runbook says, and compare its hash with the one machine 1 made.
3. On machine 2, never used before: follow the runbook to the end. Note how many times the Spark's owner was needed and how many pairings it took.
4. Repeat once with machine 1 itself after its home is deleted, this time from a backup made with the secrets switch on. Machine 1 starts from a fresh home, so it pairs as a new device before it fetches. On a Mac also remove the root key from the Keychain first. Workstream A's review infers, from how macOS behaves, that the key outlives the home; that was not observed.
5. Once with the network cut in the middle of the upload. If the relay part of E6 is set up, once from outside the LAN, with the time it took.
6. Revoke machine 1 on the Spark, then check that the list command still names its archives, and delete them.
7. Record sizes, times, the path shown, the free space on the Spark before and after, and what happened to the stored secret in each run, in `docs/reports/`.

**Reuse**

- The two-machine session and checklist of step E11, and the mesh status from E6 for the path.
- The tests of H4 as the automated half.

**Files**

- `docs/reports/` (one results file)
- the runbooks from H1a and H4, corrected by what the run finds

**Done when**

- Machine 2 shows the chat, the memory and the file from machine 1. The same for machine 1 after its home was deleted.
- The secret is absent after the run with the switch off and readable after the run with the switch on.
- The marker sentence is not found in the Spark's store, and the archive rebuilt by hand has the same hash.
- The interrupted upload finished after the network came back, without starting over.
- The results file is in the repository. It says plainly what did not come back, how many pairings the restore took, and the measured size and time of one archive. No address, user name or home path is written into it.
- This step needs a person, two machines and access to the Spark. It cannot run in CI.

**Size:** M (most of it is a person's time and the fixes the run turns up)

**Depends on:** H1 to H4; A6 and A7 on both desktops; A12; E7a, E8; F18 on the Spark, which installs the kernel tarball of A16a's pre-release with A10's native mesh library inside; the relay part of E6 and E11 for the part outside the LAN.

### H6. Daily backup (optional, first to cut)

**What**

A switch in the row: back up once a day. It runs only when a target is set, the last backup is older than a day, and the path is direct (a second switch allows relayed). It needs the archive key without a person present. It is built only if A12's format, as fixed in M2, lets a derived key be reused; H asks for no change to that format. The key is then kept sealed on the machine, and the passphrase itself is still not stored. The stored key opens every archive made with it, so it is as sensitive as the passphrase. Both switches are ordinary actions (DESIGN.md 6.6) and carry no person-only mark. A daily run has nobody present, so it always asks for an archive without vault secrets, whatever the secrets switch of H3 says. A failed run shows in the row and as a notice. Retention from H2 applies.

**Reuse**

- The worker and queue at `software/intochat/settings/Internal/Storage/BackupExportWorker.cs:45-65, 84-112`; `TimeProvider` as the clock, as the worker already takes it at `:76`.
- The secret vault port that Settings already holds: `software/intochat/settings/Internal/SettingsScreen.cs:168`.

**Files**

- `software/intochat/settings/Internal/Storage/BackupExportWorker.cs`
- `software/intochat/settings/Internal/SettingsScreen.cs` and `software/intochat/settings/Internal/Panes/SettingsVaultAndAccessPanes.cs`
- `software/intochat/settings/Specs/`

**Done when**

- A spec with a fake clock shows: one run after a day has passed, none before; no run when the path is relayed and relayed backups are off; a failed run is shown and tried again the next day.
- With the secrets switch on, a daily run still asks for an archive without vault secrets.
- The persisted state holds no passphrase and no key.

**Size:** S

**Depends on:** H2, H3; A12's format as fixed in M2 allowing a derived key to be reused. If it does not, this step is dropped, not reworked.

### Order and total

H1, then H1a and H2 side by side, then H3 and H4 side by side, then H5. H6 last or not at all.

| Step | Title | Size | Milestone |
| :-- | :--- | :-- | :-- |
| H1 | Host: pieces and archive records keyed by the paired device | M | M4 |
| H1a | Host: disk floor, clean-up, the Spark owner's commands (added by the review) | M | M4 |
| H2 | Client: send an archive, resume, keep two | M | M4 |
| H3 | Settings: the backup row | M | M4 |
| H4 | Fetch on another machine, hand over to A12's restore | M | M4 |
| H5 | Proof across two machines (needs a person) | M | M4 |
| H6 | Daily backup (optional, first to cut) | S | M4 |

The size is about three to four agent-weeks, one step after another. That is a size for planning read from code, not a promise and not a date. The first design said two to three; the review added a step and the restore flow is longer than it assumed. Work starts only after E5 and E8 are merged, and H4 cannot finish before A12, which is a large step of its own. DESIGN.md section 9 lists this workstream as cut 7. If it is cut, the shard and manifest routes stay closed (DESIGN.md 6.9).

## Review status

This workstream was designed after the other seven. They each had a full attack by a reviewer against the code. This one had one review pass, on 2027-01-02. The reviewer opened the code each step names and read the other workstream files listed at the top. Nothing was built or run. Treat the sizes, and the reading of the seams from E and A, with more doubt than in the other files: E's and A's steps are designs too, and H is the last to build on them.

Findings of that pass. The last column was brought up to date in the two reconciliation passes.

| # | Severity | Finding | What the design now does about it |
| :-- | :--- | :--- | :--- |
| 1 | blocker | The restore flow could not be carried out. The design paired the new machine, fetched, restored, and expected it to stay paired. A12 restored only into an empty home and put the old root key into the platform store. E2 seals the device identity under the root key and refuses to start if it cannot open it. | Settled by DESIGN.md 6.12: the root key is never copied or replaced, and a restore may replace a home after a person-only confirmation. Restore is A12's offline command. Over a home that holds data the machine keeps its device key and its peer store, so it stays paired. "What a person needs to restore" is one flow with one pairing. H4 proves it. |
| 2 | blocker | The brain id after a restore was not thought through. With the brain key unreadable, the restored install gets a new brain id and shows none of the restored chats. | Settled by DESIGN.md 6.12: the brain key and the publisher key are in every archive. The fix itself is in A12 and E2. H4's line "shows the chat made on kernel 1" is the test, and H4 cannot be reported done until it holds. |
| 3 | blocker | Slow links. Piece requests inherit a 100 second limit (fact 25); an 8 MiB piece then needs 0.67 Mbit/s or fails on every retry. The sweep removed unrecorded pieces older than a day, which deletes the start of an upload that takes longer than a day. Abandoned pieces counted against the limit until swept. | Pieces are 4 MiB with a ten-minute limit set by the client, on the handler from E4's seam (S13). Clean-up goes by the device's last write, after seven days. A call drops a device's own unrecorded pieces at once. H2 has a slow-handler test. |
| 4 | blocker | H and E edited the same handlers in opposite ways. E5 opened the shard and manifest routes under `storage.backup` and kept a signed grant as the owner label; H1 removed the grant and closed the manifest routes. | Settled by DESIGN.md 6.9: E5 does not open these routes. H1 is the only step that does. It declares `storage.backup` on the three shard routes, takes the owner and the limit from the peer record, reads no grant (6.4) and gives the manifest routes no scope. In the same step it removes the grant reading from the manifest handlers, the two shard grant scope names and the revocation epoch check. |
| 5 | major | The transfer moved one device's files into another's folder. A move of many files is not one step, and it changes the only stored copy during a restore. | Replaced by a read permission (Choice 3). No stored byte changes. Y cannot delete X's archives. |
| 6 | major | After a device is revoked its peer record is gone (S4) and the folder name is a hash (fact 6). The Spark's owner could not tell whose archives a folder holds. The main restore case starts with a lost, revoked laptop. | H1 writes an owner note in each backup folder. H1a's list command reads it. H1a and H5 test it. |
| 7 | major | Owner present. The row's actions had no person-only mark and no check in their handlers. The Assistant's screen tool could have started a backup, a fetch or a delete. | The actions on the list in DESIGN.md 6.6 are marked and their handlers call E4b's check: the target chooser, the delete action, the secrets switch, and a send while that switch is on (H3). The other actions are ordinary. H3 has a refusal scenario that includes a loopback caller without the presence token. On the host, the delete and the read permission use the same check, and every admin route is refused through a tunnel (H1a). |
| 8 | major | Privacy was stated too strongly ("the Spark cannot read it"). The archive carried the root key and every secret behind the passphrase. The Spark's owner can guess without limit, keep a copy after a delete, and hand back an older archive. | DESIGN.md 6.12: the root key is in no archive; vault secrets are left out of a sent archive by default (owner decision 11); A12 states a key-derivation cost and a least passphrase length and writes a header with no names. The Goal, Choice 4, H3's text and Risks say what can and cannot be done. The record takes no free text. Folders are private to the kernel's OS user. |
| 9 | major | Disk. Temporary files of a killed write are never removed or counted (fact 27). The desktop never deletes a local archive file (fact 28). A fetch did not check free space. The disk floor could not be tested and had no default. Limits can add up to more than the disk. | H1a: clean-up of temporary files, a floor with a default and a fake-able reading, totals in the list command. H2 deletes the file made for sending after the record. H4 checks free space. |
| 10 | major | H1 held eight items: three changed routes, four new ones, a new store surface, a floor, a sweep and four owner commands. That is not one medium step. | Split into H1 and H1a. Total corrected to three to four agent-weeks. |
| 11 | major | Another user of the same store exists: the marketplace's mesh skill routes (fact 24). A sweep of "pieces no record names" would delete its data. The design also told G that the knowledge shelf uses the shard store; G's file says it uses the content store (S11). | G deletes those routes in G1 (M2), before H starts. Backup owner ids still carry a prefix, and clean-up and listing touch only folders with an owner note. H needs nothing else from G. |
| 12 | major | Deleting a record "and its pieces" breaks a second record of the same pieces, which a retry after a lost answer would create. | Recording is repeat-safe (same list, same record). Delete removes only pieces no other record names. Both are tested in H1. |
| 13 | major | Bigger than asked. The design kept three archives, with a setting from 1 to 10, and asked F for a line on the cluster card that F does not plan (S12). | Two archives, a constant, no setting (DESIGN.md decision 12). The cluster card line is dropped; the Spark owner's command covers it. |
| 14 | major | The pick-file control was named for choosing where the fetched archive goes. It moves content through the kernel with a size limit and does not fit a file of several gigabytes that is already on the machine. The design also did not say where the file goes. | The file goes to a folder beside the home, shown on screen. DESIGN.md 6.9 now names C and G as the users of B13, not H (S10). |
| 15 | major | Three "done when" lines could not be proved: "no request value reaches a file path"; the marker string (no proof if the archive is compressed); and H4's last line, which was conditional on something A12 did not do. | Replaced by a list of bad ids that must answer 400; a verifier check plus a guard that only A12 archives are sent; and explicit restore lines in H4. |
| 16 | major | "Progress pushed to the screen by the worker." The worker can send a notification or leave a result to be read; nothing pushes (fact 32). | Progress is read when the pane is drawn or refreshed. No live bar is promised. |
| 17 | minor | Seams named loosely. The command seam is E7a, not E7. The harness is E3a. E3a runs with memory storage; H's tests need the durable store. A three-kernel test is not needed. | Steps name E7a and E3a. H2 says its tests run on the durable store. H4 uses two kernels at a time. |
| 18 | minor | The new store interface was placed in the published SDK. Only the host uses it. | It stays in `os/IntoChat.OS`. The SDK gets the wire records and the client port. |
| 19 | minor | "Read the host options" did not say who reads them. `os/IntoChat.OS` cannot reference the mesh package. | The kernel reads them when it maps the routes (fact 14). |
| 20 | minor | The 16 MiB cap was argued from a 64 MiB limit that the server never allows (fact 26). | Cap 8 MiB, pieces 4 MiB. |
| 21 | minor | A HEAD before every PUT doubles the requests against E4's per-minute count (S6). | The local note and the "missing pieces" answer of the record call replace most HEADs. |
| 22 | minor | The dead "Share Backup Storage" switch (fact 20) had no owner for its removal. | E owns that screen (DESIGN.md 6.9). Listed under Needs: E7 removes the dead switch when it binds the screen, and E8 adds the one that sets the scope. |
| 23 | minor | C-S1 listed B, D, E and F as adding rows to Settings, not H. | DESIGN.md 6.9 now lists H among the workstreams that add rows through C's pane structure. |
| 24 | minor | H4 offered a "restart into restore" button of its own. | Removed. H adds no restore code and no restore screen; the row shows A12's restore command. |
| 25 | minor | H6's key reuse would need a change to A12's format if it is not there from the start. | A12 fixes the format in M2 and H reuses it unchanged. H6 asks for no change and is dropped if the format does not allow reuse. |
| 26 | checked, no change | Can one device claim another's folder by stating its device id? | No, by E's design: the caller states no id, and its record is found by the node id of the handshake (S2). H relies on it. |
| 27 | checked, no change | Does keeping H's data in plain files break DESIGN.md 6.1? | No. See "Where the code goes". |
| 28 | checked, no change | Are the seams in Settings, the store and the client where the steps say? | Every path and line in the Reuse lists was opened. Lines cited for E, A, B and C steps are designs, not code. |

Findings from the reviews of workstreams A and E that this design had to obey. They are listed so that none is dropped between workstreams.

| Finding (source) | What this design does about it |
| :--- | :--- |
| Shard and manifest routes use the grant issuer as the data owner; changing who issues grants mixes every peer's data (E review, blocker) | H1 takes the owner from the host's own peer record, by device id, as DESIGN.md 6.4 and 6.2 say. No grant is read. E5 leaves the routes closed until then (6.9). See finding 4. |
| A tunnel caller looks like a loopback caller (E review, blocker) | H's routes accept only a request that carries the tunnel's peer feature, and declare a scope. H1's test calls the same routes directly and expects a refusal. |
| Peers do not survive a restart if they live in grain state (E review, blocker) | H depends on the file-backed peer directory of DESIGN.md 6.5 (E2a). H's own data is plain files. H1's test restarts the host. |
| Vault files in an archive are unreadable without the old machine's root key (A review, major) | DESIGN.md 6.12: vault values are wrapped again under the passphrase and the root key is never copied. An archive that H sends leaves them out by default (owner decision 11). H5 restores on a second machine and on a machine whose Keychain item was removed. |
| Streaming encryption needs a new chunked format; the export cannot stay in memory (A review, major) | H2 takes a file on disk and reads it piece by piece. H never holds the archive in memory. H depends on A12 for the format. |
| Restore code cannot live in the Settings package if the launcher runs it; the format belongs in an SDK project (A review, major) | H puts its wire records and its port in the same SDK project and calls A12's verifier and restore; it adds no restore code of its own. |
| A passphrase typed into a Settings field becomes shared, persisted screen state (A review, major) | H3 and H6 carry it in the action only; specs assert the persisted state holds none. |
| A headless Spark cannot be run from a screen (E review, major and missing step) | The host-side actions of H1a are subcommands in E7a's pattern. Those on the list in DESIGN.md 6.6 are admitted by E4b's check. |
| Revoking one peer raised one counter for the whole brain (E review, blocker, part 3) | H does not use that counter and reads no grant. H1 removes the epoch check from the grant verifier. Access ends when E removes the peer record; stored archives stay until the Spark's owner deletes them. |
| The encrypted backup should say whether it includes the identity file (E, risks and needs) | DESIGN.md 6.12 says it: the device signing key, the Iroh seed and the peer store are never in the archive; the brain key and the publisher key always are. |

## Decisions for the owner

Each question is mapped to a decision in DESIGN.md section 10 (1 to 12). Approving the design accepts the recommendations.

| # | Question | Options | Recommendation | Decision in DESIGN.md section 10 |
| :-- | :--- | :--- | :--- | :--- |
| H-1 | How much may a device store on the Spark by default? | (a) 10 GiB for each paired device, changed per device by the Spark's owner. (b) Another figure. (c) Nothing until the Spark's owner sets a limit for that device. | (a). It is the value already in the options (fact 14). | 3 (peers: what a person's machine holds on a shared box) |
| H-2 | How does a new machine get the old machine's archives? | (a) The Spark's owner gives it a read permission with one command. (b) The new machine proves it knows the passphrase; no command, more protocol, later. (c) The Spark's owner rebuilds the file by hand and carries it over; no code beyond the runbook. | (a) now; (b) only if restores without the Spark's owner become common. (c) is the repair route and is in the runbook. | Not listed in section 10; nearest is 3. It goes ahead as recommended unless the owner objects. |
| H-3 | When a backup is sent to the Spark, are provider keys and tokens inside it, behind the passphrase? | (a) No by default, with a switch in the backup row. (b) Always. (c) Never. | (a), as DESIGN.md recommends. A local backup file includes them in every case. | 11 (secrets in a backup that leaves the machine) |
| H-5 | The brain manifest routes, the client's manifest methods and the shard sealer have no caller. Delete them or leave them? | (a) Leave them; H1 gives the routes no scope and takes out their grant reading, so no caller reaches them and a request would only be refused. (b) Delete the two routes and the client's two manifest methods; keep the SDK type. (c) Delete all of it. | (a). The manifest type sits in a published SDK package. Under DESIGN.md 6.13 a published type is kept, and may be marked obsolete, until someone answers for the cloud repository. (b) touches no published type and may be chosen under decision 5. (c) waits for the cloud owner and blocks no milestone. | 5 (licence to delete) and 10 (who answers for the cloud repository) |

Settled by DESIGN.md and removed from this table:

- What travels in an archive and what a restore does to the target machine's keys (the larger part of the old H-3): DESIGN.md 6.12. Only the question of vault secrets is left, as H-3 above.
- How many archives are kept (old H-4): two, under decision 12. A daily backup stays optional as step H6 and is not an owner question.
- Whether a Spark can be an "own device": no. Pairing a Spark always creates a shared box (DESIGN.md 6.2).
- Which step opens the shard routes: H1, not E5 (DESIGN.md 6.9).

## Calls the designer made

Calls changed by the review or by the reconciliation pass are marked.

- Pieces go through the existing shard routes and store. The archive record is new and small. The brain manifest is not used.
- No second layer of encryption. The shard sealer is not used, because its key is bound to the machine.
- The data owner is the device id in the host's peer record. The caller never names an owner. No grant is read. *(kept; DESIGN.md 6.9 now makes H1 the step that rewires the routes; the second pass adds the removal of the grant reading from the manifest handlers, of the two shard grant scope names and of the epoch check)*
- Storage has no LAN path before pairing. It waits for the tunnel.
- A new machine reads the old machine's archives through a read permission given by the host's owner. It is not a move of files, and not something a paired device can claim by itself. *(changed by the review)*
- Revoking a peer does not delete its archives. Each backup folder carries a note of whose it is. *(note added by the review)*
- Fixed 4 MiB pieces, not content-defined chunks. Every archive is a full copy. *(size changed by the review)*
- The client keeps the newest two archives; no setting. The host enforces only the limit and the disk floor. *(changed by the review; confirmed by decision 12)*
- The last complete archive is never removed to make room.
- The host assigns the archive id and the time, so a client cannot backdate or overwrite a record. The record holds no free text.
- Over the limit keeps today's answer from the shard route, with the numbers added. The disk floor gets its own answer.
- Unrecorded pieces are cleaned up by the device's last write, not by their age. *(changed by the review)*
- H fetches and checks. Restore stays A12's, as an offline command; H builds no restore screen. The fetched file is written outside the home. *(location added by the review; the command in the second pass)*
- The device identity and the peer directory are never part of what comes back. The brain key and the publisher key are. *(now DESIGN.md 6.12)*
- Four actions of this workstream are on the person-only list of DESIGN.md 6.6: choosing the target, deleting an archive held on the Spark, exporting an archive that includes vault secrets, and starting a restore, which is A12's command. H applies the third to the secrets switch and to a send while it is on. H reads two of the Spark owner's commands as on the list as well: the read permission, as a change to what a paired device may reach, and the delete. Everything else in H is an ordinary action. *(added by the review; the check changed to E4b's in the reconciliation pass; narrowed to the final list in the second pass)*
- A daily run never includes vault secrets, because nobody is present to pass the check. *(added in the second pass)*
- The name of the disk floor setting is fixed in H1a, so that F16 can write it in M2. *(added in the second pass)*
- The published store interface is not changed; the new one stays inside the host. *(changed by the review)*
- The port is in the storage SDK, the client in the mesh package, the row in Settings.
- Any kernel can be a host by code. Only the Spark is given commands and a proof.
- The cluster is one target: the kernel on the head box. *(changed in the reconciliation pass)*

## Risks

- **Last in line.** H needs most of E and all of A12. Any slip there lands here, and DESIGN.md section 9 lists H among the cuts.
- **Restore joins three steps that are built apart.** A12 (format and restore), E2 (the key store that receives the brain key) and H (pair, then fetch) now follow one rule, DESIGN.md 6.12. No step before H4 runs all three together. If the restored install does not come up under the old brain id, H4's bold line does not hold and the feature cannot be shown.
- **The restore over a home that holds data.** Settled by DESIGN.md 6.12: the machine keeps its device key, Iroh seed, peer store and root key, and only the brain's data is replaced. H's flow, with one pairing, rests on that. A12's own proof that the peer store is kept can run only once E2a exists (M3), and E2's key-store seam has to hold for this case as well as for the empty home. H4 is the first test that runs pairing, fetch and this restore together. After such a restore the machine keeps device Y's pairing while its brain id and its publisher key become X's. What a peer's stored device card then says about the publisher key is for E and G to state; H's routes key by device id only.
- **Two machines with one brain.** Not supported (DESIGN.md 6.12). The restored data carries the old brain id. If machine 1 keeps running after machine 2 was restored from it, two installs share a brain id and drift apart; nothing merges them. On the Spark they do not damage each other's archives, because folders are keyed by device id. A12's restore command, the Settings backup row and H's runbook say that a restore is a move. Nothing in H detects the case.
- **Passphrase.** Lost, and the backup is lost. Weak, and anyone with a shell on the Spark can guess at it without limit. A guess yields the chats, the files, the brain key and the publisher key, and every provider key as well if the secrets switch was on. H cannot fix this from outside the archive; the defences are A12's key-derivation cost and least passphrase length.
- **Size is unknown.** Nobody has measured an archive. Stored files include generated media. Two kept plus one on the way needs about three times the archive size within the limit.
- **One copy is not safety.** The cluster is one target. An archive set on the Spark's disk is lost with that disk. A damaged piece is found only when it is fetched. Keeping two archives lowers the risk; nothing in H repairs a damaged piece, and nothing copies archives to a second place.
- **Shared disk.** Backups, model files and the Spark's own database share a disk. The floor stops backups from filling it; it does not stop a model download. The default floor is a guess until the model sizes are known.
- **A ruling against the code: what keeps the shard routes closed to a caller outside the tunnel.** DESIGN.md 6.9 says the shard and manifest routes stay closed until H1. Default deny covers requests that arrive by tunnel. In code the route group is mapped as anonymous (`os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs:55`) and the first refusal is the client-certificate check (`os/IntoChat.OS/Custody/Host/Mesh/MeshEndpointFilters.cs:38-39`), which belongs to the port 7443 tier that E5 deletes. If E5 removes that check from these handlers and puts nothing in its place, a direct request on the kernel's port is judged only by the signed-grant check (`os/IntoChat.OS/Custody/Host/Mesh/MeshEndpointFilters.cs:41-43`), and the Spark listens on every interface until F15a. H1 closes this (its test calls the routes directly), but H1 is in M4 and H may be cut. E5 has to leave a refusal for callers outside the tunnel; it is listed under Needs.
- **A ruling against the code: "in person".** The check that Settings relies on today can accept a loopback process as the person (fact 29; `os/IntoChat.OS/Custody/Identity/Edge/EdgeProofs.cs:57-72`). H's handlers are safe only with E4b's check. H3 must not be merged against today's check. H uses two of the three mechanisms of S9: E4b's check in the handler and C-S1's mark. It does not use the existing person-only attribute (`sdk/IntoChat/Contracts/AccessAttributes.cs:17`), which E4b changes separately, and the owner-surface mark on Settings (`software/intochat/settings/Internal/SettingsScreen.cs:164`) is neither.
- **A ruling against the code: the grant clean-up in H1.** The rulings have H1 remove the two shard grant scope names and the revocation epoch check. In code the scope names sit in `sdk/IntoChat.Sdk.Identity/Mesh/CapabilityGrantVerifier.cs:12-13`, an SDK project that the private cloud repository may reference. DESIGN.md 6.13 keeps types only in the two cloud SDK projects, so the names are removed; nobody has confirmed that with the cloud repository. The epoch is wider than the shard check at `:169-172`. It is a field of the cloud SDK's wire types (`sdk/IntoChat.Sdk.Cloud/Mesh/IMesh.cs:28, 35, 57, 73`). The mesh neuron raises it on a revoke and checks it on delta envelopes (`software/intochat/mesh/Runtime/Mesh/Neurons/MeshNeuron.cs:70-82, 93, 158`). The trust store serves it (`software/intochat/mesh/Runtime/Mesh/Domain/DynamicMeshTrustStore.cs:214-220`). H1 removes the check in the verifier and what only that check reads. The wire fields stay (6.13); the neuron and the trust store are workstream E's. The manifest handlers also take the owner's key from the grant when they verify a manifest (`os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs:124, 127, 144`). With the grant reading gone they can only refuse, which is what option (a) of H-5 now means.
- **How this file reads three entries of DESIGN.md 6.6.** "Exporting an archive that includes vault secrets" is applied to the secrets switch and to a send while it is on, and it keeps vault secrets out of every daily run. "Changing a peer's scopes" is applied to the read permission on the Spark. "Deleting a backup held on another machine" is applied also to the Spark owner's delete. If the owner reads 6.6 more narrowly, those checks go and nothing else in H changes.
- **Store cost.** Used bytes are found by listing the folder on each write, and one lock covers all owners (fact 10). The cost with a few people and a few thousand pieces was not measured. H5 records the time. A running total per owner is the fix if needed.
- **Request limit.** E4 counts every tunnel request per device per minute, with the limit taken from the scope, and `storage.backup` gets a high limit (S6). The count still caps the upload rate (see "Resumable upload"). No figure is stated yet; one set too low would stretch a large backup to hours.
- **Slow links.** Ten minutes per 4 MiB piece is a floor of about 56 kbit/s. Below that no piece ever completes. Resume covers breaks, not speed. A large upload also competes with the person's own chat traffic to the same Spark; nothing throttles it.
- **A stale archive.** A faulty host could return an older archive. The person sees its date and nothing else warns them. The host is the team's own box; this is accepted.
- **Published SDK.** `sdk/IntoChat.Sdk.Storage` is a package the private cloud repository may use. All changes there are additions, and no type is deleted (DESIGN.md 6.13). Deleting the manifest type waits for the cloud owner and blocks no milestone.
- **The restore needs a person at the Spark.** Once, for the pairing code and the read permission, if both are done in one sitting; once more on the empty-home fallback. If nobody with a shell is at hand, nobody restores.
- **The publisher key sits on a shared box.** It travels in every archive (DESIGN.md 6.12), so a restored install signs knowledge bundles as the same publisher. The other side of that: a guessed passphrase lets someone else sign as that person. How a publisher key is withdrawn is workstream G's to state.
- **Milestone.** Every step is in M4, as DESIGN.md section 8 says. Every dependency is in M1 to M3, except E11, which is in M4 and shares its session with H5. One seam runs the other way: F16 (M2) carries two settings that H1a (M4) defines. H1a fixes the floor's name in this file so that F16 does not wait; until H1a lands nothing reads that entry.
- **Review depth.** One pass, against designs that are themselves not built.

## Needs from other workstreams

| From | What | Why |
| :--- | :--- | :--- |
| A6 | A durable state store on desktops | Without it there is nothing lasting to back up and nothing for a restore to write into. H's tests run on it. |
| A7 | One home, on desktops and on the Spark | The shard folder follows the home (fact 16). |
| A10, A16a | The native mesh library inside the linux-arm64 kernel tarball, and the first pre-release that the Spark installs from | Without them the Spark's kernel has no tunnel. H5 runs on the Spark itself. |
| A12 | Under DESIGN.md 6.12. (1) The format fixed in M2: a streamed, passphrase-keyed archive file on disk, with a header H2 can recognise that carries no names, a stated key-derivation cost and a least passphrase length. (2) A reader, a verifier and a restore that other packages can call, in `sdk/IntoChat.Sdk.Storage`. (3) The brain key and the publisher key in every archive; the device signing key, the Iroh seed and the peer store never, by name in the include list. (4) A writer option that leaves vault secrets out, which H uses by default for an archive it sends (owner decision 11). (5) A restore that is an offline command, run with the kernel stopped, with two cases: into an empty home, where the machine becomes a new device and pairs again; and over a home that holds data, after a person-only confirmation, where the machine keeps its device key, Iroh seed, peer store and root key and only the brain's data is replaced. It never touches the machine's root key. (6) The sentence that a restore is a move, not a copy, printed by the command before it starts, and that sentence with the command to run for the Settings backup row; H's row repeats both for a fetched file. H asks for nothing for H6: it is built only if the fixed format allows a derived key to be reused. | H moves A12's file and shows A12's restore command. H's flow uses the second case of item 5, so a restore takes one pairing. |
| A15 | One line in the vision and v2 documents: a Spark can hold an encrypted backup for a paired device; it does not hold a brain, sync devices or spread copies | So the documents say what exists. H sends this correction to A15 and edits neither document. |
| E2 | A stable device id and a display name per install, in M1. The key store, which holds the brain key and the publisher key as records of their own, and the seam through which A12's restore writes those two records from an archive, proven for a restore into an empty home and for a restore over a home that holds data. | Names the owner folder and the rows in the list. Finding 2. |
| E2a | The file-backed peer directory, loaded at kernel start | The Spark restarts on every update. A restore over a home that holds data keeps this store, which is why H's flow takes one pairing. |
| E3a | The two-kernel harness, with an option to run on the durable store | H1, H1a, H2 and H4 tests. |
| E4 | The tunnel; the peer feature (device id, scopes, limits); the scope metadata for routes; default deny; the client seam that returns an HTTP handler for a device id, on which H2 sets its own time limit; the count of requests per device per minute on every tunnel request, with the limit taken from the scope | Every H route and the H client rest on these. Fact 25. |
| E4b | The person-only check; a test helper for a caller with and without the presence token; the way a subcommand reads the presence file, and the name of the setting that makes a kernel with no screen write that file; the same check as a library call usable with the kernel stopped | H1a's delete and read-permission routes; H3's handlers for the target, the delete, the secrets switch and a send while it is on; A12's restore command in H4's test. |
| E5 | The port 7443 tier and the certificate client deleted. The shard and manifest routes left mapped, with no scope, and still refused to a caller that does not come through the tunnel. E5 leaves the grant reading, the two shard grant scope names and the epoch check for H1 to remove, or for E8 if H is cut. | H1 starts from that state. See the first "ruling against the code" under Risks. |
| E6 | Path status per peer (direct or relayed), and the relay part of that step (E6a, where workstream E keeps it as its own step) | Shown in the row; gates the daily backup; H5's run from outside the LAN. |
| E7, E7a | Pairing, which for a Spark always creates a shared box; pairing on a box with no screen; the subcommand pattern and the local admin routes. E7 binds the Mesh Devices screen and removes the dead "Share Backup Storage" switch (fact 20) when it does. | The host-side commands and every restore. Finding 22. |
| E8 | `storage.backup` in the scope list with its registration seam; a byte quota per peer with its default; a high request limit for `storage.backup`, which E4's count takes from the scope; the storage switch on the devices screen showing bytes used; revocation that leaves stored archives alone. If H is cut, E8 makes the grant clean-up of H1's item 2 and the routes stay closed. | Limit and access. |
| E11 | Share the two-machine session | H5 uses the same people and machines. |
| B1, B11 | Fixtures, the copy check | The row in the picture loop; honest text. H does not use B13 (DESIGN.md 6.9). |
| C-S1, C-A3c, C-A0a | The Storage pane, which C owns, and its pane structure, through which H adds its backup row (DESIGN.md 6.9); a review of that row by C's lane; the person-only mark and the screen tool's refusal; the pattern for an action that carries a secret without storing it; the integration host and the kinds of caller it offers, for the refusal scenario | H adds its row; C owns the pane (DESIGN.md 6.9, 6.6). H asks C for no wording: the pane's storage status text is A's, through A6a. |
| D | Nothing. H adds rows to the Settings screen and no screen of its own, so it declares no readiness stage (DESIGN.md 6.8). | The row itself shows an empty line when no paired device offers storage (H3). |
| F16, F18, F18a | F18's unit sets the one home, starts the bare kernel, and sets the setting, named by E4b, that makes the kernel write a presence file readable only by the service user. F16's example site file carries the disk floor and the store folder settings that H1a defines. The runbook says that the Spark owner's commands run as that service user. | The store path and a sane floor beside the model files. F plans nothing else for storage (S12). |
| G1 | Deletion of the mesh skill routes (`software/intochat/marketplace/Runtime/Workspace/Marketplace/MeshSkillEndpoints.cs`), the only other code written against the shard store | Finding 11. H needs nothing else from G; the shelf uses the content store (S11). |

## Changes in the reconciliation pass

Made on 2027-01-02 against the rulings R1 to R16, the rewritten DESIGN.md, the consistency report and the builder check. Step numbers are unchanged. No step was added or dropped.

| Change | Behind it |
| :--- | :--- |
| Header: the two commits are named once; milestone line names E4b. | R12; consistency 7.15 |
| Goal: "the Sparks" became the Spark cluster; three terms added (the Spark is one kernel, a shared box, who its owner is). | R7, R2, R1; builder check 3 and 5 |
| Every bare file name in the facts, Reuse and Files lists became a repository-relative path. Sibling files are links. | R12; consistency 5.5 |
| Fact 3 now notes the anonymous route group. Fact 29 now says that today's "present" check can accept a loopback process. | R1; builder check 1 |
| The table of other workstreams' statements was rewritten from the rulings and renumbered S1 to S14, so that its ids no longer look like workstream D's steps. S13 (tunnel seam) and S14 (three kinds of peer) are new. | R1 to R9 |
| Choice 1 and H1: E5 no longer opens the shard and manifest routes. H1 starts from closed routes, declares `storage.backup` on the three shard routes, takes owner and limit from the peer record, and gives the manifest routes no scope. The line about changing E8's test is gone. H1's test has a reverse-direction line and a grant-header line. | R3; DESIGN.md 6.4, 6.9; consistency 1.4, 3.8 |
| Choice 2: the scope sits on the device's record on the Spark only; the Spark holds nothing on the desktop. | R2; builder check 3 |
| Choice 3, H1a, "What the user sees": the Spark owner's commands are admitted by E4b's check (presence file), not by address or OS user alone. H1a depends on E4b and its last proof line names the presence token. | R1 |
| Choice 4, "What a person needs to restore", the "what comes back" table: rewritten from DESIGN.md 6.12. The two-flow table tied to the old H-3 is gone; one flow remains, with the replace entry of A12's restore. | R6; consistency 3.7, 4.1, 2.14; builder check 2 |
| A switch for vault secrets in a sent archive: in the row (H3), passed to A12's writer (H2), proved in H2 and H5. | R6; DESIGN.md decision 11 |
| H2: the client is built on the HTTP handler from E4's seam and sees no address; the file made for sending is separate from a local export. | R9 (tunnel client seam); R6 |
| H3, H4, H6: handlers call E4b's check; H3's refusal scenario adds a loopback caller without the token; H3, H4 and H6 depend on E4b. | R1; builder check 1 |
| H4: hands over to A12's restore, which only a person starts; one restore proof with a line for each outcome of the replace entry; depends on E2 and E4b; the dependency on owner decision H-3 is gone. | R6, R1, R5 |
| H5: "one Spark" is the Spark; the second run uses the secrets switch; depends on A10 and A16a through F18; E6a is named as the relay part of E6. | R7, R6, R16 |
| H6 and "Scheduling": no format change is asked of A12; built only if the fixed format allows key reuse. | R6 |
| Limit: a device paired to the Spark holds `storage.backup` on it; the default limit is the only open part (H-1). | R2 |
| Retention: two archives is now the design's figure, not a departure from it. | R14; DESIGN.md decision 12; consistency 7.14 |
| Not in scope, Calls, Risks: "two Sparks" and "both Sparks" removed; the cluster is one target. | R7; builder check 5 |
| Steps: the count by size is stated once, at the top; the order table gained a milestone column; the total is in agent-weeks and is said not to be a date. | R12, R16 |
| Review status: the last column of findings 1, 2, 4, 7, 8, 11, 13, 14, 22, 23, 24, 25 and 26, and five rows of the second table, now say where the fix is. | Consistency 4.1, 4.2, 1.10, 1.11, 3.9 |
| Decisions for the owner: H-1 narrowed to the default limit (decision 3); H-2 kept (nearest 3); H-3 narrowed to vault secrets (decision 11); H-4 removed (decision 12); H-5 mapped to decisions 5 and 10. A list of what was settled follows the table. | R2, R6, R13, R14; builder check 2, 6, 7 |
| Risks: "the window between E5 and H1" and "knowledge bundles signed with the device key" removed; added the replace entry, the publisher key on a shared box, the milestone line, and two conflicts between a ruling and the code, with path and line. | R3, R5, R6, R1, R16; consistency 1.1 |
| Needs: every row names the step the rulings define (A10, A16a, E4b, E5, E7, G1 added; the row for workstream D now says nothing is needed; B13 is not used; corrections go to A15). | R5, R7, R8, R9; consistency 1.10, 1.14, 3.9 |
| Wording: "a backup works on the LAN", "always works as a repair path", "likely fine" and "at best" were restated. | R12 |

**Second pass.** Made on 2027-01-02 against the rulings R17 to R48, DESIGN.md as updated (6.2, 6.3, 6.5, 6.6, 6.12, 8, 9, 10 and 15) and the recheck report. Step numbers are unchanged. No step was added or dropped, and every step stays in M4.

- Restore is A12's offline command, run with the kernel stopped, and there is no restore screen: S8, "What a person needs to restore", "What the user sees", H3, H4, Calls, Risks and Needs (A12). R17; recheck 1.2, 7.2.
- A restore over a home that holds data keeps the device key, Iroh seed, peer store and root key. The flow takes one pairing; H4 has one proof line for it and one for the empty-home fallback; the open point about the replace entry is gone from Risks, Needs and the review table. R17; recheck 3.14, 7.2.
- H4's restore proof runs the command with the kernel stopped, as the operating-system user that owns the home, through E4b's library check. H4 depends on E2a. R17; recheck 7.1.
- The person-only list is narrowed to DESIGN.md 6.6: the target chooser, the delete action, the secrets switch and a send while it is on. "Back up now" with the switch off, the list, the fetch, the check and the daily switch are ordinary actions. On the Spark the delete and the read permission are person-only and the list command is ordinary. H6 no longer depends on E4b. S15 is new; S9 names the three mechanisms. R18; recheck 1.4, 7.1.
- A daily run never includes vault secrets: Scheduling, H2, H6. R18.
- "One key file" became the key store with separate records: S2, the restore section, H4, Risks, Needs (E2). R19.
- H1 has a new item 2, the grant clean-up: the grant reading leaves the manifest handlers as well as the shard handlers, and the two shard grant scope names and the revocation epoch check are removed. H1 gains a search line, a file, a reuse line and a dependency on G1. H2 removes the grant parameter from the manifest methods of the client as well. If H is cut, E8 makes the removal: S1, Choice 1, H-5, Needs (E5, E8). A conflict with the code is noted under Risks. R28; recheck 3.6.
- The request count: every tunnel request is counted per device per minute, with the limit taken from the scope, and `storage.backup` has a high request limit and a byte quota: S6, "Resumable upload", Risks, Needs (E4, E8). R29; recheck 3.7.
- The tunnel seam is keyed by device id, not "peer id": S13, H2, Needs (E4). R30; recheck 3.8, 7.3.
- The Storage pane: H3's item 6 no longer asks C to reword the panel. C owns the pane, A makes its own edits through A6a, H adds its backup row and C's lane reviews it: S16, fact 22, H3, "Where the code goes", Needs (C). R31; recheck 3.10.
- The presence file on the Spark: F18's unit sets the setting that E4b names, and the Spark owner's commands run as the service user: the Goal's third term, S5, H1a, Needs (E4b, F). R33.
- H3's refusal scenario refers to the kinds of caller C-A0a offers, without a number. R34; recheck 3.15.
- F16 carries the disk floor and the store folder settings that H1a defines. H1a names both keys and has a proof line for them: S12, H1a, Risks (milestone), Needs (F). R40; recheck 3.21.
- Milestones: checked against R16 as amended; nothing in H moves. The count by size is restated at the top of Steps with the step ids. R16, R12.
- Wording: "the assessment" is said to be kept outside the repository; "really used", "a real Spark", "the real one" and "the real proof" were restated; the size in agent-weeks is called a size for planning, not a promise. R46, R12; recheck 5.3, 5.7.
