# Devices

> Part of the [app product briefs](00-index.md). Shared work is owned by the [production readiness design](../production-readiness-and-sharing/DESIGN.md); step ids such as `B4` or `C-A1` refer to its workstream files.
> Read from code on 2027-01-02. Nothing was built or run.

| | |
| :--- | :--- |
| **State in the first honest build (M1)** | Deleted |
| **State when the core jobs are real (M2)** | Deleted |
| **Size of this app's own work** | S |

## Verdict

Nobody should use this screen today. Every action on it is staged: pairing adds a made-up row with a fixed code, the benchmark prints a stored 142.5, four switches change only the screen, and revoke never touches the real trust list (software/intochat/mesh/Internal/MeshDevicesScreen.cs:30, 35, 300-316, 320-351, 354-375). The real trust list behind it is empty in production, because only a spec ever registers a device (software/intochat/mesh/Specs/MeshSteps.cs:57). One spec and three end-to-end tests pass by finding the fake text. Delete the screen now and bring it back as 'Devices' only when real pairing (plan step E7) exists.

## What it is for

One place to pair your own computers and the shared cluster with this install, see whether each one can be reached, and choose what each may use.

**Closest known product:** The machine list in Tailscale, or the device list in Apple ID settings. The difference here: the Assistant can read the same list and say which device is unreachable, but only the person can pair, share or remove.

**The jobs it must do for real:**

1. See every paired device, what kind it is (yours, a shared box, another person) and whether it can be reached now.
2. Pair a new device with a one-time code. Person only.
3. Choose what a device may use, or remove it. Person only.

**Why these states:** M1 and M2: the screen is deleted and the package stays loaded as a service, because Spaces and Calls take its group encryption (software/intochat/spaces/Internal/Space.cs:46; software/intochat/calls/Internal/CallsTransports.cs:22). Nothing true can be shown before real pairing exists, and that is plan step E7 in M3. The existing plan says Hidden (D2; DESIGN.md:141). Deleting goes one step further for three reasons: D1a makes a Hidden screen unreachable, so the tests that drive it must be deleted anyway; after that the 398 lines have no caller; and E7 rewrites the screen with a new state key and keeps only a QR helper that also exists in the SDK. If the owner keeps D2 as written the state is Hidden and every other item in this brief still applies. Later: Ready at M3, built inside E7 and E8.

## What is real and what is fake today

**Real**

- The trust grain keeps paired devices and a revocation counter. Writes need the owner present, the kernel or the mesh module (software/intochat/mesh/Runtime/Mesh/Neurons/MeshNeuron.cs:44-83, 217-225).
- Its writes emit mesh.peer-registered and mesh.peer-revoked (MeshNeuron.cs:58, 71; sdk/IntoChat.Sdk.Cloud/Mesh/IMesh.cs:49-57).
- Specs cover register, revoke, a stale counter, and keeping 16 of 24 records (Specs/PeerTrustAndRevocation.feature:4-15; Specs/BoundedDeltaReplication.feature:5-7).
- Spaces and Calls take the group encryption service from this package as an optional part (spaces/Internal/Space.cs:46; calls/Internal/CallsTransports.cs:22, 133).
- The native link is tested between two nodes on one machine only (Specs/IrohNatTraversalAndRelayFallbackSteps.cs:39-40).
- On the screen only host name, OS text, core count and free disk are real. They describe the machine the kernel runs on (MeshDevicesScreen.cs:94-119).
- The package is on by default on a device, so the window sits in the dock today (sdk/IntoChat/Software/SoftwareConfiguration.cs:18-22; MeshDevicesScreen.cs:88, Dock = 15).

**Fake or untrue**

- Pairing invents a device: id 'dev-N', text 'Iroh QUIC · OpenMLS Leaf · 512 GB CAS', status 'Online · Paired' (MeshDevicesScreen.cs:300-306). RegisterPeer is called only in Specs/MeshSteps.cs:57.
- The pairing link carries a fixed key 'spki=sha256-e2ee-v16' and port 7443 (MeshDevicesScreen.cs:250). The QR is a real picture of that link. No reader of the link was found.
- Fixed codes: '7F3A · 9C12' (MeshDevicesScreen.cs:30, 261, 305) and friend code 'IC-24H-7F3A9C' (:46).
- The benchmark prints the stored default 142.5 tok/s and records it as a measurement (MeshDevicesScreen.cs:35, 371-375). Nothing is measured.
- Four switches only flip screen state (MeshDevicesScreen.cs:354-368). The three summary cards show labels such as 'CAS Ready', not facts (:143-150).
- Revoke edits the screen's own list and swallows the encryption error; IMesh.RevokePeer is never called (MeshDevicesScreen.cs:320-351).
- The link object is never created in production: IrohNodeHost is not registered, so MeshSoftware.cs:111 gets null (grep of software, sdk, os).
- Device sync has no producer: EnqueueDeltaAsync has no caller (Contracts/IMeshSync.cs:30; grep). Its mailbox is a local file on the same machine (Runtime/Mesh/Mls/ZeroKnowledgeMailboxClient.cs:121-138).
- Model sharing never offers a file in production: AdvertiseVerifiedBlob is called only in tests/IntoChat.Tests.Unit/Mesh/Stage11MultiDeviceSyncAndE2eeSpacesFacts.cs:39.
- The Settings invite is a signed link with random bytes as a key (Runtime/Mesh/KernelMeshSettingsPort.cs:66). Nothing reads it: DecodeAndVerify has no caller (SovereignPeerInviteUri.cs:74, 124).
- Tests assert the fake: Specs/MeshSteps.cs:164-168; KernelFullSystemDurabilityFacts.cs:81-83, 112-115; Stage12E2eeCallsMeshUxAndCapstoneE2EFacts.cs:51-59, 83-91.
- A settings section 'Mesh Devices & mTLS' is registered (MeshDevicesScreen.cs:386-398), but no Settings pane draws the Connections section it asks for. Dead either way.

## Design frame against the real screen

- How read. Design: design/IntoChat.figcraft is a zip; its document.json was read in memory, page node 4902. Numbers below are node ids. Code: Render in MeshDevicesScreen.cs. No live tool was used.
- The page name promises 4 states for My Devices. The page holds one window frame (12379) and one overlay (12386). No empty, loading or error frame.
- Frame title is 'My Devices & Trusted Mesh' (12381). Code window title is 'Mesh Devices' (:88, :278) and the heading is 'My Devices & Friends Mesh' (:231).
- Frame subtitle is plain: backup storage, GPU speed, trusted friends (12394). Code subtitle is protocol names: 'Iroh QUIC P2P mesh, OpenMLS E2EE sync...' (:231).
- Frame has one button '+ Pair Device' (12395). Code adds 'Benchmark GPU', a badge, three cards and a panel of four switches (:143-150, :195-225, :232-234).
- Frame rows carry one status pill (12402). Code rows carry three badges and a Revoke button (:156-170).
- Frame shows 3 devices and 2 friends, all invented: 'RTX 4090 · 68.4 tok/s', 'Home Backup Vault (NAS)', Ingrid, Marcus (12399-12424). Code shows one device and no friends.
- Frame overlay is 420x340 with one sentence, a QR box and 'Done' (12386-12392). Code modal is 520 wide with 4 technical rows, a name field and two buttons (:248-276).
- Frame 33796 '12e · People & Mesh v1.7' is two cards holding a text dump that repeats 'SAS Verified · 7F3A · 9C12' (33802, 33803). It is not a layout.
- The frame draws a Windows title bar (12380-12384). DESIGN.md:246 keeps the native titlebar as the only titlebar on macOS.
- No frame exists for the target Devices screen. It has to be drawn before E7 builds it.

## Target screen at M2

```text
No screen at M1 or M2. Below: the Devices window that step E7 builds (M3).
+----------------------------------------------------------------------+
| Devices                                [ Refresh ] [ Pair a device ] |
| Computers that can reach this one.                                   |
|----------------------------------------------------------------------|
| THIS DEVICE                                                          |
|  Studio Mac                                                  (ok) On |
| YOUR DEVICES                                                         |
|  Work laptop      Direct · seen 2 min ago             (ok) Connected |
|  Old iMac         Last seen 3 days ago             (x) Not reachable |
| SHARED BOXES                                                         |
|  Office cluster   Through relay · seen just now       (ok) Connected |
| OTHER PEOPLE      (group not drawn while it has no rows)             |
+----------------------------------------------------------------------+
Click a row -> drawer on the right:
  Work laptop | Your device | Paired 3 Jan | Direct | Seen 2 min ago
  Shares  [x] Use this computer's models   [ ] Keep backups here
  [ Remove device ] -> asks once: "Remove Work laptop?"
Pair a device -> dialog with two modes:
  Show my code:  XXXX-XXXX-XXXX  [ Copy ]   Expires in 10 min
  Enter a code:  [______________________]   [ Pair ]
Empty:  "No other devices yet."  [ Pair a device ]
Off:    banner "Device sharing is off."  [ Turn on ]
Person only: Pair, Turn on, every share switch, Remove device.
```

- Parts, all existing in sdk/IntoChat.Sdk.UI/Controls: HeaderBar (title, subtitle, two actions), SettingSection per group, ListItem per device, Drawer for detail, ModalOverlay for pairing, ContentDialog for Remove.
- Page frame comes from step B4: a root Column with a MaxWidth cap and host padding from the density token. No Panel box around a group.
- One primary button, 'Pair a device'. 'Refresh' is secondary. Nothing else in the header.
- A row is a ListItem: Title is the device name, Subtitle is path and last seen, TrailingBadge is one state word with an icon (design/DESIGN.md:17).
- State words: Connected, Not reachable, On, Off. One per row. No protocol names, addresses, ports or key text anywhere on the screen (word list of step B11).
- 'This device' shows the display name from step E2, not Environment.MachineName. Machine labels follow step B7.
- Three groups, from DESIGN.md 6.2: your devices, shared boxes, other people. A group with no rows is not drawn. The cluster is a row under shared boxes (DESIGN.md:141).
- Drawer: PropertyGrid (kind, paired on, path, last seen), one SettingRow with a Toggle per share (E8), then 'Remove device'. Shares and Remove carry the person-only key prefix from C-S1.
- Pair dialog: 'Show my code' is a copyable PropertyGridRow plus an expiry line. 'Enter a code' is a TextBox plus 'Pair'. Draft text uses ShowEphemeral (sdk/IntoChat.Sdk.UI/Screens/Screen.cs:59-80).
- Empty: EmptyState 'No other devices yet' with one button. Load error: a Banner that says what failed, that nothing changed, and offers 'Try again' (design/DESIGN.md:56-59).
- Data: read IMesh.Status() when a window attaches (Screen.cs:211-220) and on Refresh. A change made on another machine shows after Refresh. E7 asks for nothing more.
- Spacing comes from the exported tokens the screen already uses (Space.Xs, Space.Sm, Space.Md). No raw pixel numbers in the screen file.

## Changes a person will notice

- One name. Today there are three: window 'Mesh Devices' (MeshDevicesScreen.cs:88), heading 'My Devices & Friends Mesh' (:231) and package 'Direct Peer Transport' (MeshSoftware.cs:41).
- One primary action. Today the header holds two buttons and a badge (MeshDevicesScreen.cs:232-234).
- One state word per device. Today each row shows three green badges (MeshDevicesScreen.cs:156-161).
- No summary cards and no global sharing switches (MeshDevicesScreen.cs:143-150, 195-225). A share is set per device and appears only when something enforces it (E8).
- Pair with a code you copy and paste. No QR until a phone client can scan one; E lists phone scanning as not in scope. This also keeps QRCoder and MarkdrawCard out of the screen.
- The pair dialog has two clear modes. Today it is one modal with four technical rows and a nickname field (MeshDevicesScreen.cs:256-264).
- Remove asks once and says what happens: the device can no longer reach this computer. Today Revoke acts at once on a made-up row (MeshDevicesScreen.cs:320-351).
- Say when sharing between devices is off, with one button to turn it on. Today nothing tells the person the link never starts (MeshSoftware.cs:111).
- Use the right window role. Today the screen declares Inspector and draws a dashboard with a split pane (MeshDevicesScreen.cs:88, 243-246).
- Keyboard: Tab goes header, rows, drawer. Enter opens the selected row. Esc closes the drawer or dialog. To be proven in the E7 spec; key handling in ListItem was not checked here.
- Errors follow the three-part rule: what happened, what did not change, one action (design/DESIGN.md:56-59).

**Wording**

- 'Mesh Devices' (window title, MeshDevicesScreen.cs:88, 278) -> 'Devices'
- 'My Devices & Friends Mesh' (MeshDevicesScreen.cs:231) -> 'Devices'
- 'Iroh QUIC P2P mesh, OpenMLS E2EE sync, SAS verification, and LAN model sharing.' -> 'Computers that can reach this one.'
- '+ Pair Device' -> 'Pair a device'; 'Confirm Pairing' -> 'Pair'; 'Revoke Device' -> 'Remove device'
- '{machine} (This Device)' with 'Online · Local' (MeshDevicesScreen.cs:101) -> group 'This device', row '{display name}', state 'On' or 'Off'
- 'Direct P2P (QUIC)' badge (MeshDevicesScreen.cs:29, 158) -> 'Direct' or 'Through relay' in the row subtitle
- 'SAS Verified · Epoch #N' and 'SAS · 7F3A · 9C12' (MeshDevicesScreen.cs:159, 232) -> removed; E7 has no confirmation number
- 'Benchmark GPU' and 'Mesh Sharing Controls' with its four rows (MeshDevicesScreen.cs:195-225, 233) -> removed; shares return per device in plain words with E8
- 'Personal Mesh Synced' / 'Encrypted N OpenMLS delta(s) in ... (Epoch #N)' (MeshSyncWorker.cs:125-126) -> removed
- Package title 'Direct Peer Transport' (MeshSoftware.cs:41) and manifest title 'Sovereign Mesh Transport' (package.manifest.json:7) -> one internal name, 'Device link'; never shown to people
- Settings '24h Friend Invite Code' / 'Open Mesh Devices' (SettingsWorkspaceAndSystemPanes.cs:177-179) -> removed now; a 'Pair a device' row returns with E7
- Settings 'Generated 24h Friend Invite Code' plus a link (SettingsWorkspaceAndSystemPanes.cs:206-211) -> 'Invites are not available on this install yet.' and no link

## How an agent uses it

**Today**

- No typed tools: no ISoftwareToolContributor and no ISoftwareMcpServer in software/intochat/mesh (grep: not found).
- The in-app Assistant can only call window_open, which accepts any app id and reports success (software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs:391-440).
- An outside agent on the kernel MCP endpoint can use screen_read and screen_act on 'mesh' (os/IntoChat.Kernel/Mcp/Tools/ScreenTools.cs:30-32). E2E tests pair a made-up device this way.
- So an agent can 'pair' and 'revoke' today with no person present, and only made-up rows change (KernelFullSystemDurabilityFacts.cs:81-83; Stage12E2eeCallsMeshUxAndCapstoneE2EFacts.cs:55, 87).
- The generic contract-call tool can read the real trust grain (alias 'mesh', IMesh.cs:59). Its writes refuse anyone but the owner present, the kernel or the mesh module (MeshNeuron.cs:217-225).
- Screen and grain share nothing: the screen keeps its own device array (MeshDevicesScreen.cs:41) and never calls IMesh.Status.
- Not run live in this review: the live screen tools return HTTP 401 for this session. Everything above is read from code.

**Target tools**

- M1 and M2: none. There is no screen and nothing real to read.
- With E7: mesh_list() -> {kind:'mesh.list', on, items:[{id, name, relation, state, lastSeen}]}. Read-only. No approval. Never returns a code, key or address.
- With E7: mesh_read(id) -> one device: name, relation, state, path (direct or relay), pairedAt, lastSeen, shares with limits. Read-only. No approval. Unknown id -> not_found.
- No tool, person only: pair, enter a code, turn device sharing on, change a share, remove a device (DESIGN.md 6.6; E7). A call from an agent is answered person_only.
- Generic screen tools do not reach this app: screen_act keeps Mesh Devices on a fixed never list (C-A3c) and screen_read covers only the allowed list (C-A3b).
- Both tools call IMesh.Status(), the same read the screen uses, from a contributor named 'mesh' so tool names and the /mcp path match.

**Example**

After E7. Person: "Is the office cluster still paired? Chat feels slow."
1. mesh_list() -> Office cluster, shared box, state Not reachable, last seen 14:02.
2. Reply: "The office cluster is paired but has not answered since 14:02. Chats run on this computer until it is back."
Person: "Remove the old iMac."
3. No tool exists for this. Reply: "Only you can remove a device. Open Devices, pick Old iMac and choose Remove device."

## Speed and load

- Gone with the screen: Render reads the disk on every draw (MeshDevicesScreen.cs:105-119, 146).
- Gone with the screen: every keystroke in the nickname field calls Show, which writes storage (MeshDevicesScreen.cs:264, 289-291; sdk/IntoChat.Sdk.UI/Screens/Screen.cs:53-57).
- Gone with the screen: the QR picture is rebuilt and sent in the view on each draw while the modal is open (MeshDevicesScreen.cs:250-255).
- A background sync worker starts in every kernel and has nothing to do (MeshSoftware.cs:117). It goes with the device-sync decision.
- The trust store blocks a thread on a grain call, GetAwaiter().GetResult() (MeshSoftware.cs:81). Step E2a removes that cold read; do not add new callers before then.
- Devices screen: Render never calls native code or the disk. Path and last-seen come from E7's poller and are read on open and on Refresh.
- Devices screen: the draft code uses ShowEphemeral so typing does not write storage. The list is short (a few devices), so no paging.

## Work

**For M1**

1. Delete software/intochat/mesh/Internal/MeshDevicesScreen.cs (398 lines) and Contracts/IMeshDevicesScreen.cs. Remove MeshSoftware.cs:48 (screen type), :120-123 and the usings left unused.
2. Delete the fake-screen scenario: Specs/PeerTrustAndRevocation.feature:17-20, its generated code, and Specs/MeshSteps.cs:26-28 and 133-171. Keep the two trust scenarios.
3. Remove the QRCoder reference (IntoChat.Software.Mesh.csproj:35). The screen was its only user here; the SDK keeps its own QR drawing (sdk/IntoChat.Sdk.Cloud/Mesh/SovereignPeerInviteUri.cs:138-144).
4. Delete two counters only the fake handlers write (sdk/IntoChat/Telemetry/IntoChatTelemetry.cs:122, 130) with the assert at tests/IntoChat.Architecture.Tests.Unit/WaveCMeshAndCryptoRatchetFacts.cs:132.
5. E2E: delete tests/IntoChat.Tests.E2E/Kernel/Stage10IrohQuicAndMlsTransportE2EFacts.cs (its one test only reads this screen). Cut Stage12E2eeCallsMeshUxAndCapstoneE2EFacts.cs:50-59, 83-91 and 'mesh' at :143.
6. E2E: in KernelFullSystemDurabilityFacts.cs drop 'mesh' from the app list (:15) and cut :81-83 and :112-115. Do it in the one shared change that removes other apps, so the list is edited once.
7. Delete the 'Personal Mesh Synced' notification and its link app://mesh (Runtime/Mesh/Sync/MeshSyncWorker.cs:120-136). No test reads it and nothing can trigger it.
8. Fix the package text that promises a UI and QR pairing (MeshSoftware.cs:41-42). Step E1 corrects the manifest and README in the same milestone; do both in one change.
9. Delete code with no caller: Runtime/Mesh/Domain/MeshDirectEnvelopeTransport.cs with MeshSoftware.cs:106, and Contracts/MeshOptions.cs:28-71. Step E3 lists both for M3; pull them forward.
10. Dart: remove the mesh fixture with '142.5 tok/s' (ui/test/slice10_apps_v5_test.dart:148-165). Keep the icon mapping (ui/lib/theme/ic_icon.dart:231; ic_asset_resolver.dart:111, 130) for E7.
11. E2E harness: delete tests/IntoChat.Tests.E2E/Support/KernelProcessHarness.cs:527-530. It sets a banned Modules key that binds to nothing.
12. Settings, through step D2a and workstream C: remove the row at settings/Internal/Panes/SettingsWorkspaceAndSystemPanes.cs:175-179 and the assert at settings/Specs/TeamInviteFacts.cs:133.
13. Settings, new and in C's lane: stop the local invite fallback printing a link nothing reads (settings/Internal/SettingsScreen.cs:986-1012; panel at SettingsWorkspaceAndSystemPanes.cs:206-211).
14. No cleanup code for old saved screen state. DESIGN.md:114 says no install keeps data today, and E7 uses a new state key.

**For M2**

1. No screen and no tools in M2. Real pairing needs the peer file, the live node and the tunnel (E2a, E3, E4, E5), which the plan puts in M3.
2. Design first: draw one 'Devices' frame and one pair dialog in FigCraft, both themes, and retire nodes 12379, 12386 and 33796. Needs FigCraft sign-in, which returned HTTP 401.
3. Write the control keys and the person-only marks for the E7 screen in the mesh package note, using the reserved key prefix from C-S1, so E7 and C-A3c work from one list.
4. Get the owner's call on the unused device-sync code (Runtime/Mesh/Sync/*, Mls/ZeroKnowledgeMailboxClient.cs, Contracts/IMeshSync.cs) and act on it. Nothing queues data for it.

**Later**

- M3, inside E7: build software/intochat/mesh/Internal/DevicesScreen.cs on IMesh.Status() (sdk/IntoChat.Sdk.Cloud/Mesh/IMesh.cs:66-67). Screen state holds only: open drawer, dialog mode, draft code.
- M3, E7: pair dialog with 'Show my code' and 'Enter a code'. The one-time code is held in memory and never written to saved screen state.
- M3, E8: per-device shares as switches in the drawer, shown only when a loaded package enforces that share. 'Remove device' asks once, then closes that device's connections.
- M3: add Internal/MeshToolContributor.cs with mesh_list and mesh_read. Both call IMesh.Status(). Pair, share and remove get no tool.
- M3: specs in software/intochat/mesh/Specs: rows come only from real data; person-only refusals; tool result equals the screen. Picture fixture joins B's set at E7 (B-ui-kit.md:96).
- M3: Settings gets a true 'Pair a device' row that opens Devices (E7; D-honest-apps.md:826).
- M3: set the screen Ready through D1's property and add it to the tile test of D2.
- After M3: backup space per device (workstream H), shares with another person, and QR pairing once a phone client exists.

## What gets deleted

**Safe to delete in M1**

- software/intochat/mesh/Internal/MeshDevicesScreen.cs:1-398 (screen, state, 10 signals, JSON context, settings contributor). Users found: MeshSoftware.cs:48, 120-123 and Specs/MeshSteps.cs:155 only.
- software/intochat/mesh/Contracts/IMeshDevicesScreen.cs:1-6. Users found: the screen and Specs/MeshSteps.cs:155.
- Specs/PeerTrustAndRevocation.feature:17-20 with its generated code and Specs/MeshSteps.cs:26-28, 133-171. This is the scenario that asserts 'tok/s' and 'Friends on Mesh'.
- QRCoder reference, software/intochat/mesh/IntoChat.Software.Mesh.csproj:35. Only user in the package is the screen (:17, :377-383).
- sdk/IntoChat/Telemetry/IntoChatTelemetry.cs:122 (MeshDevicesPaired) with the assert at tests/IntoChat.Architecture.Tests.Unit/WaveCMeshAndCryptoRatchetFacts.cs:132.
- sdk/IntoChat/Telemetry/IntoChatTelemetry.cs:130 (MeshGpuTokPerSec). Read only by Specs/MeshSteps.cs:142-168, which goes in the same change.
- tests/IntoChat.Tests.E2E/Kernel/Stage10IrohQuicAndMlsTransportE2EFacts.cs, whole file (90 lines). Its single test only reads this screen (:35-39, :56-60).
- tests/IntoChat.Tests.E2E/Kernel/Stage12E2eeCallsMeshUxAndCapstoneE2EFacts.cs:50-59, 83-91 and 'mesh' at :143. Rename the class and both tests; the calls half stays.
- tests/IntoChat.Tests.E2E/Kernel/KernelFullSystemDurabilityFacts.cs:15 ('mesh'), :81-83, :112-115. The list name All18AppScreens (:10) changes with it.
- Runtime/Mesh/Sync/MeshSyncWorker.cs:120-136, the 'Personal Mesh Synced' notification. grep of tests for its title: not found.
- Runtime/Mesh/Domain/MeshDirectEnvelopeTransport.cs:1-50 with MeshSoftware.cs:106. Registered, never resolved (grep of software, sdk, os, tests: no other use).
- Contracts/MeshOptions.cs:28-71 (UsesLocalDefaults, ResolveDesktopAware, ResolveClusterReplicaOffset). Callers: not found outside the file.
- ui/test/slice10_apps_v5_test.dart:148-165, the mesh fixture with '142.5 tok/s'. The test title at :24 loses '& Mesh'.
- tests/IntoChat.Tests.E2E/Support/KernelProcessHarness.cs:527-530. The key IntoChatOS__Modules__mesh__Options__Enabled has no reader (grep: only the manifest and README repeat it).

**Delete only together with its replacement**

- settings/Internal/Panes/SettingsWorkspaceAndSystemPanes.cs:175-179 with settings/Specs/TeamInviteFacts.cs:133. Step D2a, reviewed by workstream C.
- KernelMeshSettingsPort.cs:43-120 (invite builder, random key, port hints): only after Settings stops calling it (SettingsScreen.cs:991-994) and TeamInviteFacts.cs:114-134 is rewritten. E7 replaces it.
- IMeshSettingsPort and its records stay: they are wire types in sdk/IntoChat.Sdk.Cloud (DESIGN.md 6.13). Only the mesh package's implementation shrinks.
- Device sync: Runtime/Mesh/Sync/MeshSync.cs, MeshSyncWorker.cs, Contracts/IMeshSync.cs, Mls/ZeroKnowledgeMailboxClient.cs, MeshSoftware.cs:115-117. Only with the owner's call.
- Same change as device sync: WaveCMeshAndCryptoRatchetFacts.cs:77-99, the mailbox parts of tests/IntoChat.Tests.Unit/Mesh/Stage11MultiDeviceSyncAndE2eeSpacesFacts.cs, IntoChatTelemetry.cs:150.
- Runtime/Mesh/Blobs/IrohBlobPeerModelSource.cs and sdk/IntoChat.Sdk.AI/Registry/IPeerModelBlobSource.cs: step E3, with ResumableCasDownloader.cs:44 and the architecture lines :84-89, :115.
- Options with no reader (BindAddress, ShardStorageDirectory, MaxShardBytes, IrohRelayUrl, PreferIrohQuic, Validate): with E5. MaxHostedBytesPerPeer stays; E8 reuses it.
- Port 7443: MeshSoftware.cs:42, 52-63, options MeshPort and Tls13Only, KernelMeshSettingsPort.cs:21-41. Step E5.
- Runtime/Mesh/README.md:3, 7, 12-28 and package.manifest.json:8, 22-24: hand edit in step E1. No generator for the 'GENERATED options' block was found.
- FigCraft nodes 12379, 12386, 33796 on page 4902: replaced when the Devices frame is drawn. Cannot be done inside a code change.
- Files location 'Shared via Mesh' (software/intochat/files/Internal/FilesViewBuilder.cs:319; FilesCatalogBuilder.cs:425): step D4 in the Files package.

## Done when

1. M1. The tile test from D2 lists no app with id 'mesh', and screen_list on the kernel MCP endpoint does not return it.
2. M1. grep of software/, tests/ and ui/ finds none of: '7F3A', '142.5', 'Friends on Mesh', 'Pair Device', 'Benchmark GPU', 'Open Mesh Devices', 'mesh-devices-screen'.
3. M1. A spec through the Assistant's real pipeline calls window_open with 'mesh' and 'app.mesh'. Each answers 'not available' and no WindowOpenRequested is published.
4. M1. A Settings spec renders the People pane: no control opens 'mesh', and the local invite action shows no text starting with 'intochat://'.
5. M1. Release build and architecture tests pass. The two trust scenarios and the 16-of-24 scenario in software/intochat/mesh/Specs still pass.
6. E7. A spec seeds two devices in the peer store: the screen shows exactly those two names plus 'This device'. With none it shows the empty state and one button.
7. E7. A spec compares mesh_list with the screen for the same seed: same ids, names and state words. The tool JSON contains no code, key or address field.
8. E7. A spec calls pair, turn on, a share switch and remove as a caller who is not the owner in person: each is refused and the peer store is unchanged. screen_act on this app is refused.

## Depends on

**Steps of the existing plan**

- D1 (M1): the readiness property and the one tile filter. Its tile test is the proof that Devices is absent.
- D1a (M1): every opener refuses a screen that must not open. This brief needs it to cover an id with no screen as well.
- D2 (M1): applies a state to every package. This brief changes its Mesh line from Hidden to deleted.
- D2a (M1): removes the Settings row that opens Mesh Devices and drops saved pins and tabs that point at it.
- D4 and B11: the copy check and its banned words. With the screen deleted, Mesh needs no 'screen is Hidden' exception (D-honest-apps.md:398).
- E1 (M1 per DESIGN.md:200): corrects the mesh README and the banned Modules keys in the manifest.
- C-S1 (M1): deletes the 'Require 2FA for New Mesh Devices' switch and defines the person-only key prefix the Devices screen uses.
- E2 (M1): device id and display name. Every name on the Devices screen comes from it.
- E4b (M2): the one person-only check that pair, share and remove call. Named in DESIGN.md:125, 154, 201; a step with that id was not found in E-trust-spine.md.
- E2a, E3, E4, E5 (M3): peer file, live node, tunnel, old paths deleted. The screen has nothing true to show before them.
- E7, E7a, E8 (M3): real pairing, pairing for a box with no screen, shares and remove. The Devices screen is built inside E7.
- B4 (M1) page frame, B7 (M2) machine names, B1 and B2 picture fixtures. The mesh fixture is added at E7 (B-ui-kit.md:96, 116).
- C-A3b and C-A3c (M2): the Assistant's screen tools. They exclude this app, so its typed read tools are the agent path.
- F7, F10, F14: truthful cluster state, confirm before use, and the cluster card in Settings. They answer 'is my cluster reachable' until E7.
- A6: saved data. The device list itself is not grain state; DESIGN.md 6.5 keeps it in the E2a file. Only the screen's small UI state is saved through grain state (A6).

**Where the existing plan already covers this app, and where this brief differs**

- D2 and DESIGN.md:141 say 'Hidden until E7'. This brief says delete at M1: D1a makes the screen unreachable, its tests go anyway, and E7 rewrites it with a new state key.
- D2's file list does not name the E2E files that read hidden screens (KernelFullSystemDurabilityFacts.cs:10-16, 53; Stage10; Stage12). They fail as soon as D1a lands.
- E7 already covers: rebuild on real data, delete the constants, person-only controls, route the Settings invite to the real mint. This brief adds layout, names, copy and two read tools.
- E7 says 'show my code (QR and copy)'. This brief says copy only until a phone client exists; E lists phone QR scanning as not in scope (E-trust-spine.md:139).
- E3 deletes MeshDirectEnvelopeTransport and ResolveDesktopAware in M3; E5 deletes the 7443 options and 'Direct mTLS Port' fields. This brief pulls the uncalled ones into M1.
- F-spark.md:214, 837 leaves the 142.5 figure, the benchmark button and 'Share Idle GPU' to E7. Deleting the screen at M1 settles all three early.
- C-A3c keeps Mesh Devices on a fixed never list. The rule 'every app is usable through screen tools' does not hold for this app; C's list wins.
- The first brief's two-row 'Devices' section in Settings is dropped. F7, F10 and F14 own cluster state and its card; Settings owns the pane (cross-app ruling).
- C-S1 and owner decision C-D4 already list 'Require 2FA' among the switches to delete (C-core-loop.md:578).

**Shared work no step covers yet**

- Refuse unknown app ids. D1a covers Hidden screens only. window_open accepts any id (CapabilityRoutingContextProvider.cs:391-440); the window then says 'Could not load mesh' (neuron_window_screen.dart:172-174).
- Saved pins and tabs: D2a drops Hidden ids. It must also drop ids that have no screen (software/intochat/ui/Internal/Shell/Shared/WorkspaceProjectionEndpoints.cs:244-249).
- Settings local invite fallback mints a link nothing reads (settings/Internal/SettingsScreen.cs:986-1012). No step removes it before E7. Belongs to the Settings lane, M1.
- Unused device-sync code in the mesh package. E lists sync and the mailbox as not in scope (E-trust-spine.md:137) and no step deletes them. Needs one owner decision.
- One owner for the shared E2E app list when several apps are removed (KernelFullSystemDurabilityFacts.cs:10-16). No step names one.
- A FigCraft frame for the Devices screen. A step that draws new app frames was not found in workstream B; B9a and B10 only align and export what exists.
- Write step E4b. DESIGN.md puts the person-only check there and in M2, but E-trust-spine.md has no step with that id.

## Size and risks

M1 is deletion: one 398-line screen file, a 6-line contract, one spec scenario, parts of three E2E files, one architecture assert, one Dart fixture and two uncalled classes. M2 has no build work in this package. The Later screen with its two read tools and specs is about M, on top of E7 (L) and E8 (M), which carry pairing and are sized in workstream E. The first brief said M and the checker said L because both counted a Devices section in Settings that is no longer part of this brief.

- Two plans, one file. D2 sets MeshDevicesScreen.cs to Hidden, this brief deletes it. Settle it before wave 0 or two sessions edit against each other.
- Shared test files. Three E2E files and one app list are touched by several app removals. Without one owner the list is edited many times and the gate flaps.
- Deleting instead of hiding leaves 'mesh' as an unknown id. Until D1a also refuses unknown ids, the Assistant can open an empty error window.
- IMesh, MeshPeerTarget and IMeshSettingsPort are wire types shared with the private cloud repository. Only additive changes there (AGENTS.md invariant 5; DESIGN.md 6.13).
- The new screen must stay an owner surface (today MeshDevicesScreen.cs:87), or the owner's own clicks fail the owner-present check in MeshNeuron.cs:217-225.
- Nothing about devices is visible for two milestones. If the owner wants a dock icon earlier, the honest version is one row, 'This device', with no actions. Not recommended.
- The package stays loaded with a sync worker and a mailbox nobody feeds. If the owner's call is late, that dead code ships in M1 and M2.
- This review built and ran nothing. Live tools returned HTTP 401, so the design was read from the file and the screen from code. A machine that ran the old build may hold made-up rows in saved state.

## What the check changed

- Verdict changed from 'merge into Settings as a two-row Devices section' to 'delete the screen at M1, rebuild as Devices inside E7'. Cluster status belongs to F7, F10, F14 and the Settings pane.
- Dropped assistant_devices_list and assistant_devices_check (cross-app ruling). Typed tools are now mesh_list and mesh_read, read-only, and ship only with E7.
- Removed invented kit parts (Page, Section, InlineStatus, Inspector, Form, Follow, a shared RefreshFromDomainAsync). The layout uses HeaderBar, SettingSection, ListItem, Drawer, ModalOverlay, EmptyState, Banner.
- Dropped 'change the package category to hide the app'. Checked: no reader of the category decides tiles; tiles come from the screen bundle. Deleting the screen removes the tile.
- Dropped 'send null as the invite tunnel key'. Checked: Encode throws unless the key is 32 bytes (SovereignPeerInviteUri.cs:66). Settings stops calling the fallback instead.
- Dropped 'clear old saved screen state on upgrade'. No mechanism exists, it is new code for old data, and DESIGN.md:114 says no install keeps data today.
- Fixed deletion ranges the checker caught: whole Stage10 file; Stage12 :50-59 and :83-91; durability :15, :81-83, :112-115; Settings row :175-179; the architecture assert at :132.
- Corrected facts: the spec keeps 16 of 24 records, not 512; writes also pass for the kernel and the mesh module; 'This computer' is the kernel's machine.
- 'Mesh Devices & mTLS' fields 'shown to end users' was not confirmed: no Settings pane draws the Connections section. Now listed as dead code, not as visible copy.
- Design node numbers kept but labelled as node ids inside document.json of the zip; each was re-read there. The checker was right that they are not file lines.
- Done-when rewritten: no 'IC-24H' grep (Spaces uses that prefix), ui/ added to the grep, no timing or picture checks that have no harness, each check names its milestone.
- New findings: D1a and D2a do not cover ids with no screen; D2 misses the E2E files; step E4b is named in DESIGN.md but not written; the Settings invite fallback has no owner before E7.
- Size changed from M to S for this package. Raw pixel sizes removed from the layout notes; spacing is by exported tokens only.
