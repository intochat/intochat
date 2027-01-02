# Workstream G: Knowledge loop

- **Status:** Draft, part of [DESIGN.md](DESIGN.md). Nothing in this file is built.
- **Back to the master design:** [DESIGN.md](DESIGN.md). Its section 6 overrides this file wherever the two differ.
- **Milestones (DESIGN.md section 8):**
  - **M2:** G1, G2a, G3, G4, G4a.
  - **M4:** G5, G6, G7, G8, G10, G13.
  - **M4, optional (first on the cut list, DESIGN.md section 9):** G9, G11, G12, G14. Nothing outside this list depends on any of them. Section 8 holds G9, G11 and G12 inside "G5 to G13" and does not name G14; section 9 names all four on the cut list. G14 is placed in M4 here, and it also needs owner decision 6.
  - G2 is dropped (DESIGN.md 6.9). G13 is a hand-over to step A15, which is also in M4.
- **Read at:** DESIGN.md was first written against `mac-optimizations` at `05e5e1ffa6`; the workstream files, this one included, were read one commit later, at `c12f420992`. Line numbers are valid for `c12f420992`.
- **How this file was made:** the workstream design and a reviewer's attack on it were merged by an editor, and the seams named under "Reuse" were read again in code. A reconciliation pass then applied the rulings that settled the differences between the nine files, and a second pass applied the rulings that followed a recheck; the changes of both are listed at the end. Nothing was built or run. One fact comes from public documentation and was cited by the reviewer, not checked again here: .NET gives a string a different hash code in every process (Microsoft Learn, `String.GetHashCode` remarks).

## Goal

Close one learning and sharing loop that a person can watch between two installs, using only the parts that the code shows the Assistant reading today.

1. On install A the owner marks an answer as "Worked".
2. A turns the part the owner chooses to share into one signed `.intochatskill` file.
3. Install B imports it by file. Reading it from a paired device is the optional step G11.
4. B's next turn uses it: the rule or note appears in the prompt with its source named. If the narrow fast path is built (G9), the exact same question is answered with no model call and a visible label.
5. B removes it and both effects are gone.

Along the way, remove the fake and unsafe knowledge code, so that every knowledge screen tells the truth.

## What is true today

Every line below was read in code unless it says otherwise.

| Fact | Evidence |
| :--- | :--- |
| A chat turn reads memory recall under the Brain scope and nothing else from the knowledge side. | `software/intochat/assistant/Internal/Context/MemoryContextProvider.cs:86`, `:109` |
| After every owner-trusted turn the first 160 characters of the prompt are written into the knowledge neuron. | `software/intochat/assistant/Internal/Context/MemoryContextProvider.cs:136-145`; stored in `KnotSummaries`, `software/intochat/knowledge/Internal/KnowledgeGraph.cs:15` |
| The knowledge neuron has an export method that would return that stored prompt text. The export, import and merge methods have no caller outside the neuron itself. | `software/intochat/knowledge/Internal/KnowledgeGraph.cs:29-37`, `:70-81`; `sdk/IntoChat.Sdk.AI/Knowledge/IKnowledge.cs:38-58` |
| There are two bundle formats. `SoftwareSkillPackage` has a digest and a signature. `PortableKnowledgeGraph` hangs on it as a property that is outside the digest. | `sdk/IntoChat.Sdk.Sandbox/Marketplace/SoftwareSkillPackage.cs:99-120`, `:190-250`; `PortableGraph` at `:117` |
| Rules, notes, ties between notes and a quality score are already inside the signed digest and already scanned. | `sdk/IntoChat.Sdk.Sandbox/Marketplace/SoftwareSkillPackage.cs:221-249`; `software/intochat/marketplace/Runtime/Workspace/Marketplace/BundlePrivacyAndSafetyScanner.cs:134-163` |
| The digest joins fields with `:` and `|` without lengths, under the prefix `skill-v1`. | `sdk/IntoChat.Sdk.Sandbox/Marketplace/SoftwareSkillPackage.cs:197`, `:226`, `:249` |
| Every signing path makes a random key and throws it away. | `software/intochat/marketplace/Runtime/Workspace/Marketplace/SkillCliVerification.cs:26`, `:73`; `software/intochat/marketplace/Runtime/Workspace/Agents/SkillDirectoryPackager.cs:157-161` |
| The bundle signature is Ed25519 with 32-byte keys. | `software/intochat/marketplace/Runtime/Workspace/Marketplace/SkillBundleSigning.cs:15-17`, `:39` |
| A memory scope for installed packs exists and nothing writes it. A Brain-scope caller cannot read it. It refuses an id that contains `/`, and every skill id contains `/`. | `sdk/IntoChat.Sdk.Memory/MemoryScope.cs:21`, `:32-39`, `:73-88`; `software/intochat/memory/Internal/BrainMemory.cs:324-336`; no caller of `MemoryScope.Pack(` found by search |
| Each remembered item is one save of the whole ledger plus one embedding. A rule with no quote and no reference is refused. | `software/intochat/memory/Internal/BrainMemory.cs:23-70`; `software/intochat/memory/Internal/VerbatimGroundingGate.cs:7-30` |
| The vector index is one object for the whole kernel, and the Brain scope maps to the fixed key `owner`. The fallback embedding uses a per-process hash. | `software/intochat/memory/MemorySoftware.cs:53-56`; `software/intochat/memory/Internal/BrainMemory.cs:349-350`; `software/intochat/memory/Internal/PgVectorHybridStore.cs:150` |
| The decision gate is a stub that always answers "calibrated". The pipeline calls it on every turn, before any check of who is asking, and reads a fast answer out of the `Reason` text. The confidence threshold is validated and never read. | `software/intochat/knowledge/Internal/DecisionGate.cs:23-36`; `software/intochat/assistant/Internal/TurnPipeline.cs:94-124`; `software/intochat/assistant/Contracts/AssistantOptions.cs:31-34`, `:82-84` |
| The same pipeline serves internal asks that carry a system directive or a response schema. | `sdk/IntoChat.Sdk.AI/Agents/AiAgentContracts.cs:137-148`; `software/intochat/assistant/Internal/Agents/AgentAsk.cs:54`; `software/intochat/assistant/Internal/StreamingAssistantChatClient.cs:68`; `software/intochat/assistant/Internal/TurnPipeline.cs:464` |
| One package may not reference another package. The scanner, the signer and the trust store are internal to the marketplace package, and so is the `IMarketplace` contract. | `tests/IntoChat.Architecture.Tests.Unit/IdealArchitectureRatchetFacts.cs:15`; `software/intochat/marketplace/Runtime/Workspace/Marketplace/SkillBundleSigning.cs:13`; `software/intochat/marketplace/Runtime/Workspace/Marketplace/BundlePrivacyAndSafetyScanner.cs:7`; `software/intochat/marketplace/Contracts/Marketplace/IMarketplace.cs:12-20` |
| The memory package references the SDK project that holds `IKnowledge`. | `software/intochat/memory/IntoChat.Software.Memory.csproj:17` |
| Every `IMarketplace` method is shareable and public, the write methods included. The catalog lives in the system brain, and the sender never routes a system-brain call to another kernel. Bundle bytes sit in a static in-memory dictionary. | `software/intochat/marketplace/Contracts/Marketplace/IMarketplace.cs:19-56`; `software/intochat/marketplace/Runtime/Workspace/Marketplace/MarketplaceView.cs:95`; `os/IntoChat.OS/Bus/Relay/BrainRelayTransportHosting.cs:115`; `software/intochat/marketplace/Runtime/Workspace/Marketplace/MarketplaceBlobStore.cs:10` |
| A file-backed content store is registered in the kernel. | `os/IntoChat.Kernel/Hosting/RuntimeHostExtensions.cs:262-264` |
| The publish route and the mesh skill routes are defined and never mapped. The CLI's publish client reaches loopback only. | `software/intochat/marketplace/Runtime/Workspace/Marketplace/MarketplaceSkillEndpoints.cs:22-31`; `software/intochat/marketplace/Runtime/Workspace/Marketplace/MeshSkillEndpoints.cs:11`; `os/IntoChat.Kernel/Hosting/SkillCliCommand.cs:17` |
| A C# screen has no way to open a native file dialog. The drop zone sends a command with no path and no bytes. | `ui/lib/runtime/host/control_view_host.dart:219-229`; `software/intochat/memory/Internal/BrainMemoryScreen.cs:286-296` |
| The chat bubble control has an actions slot and a model label. The chat screen does not fill the actions slot. In Flutter the bubble lays out the actions it is handed when the list is not empty, and draws the model label. This was read in code and not seen on a screen. | `sdk/IntoChat.Sdk.UI/Controls/Display.cs:83`, `:90`; `software/intochat/chat/Internal/ChatScreen.cs:1298-1306`; `ui/lib/runtime/host/shell_view_host.dart:25`, `:32`; `ui/lib/controls/display/ic_chat_bubble.dart:216-225`, `:352-358` |
| A chat message carries no transcript reference and no link to its question. The reference exists only inside the emitted episode signal. | `software/intochat/chat/Contracts/ChatTypes.cs:59-82`; `software/intochat/chat/Internal/Conversation.cs:563-587` |
| The Marketplace screen states "Installed & verified." and "Signed package from" where nothing is verified. | `software/intochat/marketplace/Internal/MarketplaceScreen.cs:534`, `:662` |
| The ten shipped packs are JSON files copied to the output folder. | `software/intochat/knowledge/Internal/Packs/`; `software/intochat/knowledge/IntoChat.Software.Knowledge.csproj:31` |
| The knowledge package's two description strings name a Venn-Abers gate and the portable graph format. Its settings contributor shows two fields under the title "Knowledge Graph & DecisionGate". The two options behind those fields are validated, and a search finds no other reader. | `software/intochat/knowledge/KnowledgeSoftware.cs:44`, `:16-32`, `:66`; `software/intochat/knowledge/IntoChat.Software.Knowledge.csproj:6`; `software/intochat/knowledge/Internal/KnowledgeSettingsContributor.cs:9-14`; `software/intochat/knowledge/Contracts/KnowledgeOptions.cs:6-7` |
| The merge engine has no caller outside the framework's own tests. Its weights are bounded: base from -1 to 1, personal delta from -2 to 2. | search for `KnowledgeMerger.`; `framework/src/DigitalBrain.Engine/Synapses/WeightedSynapse.cs:31-32`, `:45` |
| The vault contract is internal and keyed by account. The custody layer wraps secrets under a root key held per operating system. | `sdk/IntoChat.Sdk.Secrets/IVault.cs:6-12`; `software/microsoft/orleans/Filters/SiloAccessCallFilter.cs:104-107`; `sdk/IntoChat.Sdk.Secrets/IPayloadEnvelopeSealer.cs:3-7`; `os/IntoChat.OS/Custody/Host/Custody/MasterKeyCustody.cs:12-38` |
| A "person only" attribute exists and the call filter enforces it. It refuses app callers and callers that are not a person. It does not tell the person from a local agent: in Open posture any process on the loopback address is given a person's identity. | `sdk/IntoChat/Contracts/AccessAttributes.cs:17`; `software/microsoft/orleans/Filters/SiloAccessCallFilter.cs:109`; `os/IntoChat.OS/Custody/Identity/Edge/EdgeProofs.cs:59-73` |
| The person-only attribute is applied in eight places in four contract files. The Memory and Marketplace screens are declared owner surfaces and the chat screen is not. A call that has passed a screen which is not an owner surface reaches the next neuron as a delegated call. | `sdk/IntoChat.Sdk.Tools/Confirmation/IConfirmations.cs:10`, `:31`, `:34`; `sdk/IntoChat.Sdk.Sandbox/ISoftwareHost.cs:40`, `:43`; `sdk/IntoChat.Sdk.Sandbox/Marketplace/SkillBundleContracts.cs:69`, `:75`; `software/intochat/tasks/Contracts/ITasks.cs:93`; `software/intochat/memory/Internal/BrainMemoryScreen.cs:72`; `software/intochat/marketplace/Internal/MarketplaceScreen.cs:121`; `software/intochat/chat/Internal/ChatScreen.cs:121-123`; `sdk/IntoChat.Sdk.Identity/Access/Agency.cs:36-41` |
| The publish route's handler trusts the caller's address when no caller identity is attached: a loopback address is admitted, and the presence token is checked only where a presence proof is registered. The CLI client can send a bearer token. | `software/intochat/marketplace/Runtime/Workspace/Marketplace/MarketplaceSkillEndpoints.cs:61-86`; `os/IntoChat.Kernel/Hosting/SkillCliCommand.cs:23-26` |
| The stub gate is passed into the pipeline from four other files in the assistant package. Nothing sets the receipt fields on the ask result or the turn event. | `software/intochat/assistant/Internal/Assistant.cs:41-46`, `:77-81`; `software/intochat/assistant/Internal/Agents/AgentAsk.cs:65`; `software/intochat/assistant/Internal/Work/AgentTurnCoordinator.cs:116-122`; `software/intochat/assistant/Internal/StreamingAssistantChatClient.cs:91`; `sdk/IntoChat.Sdk.AI/Agents/IAgentAsk.cs:23`; `sdk/IntoChat.Sdk.AI/Agents/AgentTurnEvent.cs:32` |
| The frozen kernel is 13 files and 539 lines. The documents say 11 and 307. The ratchet test the ADR names was not found by search. | count of `framework/src/DigitalBrain/*.cs`; `AGENTS.md:15`; `docs/adr/0001-frozen-digitalbrain-kernel.md:1`, `:11`, `:19` |

## Approach

**What is shared: text.** The test for every choice was: what does the Assistant read today? It reads memory recall. It does not read synapse weights, because no product code creates a synapse. So this iteration shares text: rules and notes, and reusable answers if the optional G9 is built. A number is used in one place where the product would read it: the confidence of a reusable answer. Raw synapse diffs are not shared, because nothing routes by them.

**One bundle format (DESIGN.md 6.7).** The signed `.intochatskill` bundle. Rules go in `OwnerRules`. Notes go in `Expertise.Zettels`. A reusable answer (G9, optional) is a tied pair of notes (question, answer) with the quality score as its shipped confidence. All of these fields are already inside the signed digest and already scanned, so the shape of the bundle does not change. `PortableKnowledgeGraph` and its three uncalled methods are deleted. Import refuses any bundle that holds scripts, compiled heads or weight blobs.

**Three places, one clean line between them.**

| Place | Holds | Who writes it | Leaves the machine |
| :--- | :--- | :--- | :--- |
| Memory, Brain scope | Episodes, verified question and answer pairs, with transcript references | Chat (step C-A4), the "Worked" mark (G3) | Never |
| Pack draft in the knowledge registry | Copies the owner edited for sharing. No memory ids, no transcript references | The owner, through the Memory and Marketplace screens | Only inside a bundle the owner exported |
| Memory, Pack scope | Text from a verified, scanned bundle | Only the import pipeline (G7) | No |

Removing a pack is "forget that scope".

The last column is about sharing. A backup archive holds all three places, encrypted (DESIGN.md 6.12); that is the path of step A12 and workstream H and is not a knowledge share.

**Where the code lives.** Packages may not reference each other, and the scanner and signer are internal to the marketplace package. So the Memory screen does one thing only: it adds a copy of an item to the pack draft through `IKnowledge`, an SDK contract. Draft review, export and import all live in the Marketplace package.

**Identity (DESIGN.md 6.2).** Bundles are signed by the **publisher key**: an Ed25519 seed that step E2 creates and keeps as its own record in the key store. The key store is one folder of custody-wrapped, owner-only records; the device signing key, the Iroh seed and the brain key are separate records in it. The publisher key belongs to the brain, that is to the person, not to the device. Its public half is named on the signed device card. This workstream uses that key and invents nothing else; it does not live in the vault. Details are in G5.

**Owner present (DESIGN.md 6.6).** "In person" means the caller holds the kernel's presence token: the desktop shell, or a command run by the kernel's operating-system user. A process that only connects on the loopback address is an agent. Three mechanisms are in play, and one does not stand in for another.

1. **The check.** Step E4b's presence check, called in the handler, is the person-only check. Two of this workstream's actions are on the final person-only list of DESIGN.md 6.6 and call it: consenting to a bundle import, which includes trusting a publisher (G7), and publishing to a shelf (G11). "Exporting an archive that includes vault secrets" on that list is the backup of step A12, not the export of a pack.
2. **The attribute.** The existing person-only attribute refuses app callers and admits any caller on the loopback address today. E4b changes it to require the presence token and audits its current uses. Marking an answer "Worked" (G3) and exporting a pack (G6) are this workstream's own call and are not on the list in 6.6. Their handlers carry the attribute and no other check, so they get the presence check once E4b has landed. G3 and G6 depend on E4b for that reason (see Risks).
3. **The mark.** The person-only mark that step C-S1 defines keeps the Assistant's screen tool (step C-A3) away from a control. This workstream puts it on the controls of all four actions. The mark is never the check.

**The stub goes now; the fast path is optional and last (DESIGN.md decision 7).** The per-turn call to the stub decision gate is removed in G1. G9 is the narrow real fast path: an exact repeat of a question the owner chose to make reusable is answered from stored text with no model call, is labelled, and has "Ask the model instead" one press away. It will fire rarely. It is built only if time remains, and no other step depends on it.

**Two stages.** Stage 1 is the loop by file (G1 to G8, G10). Stage 2 is the shelf between paired devices and pack updates (G11, G12), and it is optional. Stage 1 does not wait for networking.

**Framework.** No step in a milestone needs a change under `framework/src`; the optional G14 is the one exception and waits for owner decision 6. G12 calls the merge engine through a project reference, which the architecture test allows (`tests/IntoChat.Architecture.Tests.Unit/NamespacePurityFacts.cs:332-357`; one package already does it, `software/microsoft/orleans/Microsoft.Software.Orleans.csproj:35`).

### How knowledge, compute and storage sharing fit one model

- **One pairing, one peer record, several scopes.** A paired device is one identity. The far end of a tunnel knows the caller from the handshake and reads that peer's scopes from its own peer record (DESIGN.md 6.4). Compute uses `compute.infer`, `compute.voice` and `compute.image`. Storage uses `storage.backup`. Knowledge uses `knowledge.read`: "may list and fetch the bundles on my shelf". Same peer list, same revoke button, different scope. Signed grants are not sent through the tunnel.
- **One key store, two signing keys.** Step E2's key store holds both, each as its own record. The device signing key names the device in the tunnel and signs the device card and pairing records. The publisher key signs knowledge bundles and belongs to the brain. The device card names the publisher's public key, so a paired peer learns it through pairing.
- **Three kinds of peer (DESIGN.md 6.2).** An **own device** is trusted in full: it holds `knowledge.read` and its publisher key is trusted. A **shared box**, such as the cluster's kernel, is a place where a person's machine holds scopes, here the shelf. The box gets nothing from that person's brain and its own keys are never trusted as a publisher. **Another person** gets nothing until a share is switched on, and their publisher key is offered at the first install.
- **Knowledge reaches a model as text.** Installed rules and notes are put in the prompt of whichever model answers (local, then the paired cluster, then cloud). Only if G9 is built does an exact repeat of a reusable answer cost no model call. The documents should say exactly that and no more.
- **Bundles are small files.** A knowledge bundle is capped at 1 MiB. It travels as a file, or as the reply to one read over the tunnel. It needs no transport of its own.
- **A shared box can hold a team's shelf, not a team brain (G11, optional).** The cluster runs one kernel, on the head box. That kernel keeps a shelf of signed bundles that paired devices can list and fetch. The shelf holds files; it does not apply them and it does not decide trust. Shared private memory is not in this iteration, and neither are calls from one person's brain to another's.
- **Nothing routes by synapse weights.** If G12 is built, the merge engine is used to merge the confidence of reusable answers on a pack update. The documents should stop saying more than that.

## In scope / Not in scope

**In scope**

- Removing the per-turn write of prompt text into the Knowledge layer, and the uncalled export that would leak it.
- Removing the per-turn call to the stub decision gate, with its option, its threshold and the stub (DESIGN.md decision 7).
- Deleting the mesh skill routes that are defined and never mapped (DESIGN.md 6.9).
- Deleting the placeholder packs, fake manifests, unimplemented contracts and dead merge code in this area (after owner decision 5).
- The knowledge package's own description strings and settings fields: rewritten or deleted in G1 and read again in G13. Step D4 does not edit that package.
- One explicit verified outcome: the owner marks an assistant reply as "Worked"; it is recorded in private memory with its transcript reference.
- Three small additions to the memory contract that the loop needs: list by kind, remember many in one save, forget a scope.
- Turning the per-brain knowledge neuron into a small registry: pack draft, installed packs, trusted publishers, pending imports, one "use installed knowledge" switch.
- Taking the marketplace write methods off the shareable surface before step E5 lands.
- Signing with the brain's lasting publisher key from step E2's key store; removal of every throwaway-key signing path; a digest with length-prefixed fields.
- Export of a pack draft from the Marketplace screen: scan, sign, save one file.
- Import by file in the Marketplace screen: digest, signature against a trust list the owner controls, scan, text-only rule, apply into a pack scope, list, remove.
- The Assistant's recall includes installed packs, in a separately labelled block, never in shared rooms.
- Proof between two installs, by test and by a person on two Macs.
- A list of document corrections, handed to step A15.
- Optional, and last: a narrow fast path with the review's guards (G9).
- Optional, stage 2: a read-only shelf between paired devices and on the cluster's kernel, under `knowledge.read` (G11).
- Optional, stage 2: pack updates through the framework's merge engine (G12).

**Not in scope**

- The episode path from chat into memory. Step C-A4 owns it (DESIGN.md 6.9).
- Binding the Memory screen to real data and removing its invented items. Step D9 owns it.
- The native "pick file" and "save file" control. Step B13 owns it.
- Calibrated decision heads, any shared vector space or alignment. Only text crosses installs; each install embeds it locally.
- Public commons, reputation, pricing, a public marketplace, Git sources, install by link.
- Sharing raw synapse weight diffs, or wiring the engine's learning rule into the hosted runtime.
- Calling `IBrain.LearnAsync` from chat. With no product synapses it would do nothing.
- Automatic verification signals (a build or test result, a tool success). Only an owner's press counts.
- Bundles that carry scripts, compiled heads or weight blobs; running feature files on install.
- Team brains, shared private memory, sync of private memory between a person's devices.
- Calls from one person's brain to another's (shared rooms, messages between people). They are not in this iteration (DESIGN.md 6.2), so no step here is proven across two people's brains except by a file or a shelf read.
- A desktop client attached to a kernel on another machine. It is not supported in this iteration and no step here proves it.
- The person-only check itself. Step E4b builds it, and changes the existing person-only attribute so that it requires the presence token. G7 and G11 call the check in their handlers; G3 and G6 carry the attribute. No step here writes a check of its own.
- Semantic detection of personal data. The scanner stays a pattern check; the owner's read-through is the real control.
- Pairing, transport, relay, scopes (workstream E); durable state (step A6); what a backup holds (step A12, DESIGN.md 6.12); the cluster's gateway and its unit (workstream F).
- Turning an imported `SKILL.md` into a specialist (step C-A8). If it is built, it enters through G7's pipeline and not a second one (DESIGN.md 6.9).
- Porting the shipped skill scripts that reference removed types.
- Renaming the `vector384` parameters on `IVectorIndex` (cut by the review).

## Steps

Sizes: S is under a day of agent work, M is one to three days, L is more. These durations, and the agent-weeks under "Size corrections", are sizes for planning, not promises.

**Count.** 15 steps: 5 S, 6 M, 4 L. Of these, 11 are in a milestone (4 S, 5 M, 2 L): G1, G2a, G3, G4, G4a, G5, G6, G7, G8, G10, G13. Four are optional (1 S, 1 M, 2 L): G9, G11, G12, G14. G2 is dropped and is not counted. G10 is counted as S; it is M if it has to add packages to the integration host. The second pass added no step, dropped none, and changed no size and no milestone.

| Step | Size | Milestone |
| :--- | :--- | :--- |
| G1 | M | M2 |
| G2a | M | M2 |
| G3 | M | M2 |
| G4 | M | M2 |
| G4a | S | M2 |
| G5 | M | M4 |
| G6 | L | M4 |
| G7 | L | M4 |
| G8 | S | M4 |
| G9 | L | M4, optional, last |
| G10 | S | M4 |
| G11 | L | M4, optional |
| G12 | M | M4, optional, only with G9 |
| G13 | S | M4 |
| G14 | S | M4, optional, owner decision 6 |

### G1. Stop writing prompt text into the Knowledge layer; remove the stub gate call; delete the dead and fake pack code

**What.** Three parts, each its own pull request. Only part B needs the owner.

Part A, settled by DESIGN.md 6.7 and 6.9:

- Remove the per-turn `IKnowledge.ObserveAsync` call that stores the first 160 characters of the prompt.
- Delete `ExportPackAsync`, `ImportPackAsync`, `MergePackAsync` and `ObserveAsync` from `IKnowledge`, the types only they use (`PortableKnowledgeMergeOutcome`, the `KnowledgePackMounted` signal) and the state behind them.
- Delete `PortableKnowledgeGraph`, the `PortableGraph` property on the bundle, and the two JSON context lines that name the type.
- Delete `MeshSkillEndpoints`. It is defined and never mapped, and it would be a second transport for the same bytes. Step E5 does not edit that file; this step removes it. It sits in the marketplace folder, so this one deletion lands after D11.
- Rewrite the knowledge package's two description strings. Today they name a Venn-Abers gate and the portable graph format; after this part they say only what the package holds. The strings and settings fields of this package belong to this workstream, and step D4 does not edit the package. The edit sits here and not in G13 because the search under "Done when" would otherwise still find `PortableKnowledgeGraph` in both strings.

Part B, after owner decision 5 and after D11:

- Delete the ten JSON packs and their copy rule.
- Delete the `KnowledgePacks`, `Presets` and `DefaultPositiveTrustEdges` arrays and the test that reads them. **Keep `DefaultSources`**: the Marketplace screen uses it (`software/intochat/marketplace/Internal/MarketplaceScreen.cs:53`).
- Delete `KnowledgePackManifest` and the three `IMarketplace` methods that carry it, with the catalog, state and screen code that reads them. Nothing produces a manifest after this step. The persisted field id in the marketplace state is left unused, not reused.
- Delete `SkillRebaseEngine` and `SkillVectorEncoders` (search finds no caller).
- Delete the Resonance gate contracts **only together with their callers**: `software/intochat/marketplace/Runtime/Shell/Skills/DecisionGateBehaviorTemplate.cs` and the shipped scripts a search finds calling them (`software/intochat/marketplace/Runtime/Shell/Experiences/Ino/ino-router.cs:46`, `skills/intochat/remove-background/scripts/remove-background.cs:37`). If the owner keeps the shipped scripts, the contracts stay and the pull request lists them as known dead code.
- Delete the two Knowledge settings fields that do nothing, with the two options behind them and the validator that checks only those two. The contributor is then empty: delete it and its registration, so that the section title "Knowledge Graph & DecisionGate" goes too. `KnowledgeOptions.Enabled` stays.

Part C, settled by DESIGN.md decision 7 (drop the stub now), after C wave 2:

- Delete the per-turn gate call in the pipeline, with both branches that read its receipt (the "inhibited" refusal and the `fastpath:` text read out of `Reason`), and the `system1/venn` model id.
- Delete the `getDecisionGate` parameter of the pipeline and the four places that pass it.
- Delete the options `EnableSystemOneFastPath` and `SystemOneConfidenceThreshold`, the threshold's validation, and the two spec lines that switch the option off.
- Delete the stub neuron, its state and its registration in the knowledge package; the `IDecisionGate` contract under `sdk/IntoChat.Sdk.AI/Knowledge`; the `GiTurnReceipt` record beside it; and the two receipt fields that nothing sets. Their stored field ids are left unused, not reused.
- In the assistant's gate spec file the fact about the stub's receipt goes; the fact about interleaved sink callbacks stays.
- The Resonance contract that has the same name (`sdk/IntoChat.Sdk.AI/Resonance/DecisionGateContracts.cs:62`) is a different type. It is not touched here; part B decides it.
- These files are in workstream C's lane. The edit is made after C wave 2 and reviewed by C's lane. If G9 is built later, it adds a real gate back behind its own checks; nothing here is kept for it.

**Reuse.** Nothing new. The signed skill bundle stays as the single format.

**Files.**

- Part A: `software/intochat/assistant/Internal/Context/MemoryContextProvider.cs:113-151`; `sdk/IntoChat.Sdk.AI/Knowledge/IKnowledge.cs:14-29`, `:38-58`; `software/intochat/knowledge/Internal/KnowledgeGraph.cs:29-143`; `sdk/IntoChat.Sdk.AI/Knowledge/PortableKnowledgeGraph.cs`; `sdk/IntoChat.Sdk.Sandbox/Marketplace/SoftwareSkillPackage.cs:116-117`; `sdk/IntoChat.Sdk.AI/Knowledge/GiScorecardSnapshot.cs:81`; `sdk/IntoChat.Sdk.Sandbox/Marketplace/ExperienceContracts.cs:31`; `software/intochat/marketplace/Runtime/Workspace/Marketplace/MeshSkillEndpoints.cs` (delete); `software/intochat/knowledge/KnowledgeSoftware.cs:44`; `software/intochat/knowledge/IntoChat.Software.Knowledge.csproj:6`.
- Part B: `software/intochat/knowledge/Internal/Packs/*.json`; `software/intochat/knowledge/IntoChat.Software.Knowledge.csproj:31`; `software/intochat/marketplace/Runtime/Workspace/Marketplace/BuiltInKnowledgePacksAndPresets.cs:11-99`, `:126-141`; `tests/IntoChat.Tests.Unit/Marketplace/Wave8MarketplaceAndPresetsFacts.cs`; `sdk/IntoChat.Sdk.AI/Knowledge/KnowledgePackManifest.cs`; `software/intochat/marketplace/Contracts/Marketplace/IMarketplace.cs:39-45`; `software/intochat/marketplace/Runtime/Workspace/Marketplace/MarketplaceCatalog.cs`; `software/intochat/marketplace/Runtime/Workspace/Marketplace/MarketplaceState.cs`; `software/intochat/marketplace/Internal/MarketplaceScreen.cs:410-436`; `software/intochat/marketplace/Internal/MarketplaceStoreCatalog.cs:661-680`; `software/intochat/marketplace/Contracts/Skills/SkillRebaseEngine.cs`; `software/intochat/marketplace/Runtime/Shell/Skills/SkillVectorEncoders.cs`; `sdk/IntoChat.Sdk.AI/Resonance/DecisionGateContracts.cs` and `sdk/IntoChat.Sdk.AI/Resonance/IResonanceField.cs`; `software/intochat/marketplace/Runtime/Shell/Skills/DecisionGateBehaviorTemplate.cs`; `software/intochat/knowledge/Internal/KnowledgeSettingsContributor.cs` (delete); `software/intochat/knowledge/Contracts/KnowledgeOptions.cs:6-7`; `software/intochat/knowledge/KnowledgeSoftware.cs:16-32`, `:66`.
- Part C: `software/intochat/assistant/Internal/TurnPipeline.cs:70`, `:93-126`, `:452`, `:474`; `software/intochat/assistant/Internal/Assistant.cs:41-46`, `:77-81`; `software/intochat/assistant/Internal/Agents/AgentAsk.cs:65`; `software/intochat/assistant/Internal/Work/AgentTurnCoordinator.cs:116-122`; `software/intochat/assistant/Internal/StreamingAssistantChatClient.cs:91`; `software/intochat/assistant/Contracts/AssistantOptions.cs:31-34`, `:82-84`; `software/intochat/assistant/Specs/TurnDeadlockAndDecisionGateFacts.cs:37-74`; `software/intochat/assistant/Specs/V110ToolSchemaAndRoutingFacts.cs:87`; `software/intochat/assistant/Specs/AssistantWorld.cs:108`; `software/intochat/knowledge/Internal/DecisionGate.cs` (delete); `software/intochat/knowledge/KnowledgeSoftware.cs:48`, `:52` (the neuron type and the capability name); `sdk/IntoChat.Sdk.AI/Knowledge/IDecisionGate.cs` (delete); `sdk/IntoChat.Sdk.AI/Agents/IAgentAsk.cs:23`; `sdk/IntoChat.Sdk.AI/Agents/AgentTurnEvent.cs:32`.

**Done when.**

- A spec shows that after an owner-trusted turn the knowledge neuron's state holds no prompt text.
- A repository search finds no `ExportPackAsync`, `ImportPackAsync`, `MergePackAsync`, `ObserveAsync`, `PortableGraph`, `PortableKnowledgeGraph` or `MeshSkillEndpoints`. That covers the package's two description strings, which also no longer say "Venn-Abers".
- With decision 5 approved: no file is left under `software/intochat/knowledge/Internal/Packs`; a search finds no `KnowledgePackManifest`, `MaxVennIntervalWidth` or `AutoRecompileThreshold`; Settings shows no "Knowledge Graph & DecisionGate" section and no "Max Venn-Abers Interval Width"; the Marketplace screen still lists its sources.
- Part C: a repository search finds no `EnableSystemOneFastPath`, `SystemOneConfidenceThreshold`, `getDecisionGate`, `fastpath:` or `system1/venn`, and no `IDecisionGate` outside `sdk/IntoChat.Sdk.AI/Resonance` and its callers. An assistant spec shows an owner turn, a streamed turn and an agent ask each reach the chat client with no gate hosted.
- The Release build, the architecture tests and the Native AOT publish of the kernel succeed for each part (JSON contexts and serialised records changed). If the turn event's field is part of the Flutter wire, the wire check is run for part C.
- Each pull request states net lines deleted.

**Size.** M. It was S; the review showed the deletion reaches the SDK, the marketplace contract, catalog, state, screen, tests and embedded scripts. Part C, which was the "removal" variant of G9 (S), now sits here, so this step is at the upper edge of M.

**Depends on.**

- Part A: nothing for the knowledge and SDK deletions. Its one edit in `software/intochat/assistant/Internal/Context/MemoryContextProvider.cs` is in workstream C's lane and is agreed with C; step C-A4 edits other lines of that file. The `MeshSkillEndpoints` deletion waits for D11.
- Part B: owner decision 5; D11 landed (same folder, and the same screen file).
- Part C: C wave 2 landed; reviewed by C's lane.

### G2. Dropped

Step C-A4 fixes the path from a chat, call or note episode into private memory (DESIGN.md 6.9). This workstream does not build a second fix. What the review asked of this step is handed to C-A4 and listed under "Needs from other workstreams".

### G2a. Memory additions the loop needs

Added because of the review. It sits in the place of the dropped G2. It is the last of the five steps that edit `software/intochat/memory/Internal/BrainMemory.cs` (DESIGN.md 6.9: C-A4, C-A5, D9, A8, then G2a).

**What.** Three additive methods on `IMemory` and one write rule. The isolation between brains is not built here.

- `ListAsync(scope, kind, limit)`: newest first, no embedding, no query text needed. The Memory screen's "Verified" filter and the tests use it. D9 adds its own read of the most recent records for the Memory screen; this method is that read made explicit and given a kind filter. There is one listing path, not two.
- `RememberManyAsync(drafts)`: all drafts are checked first, then one ledger save, then indexing. If one draft is invalid, nothing is written.
- `ForgetScopeAsync(scope)`: removes every entry under one scope from the ledger, the graph and the vector pointers. It removes graph nodes through the delete that D9 adds to the in-memory graph; this step adds no second delete. Calling it twice is not an error.
- **Per-brain vector key: owned by C-A5, reused here.** C-A5 keys the vector index by brain, so that two brains in one kernel never share vector pointers (today the Brain scope maps to the fixed key `owner`). This step only makes sure a Pack scope goes through the same per-brain key, and keeps a spec for it.
- A write into a Pack scope is refused for app callers and agent tools. Only the import pipeline writes there.

**Reuse.** `BrainMemory.RememberAsync` and `ForgetAsync` (`software/intochat/memory/Internal/BrainMemory.cs:23-85`); the ledger state (`software/intochat/memory/Internal/MemoryLedgerState.cs:6-16`); `VerbatimGroundingGate` (`software/intochat/memory/Internal/VerbatimGroundingGate.cs:16-30`); scope key mapping (`software/intochat/memory/Internal/BrainMemory.cs:338-350`) as C-A5 leaves it; the graph delete and the recent-records read from D9; the rebuild of the graph and the vector index after a restart from A8, which must cover entries under a Pack scope like any other ledger entry.

**Files.** `sdk/IntoChat.Sdk.Memory/IMemory.cs:92-105`; `software/intochat/memory/Internal/BrainMemory.cs`; `software/intochat/memory/Internal/PgVectorHybridStore.cs`; the memory package's specs.

**Done when.** Memory specs show:

- `ListAsync` with a kind returns entries of that kind, newest first, with no query text.
- `RememberManyAsync` of 200 drafts makes exactly one ledger save (counted by a storage double) and all 200 are listed; a batch with one invalid draft writes nothing.
- `ForgetScopeAsync` leaves no entry in that scope in the ledger, no node of that scope in the graph and no vector pointer for it; a second call returns without error; entries in other scopes are untouched.
- With two brains in one test cluster that each hold a pack under the same scope key, a search in one never returns an entry of the other.
- An app caller and an agent tool are refused when they write into a Pack scope.
- After the grain is deactivated and reactivated, `ListAsync` returns the same entries.

**Size.** M.

**Depends on.** C-A4, C-A5, D9 and A8 landed, in that order (they edit the same files). C-A5 for the per-brain vector key; D9 for the graph delete.

### G3. Verified outcome: "Worked" on an assistant reply

**What.** In owner-trusted threads each assistant reply gets one action, "Worked", in the bubble's actions slot. Pressing it writes one private memory entry of kind `verified` under the Brain scope: title is the user question that led to the reply, body is the reply, grounding is the transcript reference, verbatim quote is the reply. Pressing again removes it. This is the only thing that counts as a verified outcome in this iteration: a person said so. Nothing is written to the Knowledge layer, and no reusable answer is created here (that is a separate, explicit action in G9).

Changes from the review:

- `ChatMessageDto` gains three optional fields (additive): the entry id of the question the reply answers, the transcript reference (both set when the reply settles), and the id of the verified memory entry (set by "Worked", cleared by undo). The verified memory id on the message is the marker. `ReactAsync` is not used.
- The mark is removed when the question or the reply is edited or deleted.
- The action is not offered when the question is no longer in the thread's stored messages.
- The handler carries the existing person-only attribute, and this step writes no check of its own. "Worked" is not on the person-only list of DESIGN.md 6.6. The attribute refuses app callers and admits a loopback caller today; step E4b changes it to require the presence token, so this handler gets the presence check once E4b has landed (see Risks).
- The "Worked" control carries the person-only mark of step C-S1, which keeps the Assistant's screen tool (step C-A3) away from it. The mark is not the check.
- A person's press reaches the conversation through the chat screen, which is not declared an owner surface today. Step C-A1, in C wave 2, declares it one. Without that, the attribute as E4b leaves it would refuse the person's own press as a delegated call (see Risks).
- The verified entry shares its first grounding address with the episode of the same reply, and memory treats a later entry with the same address as replacing the earlier one (`software/intochat/memory/Internal/BrainMemory.cs:33-36`). A spec pins the result: one entry per reply in recall while marked, the episode back after unmark.

**Reuse.** `ChatBubble.Actions` (`sdk/IntoChat.Sdk.UI/Controls/Display.cs:90`); the bubble build site (`software/intochat/chat/Internal/ChatScreen.cs:1298-1306`); `IMemory.RememberAsync` and `ForgetAsync` (`sdk/IntoChat.Sdk.Memory/IMemory.cs:103-104`); the transcript reference the conversation already builds (`software/intochat/chat/Internal/Conversation.cs:567-578`); the person-only attribute (`sdk/IntoChat/Contracts/AccessAttributes.cs:17`) as E4b leaves it; the person-only mark of C-S1; the Flutter bubble's layout of a non-empty actions list (`ui/lib/controls/display/ic_chat_bubble.dart:352-358`).

**Files.** `software/intochat/chat/Contracts/ChatTypes.cs:59-82`; `software/intochat/chat/Contracts/IConversation.cs` (one method to mark and unmark); `software/intochat/chat/Internal/Conversation.cs:563-590`; `software/intochat/chat/Internal/Conversation.CardsAndEdits.cs`; `software/intochat/chat/Internal/ChatScreen.cs`; the chat package's specs. No Flutter feature code.

**Done when.**

- Pressing "Worked" shows a verified state on the bubble that is still there after reopening the thread, and after a kernel restart on default desktop storage.
- `IMemory.ListAsync` with kind `verified` returns one entry whose title is the question and whose body is the reply, with the transcript reference.
- Pressing again removes the entry and the state.
- Editing or deleting the question or the reply removes both.
- A Reqnroll scenario in the chat specs covers mark, unmark and edit.
- The action is absent in shared rooms and on a reply whose question is no longer stored.
- A call to the handler from the Assistant's screen tool, and one from an app caller, are refused.
- With E4b landed: a call from a caller on the loopback address that does not hold the presence token (for example an agent on the MCP endpoint) is refused by the attribute, and a person's press in the app is admitted. This step is not reported done before this line holds.

**Size.** M (was S).

**Depends on.** G2a; C-A4 (the episode path and the transcript reference); C-A3 and C-S1 (the screen tool refuses a control that carries the person-only mark); E4b (M2), which makes the attribute require the presence token; C wave 2 landed, because workstream C owns `software/intochat/chat/Internal/ChatScreen.cs` (DESIGN.md 6.9) and because C-A1 in that wave declares the chat screen an owner surface; A6 for the restart check. B1 (M1): its Chat fixture shows whether the Flutter message bubble draws the actions slot on assistant replies. If it does not, B adds it in B7 (M2) and this step waits for B7. G2a is the last editor of the memory file in M2, so this step is at the tail of M2.

### G4. The knowledge neuron becomes the per-brain registry

**What.** Replace the write-only state with a small registry, stored under a **new persistent state name**. The old state is not read and its field ids are not reused.

| List | Fields |
| :--- | :--- |
| Pack draft | item id, kind (rule or note; "reusable answer" is added by G9), question if it has one, text, importance. No memory id and no transcript reference |
| Installed packs | key: signer key plus skill id. Scope key: the first 16 hex characters of a SHA-256 over both. Publisher name, version, digest, installed at, item counts, status (`applying`, `installed`, `removing`) |
| Trusted publishers | name, key, added at, revoked flag |
| Pending imports | digest, the content id of the bundle bytes in the file-backed content store, received at. Dropped on confirm, on cancel, and on activation if left over |
| One switch | "Use installed knowledge" (default on) |

`IKnowledge` gets a narrow API for exactly these. Trusting a publisher, recording an install and changing the switch are refused for app callers and agent tools.

The only text that enters this neuron is text the owner edited for sharing.

The registry is grain state and pending bundle bytes are in the content store, so both are inside the archive step A12 writes (DESIGN.md 6.12). This step adds nothing to the backup.

**Reuse.** The existing `knowledge.graph` neuron, its storage and its package (`software/intochat/knowledge/Internal/KnowledgeGraph.cs:20-25`; `software/intochat/knowledge/KnowledgeSoftware.cs`); the content store (`os/IntoChat.Kernel/Hosting/RuntimeHostExtensions.cs:262-264`, contract in `sdk/IntoChat.Sdk.Storage/Cas/IFastCdcInformationStore.cs:73`).

**Files.** `sdk/IntoChat.Sdk.AI/Knowledge/IKnowledge.cs`; `software/intochat/knowledge/Internal/KnowledgeGraph.cs`; `software/intochat/knowledge/Contracts/KnowledgeOptions.cs`; `software/intochat/knowledge/Specs/knowledge.feature` and its steps.

**Done when.** `software/intochat/knowledge/Specs/knowledge.feature` has scenarios for:

- add, edit and remove a draft item;
- trust and revoke a publisher;
- begin an install (row is `applying`), complete it (row is `installed`), remove it;
- two publishers with the same name, different keys and the same skill id get two rows and two different scope keys;
- a row left `applying` or `removing` is reported for repair on activation;
- a pending import left over is gone after activation;
- every list reads back unchanged after the grain is deactivated and reactivated, and after a kernel restart on default desktop storage;
- a home that still holds the old state starts with empty lists and no error.

**Size.** M.

**Depends on.** G1 part A. A6 for the restart check.

### G4a. Take the marketplace write methods off the shareable surface

Added because of the review. It must land **before step E5 merges**, and E5 lists it under its "Depends on".

**What.** Today every `IMarketplace` method is shareable and public, including `Upsert`, `Remove`, `UpsertSkill`, `RemoveSkill`, `UpsertSource` and `UpsertPublicProfile`. Step E5 keeps the envelope route mapped, admitted only under the internal `mesh.envelope` scope that an own device holds (DESIGN.md 6.4). A shareable write method would then be callable from another kernel. Calls between two people's brains are not in this iteration, but the surface must not offer a catalog write to any other kernel. Move the write methods out of the shareable contract (a second, non-shareable contract on the same grain, or another split with the same effect), so the cross-brain wall refuses them. Read methods stay.

What the code shows today: the sender never routes a system-brain call to another kernel (`os/IntoChat.OS/Bus/Relay/BrainRelayTransportHosting.cs:115`). Whether an incoming envelope addressed to the system brain is refused was not read. This step does not rely on it.

**Reuse.** The wall's rule (`os/IntoChat.OS/Access/AccessGate.cs:50-63`); the existing write guard (`software/intochat/marketplace/Runtime/Workspace/Marketplace/MarketplaceWriteGuard.cs`).

**Files.** `software/intochat/marketplace/Contracts/Marketplace/IMarketplace.cs:19-56`; `software/intochat/marketplace/Runtime/Workspace/Marketplace/MarketplaceCatalog.cs`; `software/intochat/marketplace/Runtime/Workspace/Marketplace/MarketplaceView.cs:90-96`; `software/intochat/marketplace/Runtime/Workspace/Marketplace/MarketplaceSkillEndpoints.cs:54`; one spec in the marketplace package.

**Done when.**

- A spec calls each write method with a caller from a foreign brain and gets the cross-brain refusal.
- The same calls from the owner's brain behave as before.
- A test lists the methods of every shareable contract in the marketplace package and fails if one is not read-only.

**Size.** S.

**Depends on.** D11 landed (same folder). Nothing else.

### G5. Sign with the brain's lasting publisher key; no more throwaway keys

Changed to obey DESIGN.md 6.2. The workstream design kept a separate key per brain in the vault; the merged draft then tied the key to the device. Both are gone.

**What.**

- Bundles are signed by the **publisher key** that step E2 creates. It is an Ed25519 seed, because the bundle signature format is Ed25519. E2 keeps it as its own record in the key store (DESIGN.md 6.2): one folder of custody-wrapped, owner-only records, in which the device signing key (P-256), the Iroh seed and the brain key are separate records. It belongs to the brain, that is to the person, not to the device. Its public key is named on the signed device card, so a paired peer learns it through pairing and not from a file.
- **This step creates no key and writes no key record.** E2 is in M1 and this step is in M4, so the key exists before the first export. If the publisher key record is missing or cannot be opened, signing fails with a clear error.
- The publisher key record is inside the backup archive; the device signing key, the Iroh seed and the peer store are not (DESIGN.md 6.12). A restore therefore brings the archive's publisher with it, in both of its cases. Into an empty home, the machine becomes a new device, pairs again and signs as the archive's publisher. Over a home that holds data, after the person-only confirmation, the machine keeps its own device identity and pairings, and the publisher key record comes from the archive with the rest of the brain's data. Restore is the offline command of step A12; nothing in this workstream starts one. A fresh home that is not a restore is a new brain with its own publisher key (DESIGN.md 6.2 gives each new home its own brain id); nothing in this iteration copies a publisher key between two live homes.
- The publisher name is a slug of the display name E2 asks for once (DESIGN.md 6.2). It is a label. Trust is by key.
- The seed is read through the key store interface E2 adds, unwrapped only inside the signer in the marketplace package, for one signature, and then zeroed. If E2 offers a sign call for the publisher key in place of the seed, this step uses that call and never holds the seed. The seed is never in grain state and this workstream never sends it anywhere.
- Delete the random-key signing in the CLI and in the shipped-skill packager. Shipped in-tree skills become unsigned; the catalog already accepts them (`software/intochat/marketplace/Runtime/Workspace/Marketplace/MarketplaceCatalog.cs:101`). `skill pack` with no key writes an unsigned bundle and says so.
- Delete the CLI expertise export stub and its `--home`, `--brain` and `--master-key` options. A brain's knowledge is exported from inside the running kernel.
- `skill verify` requires feature files only when the bundle has scripts. Today it always requires them (`software/intochat/marketplace/Runtime/Workspace/Marketplace/SkillCliVerification.cs:85`), which would refuse every text-only bundle. No `--trust` option is added (cut by the review); specs call the verifier directly.
- The digest moves to `skill-v2` with length-prefixed fields, **before** the first lasting key signs anything. Import accepts only `skill-v2` for signed bundles. Unsigned entries already stored in a catalog are digested again on load.
- The publisher name and key fingerprint are made readable to the Marketplace screen (G6 shows them).

**Reuse.** `SkillBundleSigning.SignBundle` (`software/intochat/marketplace/Runtime/Workspace/Marketplace/SkillBundleSigning.cs:39-59`); the key store interface E2 adds in `sdk/IntoChat.Sdk.Secrets`, with the publisher key record E2 put behind it (the marketplace package already references that project, `software/intochat/marketplace/IntoChat.Software.Marketplace.csproj:40`); the custody sealer behind that store (`sdk/IntoChat.Sdk.Secrets/IPayloadEnvelopeSealer.cs:3-7`, `os/IntoChat.OS/Custody/Host/Custody/MasterKeyCustody.cs:12-38`); `InMemorySkillSignerTrustStore.ForSinglePublisherKey` (`software/intochat/marketplace/Runtime/Workspace/Marketplace/SkillSignerTrustStore.cs:20`).

**Files.** `software/intochat/marketplace/Runtime/Workspace/Marketplace/SkillBundleSigning.cs:19-59`; `software/intochat/marketplace/Runtime/Workspace/Marketplace/SkillCliVerification.cs:18-28`, `:73-74`, `:85`; `software/intochat/marketplace/Runtime/Workspace/Marketplace/SkillCliBootstrap.cs:38`, `:52-70`, `:157-160`, `:217-227`; `software/intochat/marketplace/Runtime/Workspace/Agents/SkillDirectoryPackager.cs:147-161`; `sdk/IntoChat.Sdk.Sandbox/Marketplace/SoftwareSkillPackage.cs:185-250`; `software/intochat/marketplace/Specs/SkillBundleSigningTrustFacts.cs`.

**Done when.**

- Two signatures from the same install, with a kernel restart between them on default desktop storage, carry the same signer public key.
- A spec shows a screen handler started by a person gets a signature after a kernel restart (it is not refused by the access filter).
- With the publisher key record present and the custody root changed, signing fails with a clear error, and no new key is made.
- A bundle signed by this install's publisher key verifies against a store that trusts that key and fails against an empty store.
- The signer public key in a signed bundle equals the publisher key named on this install's device card.
- The verifier accepts a text-only bundle with no feature files, and refuses a bundle with scripts and no feature files.
- Two bundles whose fields differ only in where a `:` or `|` falls have different digests.
- `skill pack` with no key prints that the output is unsigned.
- A repository search finds `GenerateRandomKeyPair` in no signing path: only in tests and, if E2 uses it, in E2's key creation.

**Size.** M.

**Depends on.** G4. E2 (M1): the publisher key as its own record in the key store, the key store interface, and the publisher public key on the device card. A6 for the restart check.

### G6. Export: pack draft to one scanned, signed file

Changed by the review: the export moved out of the Memory screen.

**What.**

- **Memory screen, after D9 has bound it:** add a "Verified" filter chip (fed by `ListAsync`), and on a verified item one action, "Add to pack draft". It sends a copy of the question and answer to `IKnowledge`. That is all this workstream adds to the memory package.
- **Marketplace screen, new "My pack" tab:** the list of draft items. Each can be edited (text, and kind: rule or note; a verified pair arrives as a note with its question as the title) or removed. Name and version fields. "Export pack". The tab shows the publisher name and key fingerprint.
- **Export:** build the bundle (rules to `OwnerRules`, notes to `Expertise.Zettels`; scripts, heads, weight blobs and feature files empty; certificate numbers zero, no invented pass rates). Run the scanner on every field. Show each finding beside its item, with the text editable in place. Any finding blocks the export. Sign with this install's publisher key (G5). Hand the bytes to B13's save-file control.
- The tab says in plain words that the scan is a pattern check and that the owner's own read-through is the real control.
- The export handler carries the existing person-only attribute, and this step writes no check of its own. Exporting a pack is not on the person-only list of DESIGN.md 6.6. The attribute refuses app callers and admits a loopback caller today; step E4b changes it to require the presence token, so this handler gets the presence check once E4b has landed (see Risks). The Marketplace screen is declared an owner surface (`software/intochat/marketplace/Internal/MarketplaceScreen.cs:121`), unlike the chat screen (see G3).
- The "Export pack" control carries the person-only mark of step C-S1, which keeps the Assistant's screen tool (step C-A3) away from it. The mark is not the check.
- The file is saved only through B13's dialog, which opens where a person pressed the control.

**Reuse.** `SoftwareSkillPackage` and its digest; `BundlePrivacyAndSafetyScanner.Scan` with feature files not required (`software/intochat/marketplace/Runtime/Workspace/Marketplace/BundlePrivacyAndSafetyScanner.cs:9-13`); `BundleSafetyRules.ScanText` (`software/intochat/marketplace/Runtime/Workspace/Marketplace/BundleSafetyRules.cs:25-44`); `SkillBundleSigning.SignBundle`; the Memory screen's filter chips and inspector as D9 leaves them (`software/intochat/memory/Internal/BrainMemoryScreen.cs:162-172`, `:217-223`); the Marketplace tab bar (`software/intochat/marketplace/Internal/MarketplaceScreen.cs:189-196`); B13's control.

**Files.** `software/intochat/memory/Internal/BrainMemoryScreen.cs` (one chip, one action); `software/intochat/marketplace/Internal/MarketplaceScreen.cs` (the "My pack" tab); one new exporter class beside `software/intochat/marketplace/Runtime/Workspace/Marketplace/SkillBundleSigning.cs`; specs in the memory and marketplace packages.

**Done when.**

- On one install: mark an answer "Worked", open Memory, filter "Verified", add it to the draft, open Marketplace, "My pack", edit it, export. A spec shows the verifier accepts the resulting bytes when this install's publisher key is trusted.
- A draft item that contains an email address, a home folder path or the marker `User: ` is refused. The screen names the item and shows the finding beside it. After the text is edited the export goes through.
- The exported JSON holds no memory ids, no transcript references and no text that was not in the draft.
- The exported bundle has no scripts, heads or weight blobs, and its certificate numbers are zero.
- The fingerprint on the tab equals the signer key in the exported file.
- The export handler refuses the Assistant's screen tool and an app caller. It also refuses a caller on the loopback address that does not hold the presence token (for example an agent on the MCP endpoint); that refusal comes from the attribute as E4b leaves it. A person's press in the app is admitted.
- The memory package still references no other package (the architecture ceiling stays 0).
- A person saves the file through the native dialog on macOS. On Linux the behaviour is what B13 defines. A client attached to a kernel on another machine is not supported in this iteration and is not part of this proof.

**Size.** L (was M).

**Depends on.** G2a, G3, G4, G5; D9 (the Memory screen bound); D11 (the Marketplace screen cleaned; from this step on this workstream owns `software/intochat/marketplace/Internal/MarketplaceScreen.cs`, DESIGN.md 6.9); B13; C-A3 and C-S1 (the mark); E4b (M2), which makes the attribute require the presence token; A6. Do not start before A6 has landed: without saved state the draft and the verified items would not survive a restart.

### G7. Import by file: verify against the owner's trust list, apply, list, remove

**What.** In the Marketplace screen, "Install from file" through B13's pick-file control. D11 stops rendering the "Install by Link" button and sheet and leaves its handler in place; this step deletes that handler and the sheet code.

Pipeline, in order:

1. Size cap of 1 MiB. Parse. Digest check (`skill-v2`).
2. Refuse a bundle that holds scripts, compiled heads or weight blobs. Refuse more than 200 items.
3. Scan.
4. Verify the signature against a trust store built from configuration plus the registry's trusted publishers.
5. Stage the bundle as a pending import, by digest. The screen state holds only the digest, never the item text (screen state is saved per brain and pushed to every attached client, `software/intochat/marketplace/Internal/MarketplaceScreen.cs:123-124`).
6. Consent dialog: publisher name, key fingerprint, and the full text of every item. For an unknown signer the button is "Trust this publisher and install". If the name is already trusted with a different key, the dialog says so in plain words. Cancel changes nothing.
7. Apply: write the registry row as `applying`; write all rules and notes in one `RememberManyAsync` under the pack's scope, with the verbatim quote set to the item's own text; mark the row `installed`.

Other rules:

- **Repair.** On activation, a row left `applying` or `removing` is rolled back: forget the scope, drop the row.
- **Remove.** `ForgetScopeAsync` for the pack's scope, then drop the row. Removing twice is not an error.
- **Update.** A higher version from the same signer key replaces that pack's scope after a new consent. A lower or equal version is refused unless the owner confirms a second time. A bundle with the same skill id from a different key is a different pack; it never replaces.
- **Revoke.** Revoking a publisher stops its packs being read into prompts at once (G8) and offers to remove them in the same action.
- **Owner present (DESIGN.md 6.6).** Consenting to a bundle import is on the person-only list. The consent, trust and install handlers call the one check step E4b builds, in the handler: the caller must hold the kernel's presence token. That call is the person-only check. The existing person-only attribute stays on them as well. It admits a loopback caller today, because a process on the loopback address is given a person's identity (`os/IntoChat.OS/Custody/Identity/Edge/EdgeProofs.cs:59-73`); E4b changes it to require the token, and these handlers do not rely on it either way. The consent, trust and install controls carry the person-only mark of step C-S1, which only keeps the Assistant's screen tool away. This step builds no check of its own.
- The "Installed" tab lists each pack with publisher, fingerprint, version, item counts, date and "Remove", and the trusted publishers with "Revoke". It also holds the "Use installed knowledge" switch.
- Remove the texts "Installed & verified." and "Signed package from" where nothing was verified, if D11 has not.

**Reuse.** `SkillBundleHttpValidator.DeserializeAndVerify` (`software/intochat/marketplace/Runtime/Workspace/Marketplace/SkillBundleHttpValidator.cs:24`); `BundlePrivacyAndSafetyScanner`; `SkillBundleSigning.VerifyBundleSignature` (`software/intochat/marketplace/Runtime/Workspace/Marketplace/SkillBundleSigning.cs:61`); `InMemorySkillSignerTrustStore.FromConfiguration` and `TrustPublisherKey` (`software/intochat/marketplace/Runtime/Workspace/Marketplace/SkillSignerTrustStore.cs:27`, `:67`; configured at `software/intochat/marketplace/Software.cs:84-85`); the screen's consent, installed-tab and uninstall-with-undo flows (`software/intochat/marketplace/Internal/MarketplaceScreen.cs:218-258`, `:322-335`); `MemoryScope.Pack` with the derived scope key; G2a's methods; G4's registry.

**Files.** `software/intochat/marketplace/Internal/MarketplaceScreen.cs:103-113`, `:189-267`, `:519-562`, `:615-711`; `software/intochat/marketplace/Runtime/Workspace/Marketplace/` (one importer class); `software/intochat/marketplace/Runtime/Workspace/Marketplace/SkillSignerTrustStore.cs`; specs in the marketplace package.

**Done when.** Specs show:

- A bundle with one changed byte is rejected and nothing is written.
- An unknown signer is rejected until trusted. After cancel there is no memory entry, no registry row and no pending import.
- A bundle with a script, a compiled head or a weight blob is rejected. A bundle over 1 MiB or over 200 items is rejected.
- A name already trusted with a different key makes the dialog say so.
- After install, `ListAsync` in the pack's scope returns exactly the bundle's items, and still does after a kernel restart on default desktop storage.
- After "Remove" it returns none and the "Installed" tab no longer lists the pack. A second remove is not an error.
- A lower or equal version is refused without the second confirmation.
- Two publishers with the same name and different keys install as two packs with two scopes; removing one leaves the other.
- After "Revoke" the same publisher's next bundle is rejected and the dialog offers to remove its installed packs.
- With a failure injected between the memory write and the final registry write, the next activation leaves the pack either fully installed or fully absent.
- The saved screen state holds no item text.
- The consent, trust and install handlers refuse the Assistant's screen tool, an app caller, and a caller on the loopback address that does not hold the presence token (for example an agent on the MCP endpoint). The refusal comes from step E4b's check.
- A repository search finds no "Install by Link" modal, no "Installed & verified." and no "Signed package from".
- A person picks a file through the native dialog on macOS and sees the pack on the "Installed" tab.

**Size.** L (was M).

**Depends on.** G2a, G4, G5; E4b (the person-only check, M2); B13; D11 landed first (same screen); C-A3 and C-S1 (the mark); A6.

### G8. The Assistant's next turn really uses installed knowledge

**What.** Writing into a pack scope is not enough: a Brain-scope caller cannot read it. The owner assistant's turn reads pack scopes through an **explicit parameter**, not by widening what the Brain scope may read.

- The context provider asks the registry for the readable pack scopes: status `installed`, publisher not revoked, switch on.
- It makes a second, separate memory query over those scopes with its own small budget (default 4 hits, one option in the assistant's options) and a minimum score, so unrelated pack text is not put into every prompt. The owner's own memory keeps its existing budget.
- Pack text goes into its own block, apart from the owner's memory block. Each line names its source (publisher and pack), looked up in the registry by scope key.
- Pack rules never become always-on standing rules. The owner's own standing rules stay always-on as today.
- Agent-scoped callers and the outside memory tools do not see pack scopes.
- Shared rooms are unchanged: they get no memory at all.

**Reuse.** `BrainMemory.SearchAsync` (`software/intochat/memory/Internal/BrainMemory.cs:87-130`); the read rule that keeps pack rules out of the standing list (`:194-197`, `:324-336`); `MemoryHit.ScopeKey` (`sdk/IntoChat.Sdk.Memory/IMemory.cs:41-49`); the existing authority check (`software/intochat/assistant/Internal/Context/MemoryContextProvider.cs:41`); G4's registry.

**Files.** `sdk/IntoChat.Sdk.Memory/IMemory.cs` (one query method over named scopes); `software/intochat/memory/Internal/BrainMemory.cs`; `software/intochat/assistant/Internal/Context/MemoryContextProvider.cs:86-110`; `software/intochat/assistant/Contracts/AssistantOptions.cs`.

**Done when.** An integration test with a fake chat client that records its instructions shows:

- before import the rule text is absent;
- after import it is present, in its own block, with its source label;
- after a kernel restart on default desktop storage it is still present;
- for an unrelated question no pack text is present;
- with the switch off it is absent; after "Revoke" it is absent; after "Remove" it is absent;
- no turn carries more pack hits than the budget;
- in a shared-room turn it is never present;
- an agent-scoped memory search and the outside memory tools return no pack-scope entry.

**Size.** S. It stays S only because the pack query is separate.

**Depends on.** G7. C-A5 (the stable fallback embedding) and A8 (the index rebuilt from the ledger after a restart); without both the after-restart check cannot hold. This step edits `software/intochat/assistant/Internal/Context/MemoryContextProvider.cs` in workstream C's lane, after C wave 2, reviewed by C's lane.

### G9. Optional and last: the fast path, narrow, real, labelled

Optional (DESIGN.md decision 7). It is built only if time remains after G10, and no other step outside G12 depends on it. The stub it once extended is gone (G1 part C), so this step adds a real gate, its contract and its call site. It does not revive the stub. It keeps every guard from the review.

**What.**

- **Table.** A gate neuron in the knowledge package keeps a table of reusable answers under a new state name. The stub's state name and its field ids are not reused. A row: id, agent handle, hash of the normalised question, answer text, source (own, or the pack's registry key), shipped weight, local delta, created at, expires at.
- **Own reusable answers.** Created only by a separate, explicit action, "Reuse this exact answer", on a reply already marked "Worked". It is offered only when the reply has no tool calls and its question was the first user message of its thread. The handler carries the existing person-only attribute, as "Worked" does. "Worked" alone never creates one.
- **Shared reusable answers.** In "My pack" an own reusable answer can be added to the draft as kind "reusable answer". In the bundle it is a tied pair of notes (question, answer) with the quality score as its shipped weight. On import the consent dialog marks such items: "will be answered without a model when you ask exactly this". They are written to the gate, and to pack memory as notes.
- **Checks before the gate, in the pipeline.** The gate is called only when all of these hold: the turn is owner-trusted; it has a real conversation id; no system directive; no response schema; no attachments; the prompt is the first user message of its thread; the bypass flag is not set. `AgentTurnRequested` gains two optional fields for "opens the thread" and "bypass reusable answers".
- **Match.** Exact match on the hash of the normalised question (lower case, trimmed, whitespace collapsed, at least 12 characters) together with the agent handle. The weight (shipped plus local delta, clamped) must be at or above a threshold. The threshold is one option this step adds under the knowledge package's configuration; the old assistant option went in G1. Not expired. For a pack's answer: the pack is installed, its publisher is not revoked, the switch is on.
- **Expiry.** Each row expires. Default 90 days from creation or import, one option under the knowledge package's configuration.
- **Reply and label.** The gate answers with a small record of typed fields (matched or not, answer, source). No answer text is carried in a free-text reason. The model id of such a reply is `recipe/<source>`, so the bubble's existing model label shows where the answer came from.
- **"Ask the model instead".** One action on such a bubble. It reruns the same user entry with the bypass flag, replaces the reply, and sets that row's local delta to -2, so it stops firing on this install. A rerun path is new: today only "retry a failed send" exists (`software/intochat/chat/Internal/ChatScreen.cs:365-381`).
- The per-pack count of fast answers on the "Installed" tab is cut.

**Reuse.** The place in the pipeline where the stub call stood before G1, ahead of provider resolution (`software/intochat/assistant/Internal/TurnPipeline.cs`, at `:93` in the commit this file was read at); the neuron and storage pattern of the knowledge package (`software/intochat/knowledge/Internal/KnowledgeGraph.cs:20-25`); `ChatBubble.ModelLabel` and `Actions`; `ChatMessageDto.ToolCalls` (`software/intochat/chat/Contracts/ChatTypes.cs:74`); the "Use installed knowledge" switch and the registry from G4.

**Files.** A new gate neuron in `software/intochat/knowledge/Internal/` and its contract in `sdk/IntoChat.Sdk.AI/Knowledge/`; `software/intochat/knowledge/Contracts/KnowledgeOptions.cs` (threshold, expiry); `sdk/IntoChat.Sdk.AI/Agents/AiAgentContracts.cs:137-148`; `software/intochat/assistant/Internal/TurnPipeline.cs` and the callers that hand the pipeline its peers; a new fact file in `software/intochat/assistant/Specs/`; `software/intochat/chat/Internal/ChatScreen.cs`; `software/intochat/chat/Contracts/IConversation.cs`; `software/intochat/chat/Internal/Conversation.cs`; the "My pack" tab and the importer from G6 and G7.

**Done when.** Tests show:

- An exact repeat of a question with an own reusable answer, sent as the first message of a new owner thread, returns the stored answer with zero chat-client calls and a model id that starts with `recipe/`.
- A differently worded question calls the model.
- The same exact question sent as a second message in a thread calls the model.
- A turn with a system directive, a response schema, an attachment or no real conversation id never reaches the gate. The title and note-summary paths are covered.
- A shared-room turn never takes the fast path.
- "Reuse this exact answer" is not offered on a reply with tool calls, or on a reply not marked "Worked".
- After "Ask the model instead" the same question calls the model, and still does after a kernel restart.
- An expired row calls the model.
- An imported reusable answer fires only after consent, and stops after "Remove", after "Revoke" and with the switch off.
- With no row in the table, every turn reaches the chat client exactly as it does after G1.
- G10's scenario and script gain the fast-path lines: B asking the same question as a thread opener gets the stored answer with no model call, and a model call again after removal.
- A person reads the label on the bubble in the app.

**Size.** L (was M).

**Depends on.** G3, G7, G8, G10; C wave 2 landed; owner decision 7 (whether it is built at all). It edits files in workstream C's lane (pipeline, chat screen); the edits are agreed with C and reviewed by C's lane.

### G10. Proof between two installs, by file

**What.**

- **Automated.** One Reqnroll scenario in the multi-package integration host, with chat, assistant, memory, knowledge and marketplace loaded, and two brains with different brain ids and different publisher keys. Only the bundle bytes pass between them. A marks an answer "Worked", drafts it, exports. B imports and trusts. B's related question has the rule in its prompt with the source label. B removes the pack and the rule is gone. The scenario first shows that B's memory holds nothing of A's before the import. This step does not wait for G9; if G9 is built, G9 adds its own lines to this scenario and to the script.
- **By a person.** A ten-line script in `docs/guides` for two Macs. The file moves by AirDrop or a shared folder. The script uses a rule with an unmistakable effect on the answer. It includes quitting and reopening the app on the second Mac between import and the question. The owner names who runs it. The result is recorded in the pull request.

Two brains in one process do not prove two installs: they share the process. The script on two Macs is the real proof.

**Reuse.** The integration project (`tests/IntoChat.Tests.Integration/`) and the multi-package host DESIGN.md section 12 names; the fake chat client the assistant specs already use. `SoftwareTestHarness` hosts one package (`sdk/IntoChat.Testing/SoftwareTestHarness.cs:27`) and cannot host this scenario.

**Files.** `tests/IntoChat.Tests.Integration/` (a new Knowledge folder); `docs/guides/` (the script).

**Done when.**

- The scenario is green in CI.
- One person following the script on two Macs sees the imported rule take effect in the second Mac's answer. It still holds after the app is quit and reopened. It is gone after "Remove".

**Size.** S if the multi-package host from workstream C exists by then; M if this step has to add the knowledge and marketplace packages to it.

**Depends on.** G6, G7, G8. A6 for the manual run.

### G11. Optional, stage 2: the shelf between paired devices, and on the cluster's kernel

Optional, and first on the cut list (DESIGN.md section 9). Changed by the review and by DESIGN.md 6.2, 6.3, 6.4 and 6.6. The workstream design listed and fetched through `IMarketplace`. That cannot work: the catalog lives in the system brain, which never leaves the kernel, and its write methods are shareable.

**What.**

- **The shelf.** A per-brain shelf in the marketplace package. The index is grain state. Bundle bytes go to the file-backed content store. `MarketplaceBlobStore` is moved onto that store and its static dictionary is deleted, so the catalog's own bytes also survive a restart. Each bundle is at most 1 MiB. The shelf has a total cap (default 64 bundles), set under `IntoChatOS:Software:intochat:marketplace`. Index and bytes are inside the archive step A12 writes (DESIGN.md 6.12).
- **The contract.** Small and read-only: `List` (skill id, publisher, key fingerprint, version, title, item counts, digest, size) and `Fetch` (by digest). It has no write method. It is served to paired peers over workstream E's tunnel as two read routes that declare the `knowledge.read` scope with step E4's route metadata (DESIGN.md 6.4). No other route of this step declares a scope, so E4's default deny refuses every other tunnel request. E4 counts these reads per device per minute, as it does every tunnel request, with the limit taken from the scope. The shelf registers with E8 that it enforces the scope, so the toggle appears on the peer's row.
- **Putting a bundle on a desktop's shelf.** "Share with paired devices" on an exported pack in "My pack". The shelf accepts only a bundle signed by this install's own publisher key that passes the text-only rule and the scan. Publishing to a shelf is on the person-only list (DESIGN.md 6.6): the handler calls step E4b's check. The control carries the person-only mark of step C-S1, which only keeps the Assistant's screen tool away.
- **Reading a peer's shelf.** "From paired devices" in the Marketplace screen lists each paired peer from E's peer directory and its shelf. The read goes through step E4's client seam, which gives an HTTP handler for a device id; this step never sees an address or a port. "Install" fetches the bytes and runs **the same pipeline as a file** (G7), consent included. A peer that refuses shows "no permission". A peer that cannot be reached shows "not reachable". Neither shows an empty or an old list.
- **Trust from pairing, by kind of peer (DESIGN.md 6.2).** A peer's publisher key arrives on its device card at pairing and is kept in the peer record.
  - **Own device:** its publisher key is trusted.
  - **Another person:** the key is offered in the consent dialog at the first install, named as the key of that paired device.
  - **Shared box:** the box's own keys are never trusted as a publisher, and pairing with a box adds no trusted publisher. Each bundle on a box's shelf is judged by its own signer key against the desktop's trust list, exactly like a file.
- **The cluster's shelf: one way in.** The cluster runs one kernel, on the head box (DESIGN.md 6.13), and that kernel holds the shelf. A person publishes with a command run on the box by the kernel's operating-system user: the existing `skill publish <file>`. On the head box that user is the service user of step F18's unit. The unit sets the home and the setting, named by E4b, that makes the kernel write a presence file only that user can read. The command reads that file and sends the presence token, and the publish handler admits the call only through step E4b's check. **It is not a route trusted by address.** A caller on the loopback address without the token is refused, and so is any request that arrives by tunnel. The handler puts the bundle on the shelf instead of calling `IMarketplace.UpsertSkill`. The box keeps **no trust list**: its shelf checks the digest, the signature against the key inside the bundle, the text-only rule and the scan. Each desktop decides trust when it installs.
- **Reading the cluster's shelf.** A Mac reads it when its peer record on the box holds `knowledge.read`. On a box with no screen that scope is switched on with the peer commands of step E7a, run as the same service user.

**Reuse.** `IFastCdcInformationStore` (`sdk/IntoChat.Sdk.Storage/Cas/IFastCdcInformationStore.cs:73`, registered at `os/IntoChat.Kernel/Hosting/RuntimeHostExtensions.cs:262-264`); the module endpoint seam (`sdk/IntoChat.Sdk.Identity/Http/IHttpModule.cs:20`, used at `software/intochat/marketplace/Software.cs:111`); the publish route and its body limits (`software/intochat/marketplace/Runtime/Workspace/Marketplace/MarketplaceSkillEndpoints.cs:20-31`); the CLI publish command and its client, which can already send a bearer token (`software/intochat/marketplace/Runtime/Workspace/Marketplace/SkillCliBootstrap.cs:30`; `os/IntoChat.Kernel/Hosting/SkillCliCommand.cs:17-26`); `InMemorySkillSignerTrustStore.ForSinglePublisherKey` for the self-consistency check; G7's pipeline; from workstream E: the peer directory with the kind of peer and the publisher key (E2a, filled at pairing by E7), the tunnel seam and the scope metadata (E4), the person-only check (E4b), the scope and its registration (E8).

**Files.** `software/intochat/marketplace/Runtime/Workspace/Marketplace/MarketplaceBlobStore.cs:10-23`; a new shelf neuron and contract in the marketplace package; `software/intochat/marketplace/Runtime/Workspace/Marketplace/MarketplaceSkillEndpoints.cs` (the route's mapping, and its caller check at `:61-86`, which is replaced by E4b's check); `software/intochat/marketplace/Software.cs:110-111`; `software/intochat/marketplace/Internal/MarketplaceScreen.cs`. The scope constant itself is added by workstream E.

**Done when.**

- A two-process test on E's two-kernel harness: A puts a pack on its shelf; B, paired and holding `knowledge.read`, lists it and fetches it; the bytes are equal; the install goes through G7 with one consent.
- B without the scope is refused, and B's screen state for that peer says "no permission". After A switches the scope off or revokes B, B's next refresh says "no permission" and does not show the old list.
- A test lists the shelf's routes and contract methods and finds only the two reads.
- The publish route refuses a request that arrives by tunnel, and refuses a request from the loopback address that carries no presence token. The same request with the presence token is admitted. No code in this step reads the caller's address to decide trust, and step E4a's list of address-trust sites loses its entry for the publish handler.
- "Share with paired devices" refuses the Assistant's screen tool, an app caller, and a loopback caller without the presence token.
- A peer record of the kind "shared box" adds no trusted publisher: a bundle fetched from its shelf and signed by a key the desktop does not trust shows the "Trust this publisher and install" dialog, also when the signer is the box's own publisher key.
- A bundle over 1 MiB, and a put over the shelf's cap, are refused with a clear message.
- After a kernel restart on default storage, A's shelf still lists the pack.
- A repository search finds no static dictionary in `MarketplaceBlobStore`.
- **Needs a person with two paired machines on one LAN:** A shares a pack; B sees it under "From paired devices" after a refresh and installs it with one consent and no file.
- **Needs a person with shell access to the cluster's head box:** a bundle published on the box by the command is listed on a paired Mac that holds `knowledge.read` there, is still there after the box's kernel service restarts, and installs on a second Mac.

**Size.** L (was M).

**Depends on.** G4a, G7. From workstream E: E2 (the publisher key and its public half on the device card), E2a (the peer record), E3a (the two-kernel harness), E4 (the tunnel seam, scope metadata and default deny), E4b (the person-only check), E7 (pairing), E8 (`knowledge.read`, its registration and its toggle), and E7a for the cluster proof. A6 on the desktop and on the cluster's kernel (DESIGN.md 6.1). F18 for the cluster proof: the unit that runs the kernel on the head box as its service user, sets the home and the presence-file setting, and starts the kernel from the tarball that step A10 builds with the native mesh library inside. C-S1 for the mark on "Share with paired devices". Workstream E reviews the publish route, because E owns kernel HTTP security (DESIGN.md 6.9).

### G12. Optional, stage 2: pack updates through the merge engine

Optional, and on the cut list (DESIGN.md section 9). It is built only if G9 is built.

**What.** Give the framework's merge its first product caller, for the weights of reusable answers only.

- The knowledge package references the engine project. That is a reference, not an edit.
- When a higher version from the same signer key arrives for an installed pack, each reusable answer is turned into a weighted synapse **only for the merge call**: a made-up source and target for question and answer, base weight equal to the shipped weight, personal delta equal to this install's local delta, knowledge id equal to the pack's registry key. Merge with the `InhibitorySafetyWins` policy. Write the result back to the gate's table.
- The merge report (added, rebased, conflicts) is shown in the consent dialog in plain words, for example "2 new, 5 updated, 1 kept switched off by you".
- **Local veto is a personal delta of -2.** With a smaller negative delta a raised shipped weight could cross the threshold again, because the merge keeps the delta and replaces the base (`framework/src/DigitalBrain.Engine/Knowledge/KnowledgeMerger.cs:172-181`). At -2 the effective weight stays at -1.
- A pack can ship a negative weight to withdraw an answer on every install. Once the current weight is negative it always wins (`framework/src/DigitalBrain.Engine/Knowledge/KnowledgeMerger.cs:151-156`), so a publisher **cannot restore a withdrawn answer by update**. Restoring needs "Remove" and a fresh install. The dialog and the documents say so.
- Removal selects by the pack's knowledge id.
- Rules and notes are not merged. G7 replaces the pack's scope.
- Nothing routes by these weights. The corrections handed to A15 say so.

**Reuse.** `KnowledgeMerger.Merge`, `ExtractDiff`, `SelectForRemoval` and the report (`framework/src/DigitalBrain.Engine/Knowledge/KnowledgeMerger.cs:5-67`); `WeightedSynapse` (`framework/src/DigitalBrain.Engine/Synapses/WeightedSynapse.cs:5-45`); G9's table.

**Files.** `software/intochat/knowledge/IntoChat.Software.Knowledge.csproj` (one project reference); the gate neuron that G9 adds in `software/intochat/knowledge/Internal/` (G9 names the file; the stub file in that folder is deleted in G1 part C and is not brought back); `software/intochat/marketplace/Internal/MarketplaceScreen.cs` (consent text).

**Done when.** Specs show:

- B switches an answer off, installs version 2 that raises its shipped weight, and it stays off; the dialog says so.
- A version 2 that ships a negative weight stops the fast answer on an install that never touched it.
- "Withdraw, then restore": after version 2 negative, a version 3 positive leaves it off; after "Remove" and a fresh install of version 3 it is on.
- An update signed by a different key, or with a lower or equal version, is not merged.
- After uninstall no row with that pack's key remains.
- A repository search shows `KnowledgeMerger` called from code outside the framework and outside tests.
- The Native AOT publish of the kernel succeeds, and no file under `framework/src` changed.

**Size.** M.

**Depends on.** G9. If G9 is not built, this step is not built.

### G13. Hand the document corrections to step A15

Changed to obey DESIGN.md 6.9: workstream A edits the vision, AGENTS and ADR documents once, at the end. This step does not edit them.

**What.** Send A15 the list below, with final wording once it is known which of the optional steps G9, G11 and G12 were built and which were cut. In this workstream's own code this step only reads two things again. The first is the knowledge package's two description strings: G1 part A rewrote them, and they are corrected here if what was built differs from what they say, for example when G9 has added reusable answers. The second is the Marketplace pack card text that promises mounting, which is gone with G1 part B if approved. The strings and settings fields of the knowledge package belong to this workstream (G1 and this step); step D4 does not edit that package.

| Document | Claim today | Restate as |
| :--- | :--- | :--- |
| `VISION.md:17` | System 1 runs compiled weights, calibrated Venn heads and skill scripts in under 1 ms; the kernel is 11 files, 307 lines | An exact repeat of a question the owner marked reusable is answered from stored text with no model call, and labelled (only if G9 is built). The kernel is 13 files, 539 lines |
| `VISION.md:29` | Memory has a 384-D vector slab and syncs across a person's devices | Vectors are 256-D, local, never shared (`software/intochat/memory/Internal/PgVectorHybridStore.cs:22`). No sync between devices in this iteration |
| `VISION.md:30` | Knowledge is a signed synaptic topology with Venn heads in a pinned 384-D Procrustes gauge, shared through the Marketplace and Git sources | Signed text bundles (rules, notes, reusable answers) with one confidence number per reusable answer. They travel by file or between paired devices. No Git sources, no shared vector space |
| `docs/specs/digitalbrain-spec.md` sections 3 to 5 (from line 28) | Resonance, Venn-Abers calibration, closed-loop plasticity, four-layer memory | Move under a "Not built yet" heading. State what exists: exact-match reusable answers; the merge engine used for their weights; nothing routes by weights |
| `docs/research/general-intelligence.md` | Export of a verified expertise graph, install-time adaptation, first-turn transfer | "Not built yet", with what exists |
| `docs/research/benchmarks.md:13-15` | 5.3% to 100%, 12 of 12 on the first turn, 10 of 10 | A banner: the harness and raw results are not in this repository. Or remove the numbers (owner decision 6) |
| `docs/v2/memory-and-mesh.md:29-58` | Tier 0 is compiled skills in under 1 ms; packs are listed on the public plane | Tier 0 is exact-match reusable answers. Packs travel by file or between paired devices |
| `docs/v2/ecosystem-and-security.md` | Pack marketplace, reputation by EigenTrust | "Not built yet". Trust is a per-install list of publisher keys |
| `docs/adr/0001-frozen-digitalbrain-kernel.md:1`, `:11`, `:19` and `AGENTS.md:15` | 11 files, 307 lines; a ratchet test named `FrameworkArchitectureFacts` | 13 files, 539 lines. A search did not find that test; A15 confirms before editing |

The right-hand column is written for the case where the optional steps are built. Where one was cut, the line sent to A15 says so instead:

- G9 not built: nothing is answered without a model. The per-turn stub was removed (G1). Every "reusable answer" phrase and its confidence number are left out.
- G12 not built: the merge engine has no product caller. Every "merge engine used for their weights" phrase is left out.
- G11 not built: bundles travel by file only. Every "between paired devices" phrase is left out.

**Reuse.** As the checklist: the list of untrue claims in the assessment, kept outside the repository, and the list of claims that step D4 commits to the repository.

**Files.** `software/intochat/knowledge/KnowledgeSoftware.cs:44-45`; `software/intochat/knowledge/IntoChat.Software.Knowledge.csproj:6`; `software/intochat/marketplace/Internal/MarketplaceStoreCatalog.cs:661-680`. The documents themselves are A15's files.

**Done when.** A15 has this list with final wording. A repository search still finds no "Venn-Abers" and no "PortableKnowledgeGraph" in the knowledge package's two description strings, and the strings name nothing that was not built. The check that the documents use "Venn", "Procrustes", "384-D", "Turn 1" and "Pass@1" only under "Not built yet" or on the bannered page, and the owner's reading of `VISION.md` sections 1 and 2, are A15's "done when".

**Size.** S. The review sized the document work M; that work now sits in A15.

**Depends on.** G1 to G8 and G10 landed. It is known which of G9, G11 and G12 were built; none of them is waited for. Owner decision 6 for the benchmark line and the framework's size. A15 (M4) takes the list.

### G14. Optional, owner decision 6 only: the weight loss in the frozen hosted runtime

Not needed by any step above. DESIGN.md section 8 does not name it. Section 9 puts it on the cut list with G9, G11 and G12, and section 10, decision 6, asks the owner about it. It is placed in M4 here and is built only if the owner says yes to decision 6; it is then its own pull request, last. The review asked for it to leave this workstream and be filed as an issue. It is kept here only because DESIGN.md decision 6 and the cut list refer to it by number.

**What.** Its own pull request. When the hosted brain is handed the engine's weighted synapse, keep its base weight, personal delta, plastic flag and signal type, and put its knowledge id into the existing unused `Scope` field, instead of building a default edge (weight 1.0, matches every signal). Make the two wire encoders report real values. That also repairs the sandbox check that today lets a sandboxed app disconnect a synapse it does not own, which is the reason to do it.

The review's correction, which DESIGN.md decision 6 now states too: this is one framework file, two files outside it and a cluster test. It is not a five-line change.

**Reuse.** `SynapseEdge` already has every field needed, including `Scope` (`framework/src/DigitalBrain/SynapseTable.cs:6-14`). No new field.

**Files.** `framework/src/DigitalBrain.Runtime.Orleans/Topology/OrleansBrain.cs:26`; `os/IntoChat.OS/Bus/Edge/EdgeBrainWireCodec.cs:29-32`; `os/IntoChat.Kernel/Sandbox/SandboxEdgeBrainEndpoints.cs:158-173`.

**Done when.** A cluster test connects a weighted synapse with weight -1 and a named signal type through the gRPC edge, reads back -1 and that signal type, and shows it does not fire for other signals. A sandboxed app can no longer disconnect a synapse it does not own.

**Size.** S.

**Depends on.** Owner decision 6. It touches `framework/src`.

## Review findings and how each was resolved

### Problems

| # | Finding | Severity | What the design now does |
| :-- | :--- | :--- | :--- |
| 1 | No way for a C# screen to open a native file dialog or receive a picked file (G6, G7, G10) | Blocker | Owned by the new step B13 (DESIGN.md 6.9). G6 and G7 depend on B13 and no longer claim a dialog exists. B13 moves content and never a path, and a bundle is capped at 1 MiB. A client attached to a kernel on another machine is not supported in this iteration. The cheaper route through the Files app was not taken |
| 2 | The feature is spread over four packages, and packages may not reference each other | Blocker | Changed G6 and G7 as the review proposed: the Memory screen only adds a draft item through `IKnowledge`; draft review, export and import live in the Marketplace package |
| 3 | The publisher key cannot be stored in the vault as written | Major | Changed G5 for DESIGN.md 6.2: the publisher key is an Ed25519 key of the brain. Step E2 creates it, keeps it as its own record in the key store and names its public half on the device card; G5 only uses it. The vault is not used. G5 has a spec that a person-started handler gets a signature after a restart. "One key per brain" stands: the key goes with the brain into a backup and a restore, and the device signing key does not |
| 4 | `MemoryScope.Pack(packId)` throws for a real pack id; two publishers with one name would share a scope | Major | Changed G4: the registry is keyed by signer key plus skill id, and the scope key is derived from both. G4 and G7 have a spec with two publishers of the same name |
| 5 | Applying a pack is not one write; rules without a quote are refused; no transaction; the consent text has nowhere safe to live | Major | Added G2a (`RememberManyAsync`, `ForgetScopeAsync`). Changed G4 (status column, pending imports outside screen state) and G7 (quote set to the item text, cap of 200 items, repair on activation, idempotent remove) |
| 6 | Fixing the episode path switches on a stream that never ran and changes every owner prompt | Major | G2 is dropped for DESIGN.md 6.9. The whole fix list is handed to C-A4 and written under "Needs": failure isolation, body cap, minimum score, a limit on episodes in the prompt, one episode per call and none with other people on the call, a retention cap, and telling the owner |
| 7 | Recall is not a sound base for the "done when" lines: per-process hash, one index for all brains, a blank query returns nothing, the kind filter runs after the cut | Major | Added G2a (`ListAsync`; a spec that a Pack scope is keyed per brain). The brain id in the vector key and the stable hash are C-A5's, and the index rebuild after a restart is A8's (DESIGN.md 6.9). G8 queries pack scopes separately with their own budget. A kernel restart is in the "done when" of G7, G8 and G10 |
| 8 | The data "Worked" needs does not exist at press time, and the proposed marker cannot support undo | Major | Changed G3 to size M: three additive fields on the message, the question link recorded when the reply settles, unmark on edit or delete, `ReactAsync` dropped |
| 9 | The gate cannot tell an owner chat turn from anything else; a recipe keyed only by question text will answer wrongly and would hijack internal asks | Blocker | The stub call that caused it is removed in G1 part C (DESIGN.md decision 7), so no turn reaches a gate. G9, optional and last, is sized L with every guard: the pipeline checks before the gate, key includes the agent handle, a separate explicit "Reuse this exact answer" only for replies with no tool calls, an expiry, a bypass flag, a rerun path |
| 10 | Two of G12's three claims do not follow from the merger | Major | Changed G12: the local veto is a personal delta of -2; a "withdraw, then restore" spec and the note that restoring needs a reinstall; updates only from the same signer key with a higher version; conversion to a weighted synapse only at the merge call; documents to say nothing routes by these weights |
| 11 | The shelf over paired peers does not work as described, and the catalog is unsafe to expose | Blocker | Added G4a (write methods off the shareable surface, before E5; E5 lists it as a dependency). Changed G11 to size L: a small read-only shelf contract with `List` and `Fetch` under `knowledge.read`, a quota, no trust list on the box, and one way in on the cluster's kernel: a command that presents the presence token, checked by E4b. No route is trusted by address, and a shared box is never a trusted publisher |
| 12 | Trust on first use has three gaps: second key under a trusted name, older version over newer, revoke leaves packs active | Major | Changed G7 (the dialog names the clash; updates pin the signer key and refuse a lower or equal version without a second confirmation; revoke offers removal; consent is checked by E4b) and G8 (a revoked publisher's packs leave the prompt at once) |
| 13 | `skill verify` fails for a text-only bundle; the scanner will refuse many ordinary answers | Major | Changed G5 (feature files required only with scripts, with a test; `skill pack` with no key writes unsigned output and says so) and G6 (each finding shown beside its item, editable in place) |
| 14 | G1's deletion is wider than S and one cited range holds production code | Minor | Changed G1 to size M. `DefaultSources` is kept. The Resonance contracts go only with their callers, settled in owner decision 5. G4 uses a new state name |
| 15 | The loop's state sits in four stores and only one is durable by default | Major | A kernel restart on default desktop storage is in the "done when" of G3, G4, G5, G7 and G8. G6 does not start before A6 has landed |
| 16 | The named harness cannot host G10, and two brains in one process do not prove two installs | Minor | Changed G10: the multi-package integration host, only bundle bytes passed, the two-Mac script is the real proof and the owner names who runs it |
| 17 | Open points in G8: who else sees packs, and where the label comes from | Minor | Changed G8: packs are read only by the owner assistant's turn through an explicit parameter; the label comes from the registry by scope key; one switch turns installed knowledge off |
| 18 | G14 is not five lines and nothing in the product would use it | Minor | Partly accepted. G14 keeps its number because DESIGN.md decision 6 and the cut list name it. It is optional in M4, is not needed by any step, and states its real extent. The owner is told under "Decisions" |
| 19 | The digest ambiguity should be fixed now, before a lasting key signs anything | Minor | Changed G5: `skill-v2` digest with length-prefixed fields, before the first lasting signature |

### Missing steps

| # | Missing step | What the design now does |
| :-- | :--- | :--- |
| 1 | A generic pick-file and save-file control | Step B13 (DESIGN.md 6.9); G6 and G7 depend on it |
| 2 | A decision on where export and import code lives | Decided: the Marketplace package. Changed G6 and G7 |
| 3 | Memory API work: list, remember many, forget scope, body cap, minimum score, stable fallback embedding | Added G2a for the first three. Body cap and episode score go to C-A4; the stable embedding and the per-brain vector key are C-A5's; the graph delete that "forget scope" needs is D9's. G8 sets a minimum score for the pack query |
| 4 | An episode capture policy before the episode fix lands | Handed to C-A4 with G2 (DESIGN.md 6.9); listed under "Needs" |
| 5 | Pack identity rules | G4 (key and scope key), G7 (same name with a different key, signer pinning, version order) |
| 6 | Staging for a pending import and repair of a half-applied install or remove | G4 (pending imports, status column), G7 (repair on activation) |
| 7 | Catalog hardening before calls between kernels work | Added G4a (before E5). Quota, box owner and the trust-list question are settled in G11 |
| 8 | A kernel-restart check in "done when" | In G3, G4, G5, G7, G8 and G10 |
| 9 | One owner-facing switch that turns installed knowledge off in prompts | G4 stores it, G7 shows it on the "Installed" tab, G8 and G9 obey it |
| 10 | A way to see and back up the publisher key fingerprint | G5 exposes it, G6 shows it on "My pack". The publisher key is inside the archive step A12 writes; the device signing key, the Iroh seed and the peer store are not (DESIGN.md 6.12) |
| 11 | Named owners for the three screens | `software/intochat/chat/Internal/ChatScreen.cs`: workstream C. Memory screen: D binds, G adds afterwards. `software/intochat/marketplace/Internal/MarketplaceScreen.cs`: D11 first, then G from G6. All three are in DESIGN.md 6.9 |

### Oversized or unneeded

| Item | What the design now does |
| :--- | :--- |
| G9 and G12 together; stage 1 can show the loop without them | Accepted. G6, G7, G8 and G10 do not depend on G9, so the proof of the loop rests on the rule in the prompt alone. The stub call goes in G1. G9 and G12 are optional and last (DESIGN.md decision 7 and section 9). The reviewer's alternative (use the weights to rank pack notes) is put to the owner |
| G14 | See problem 18 |
| G11's second publish path | Cut. One way in on the cluster's kernel: a command run on the box that presents the presence token |
| The per-pack count of fast answers, and the "origin" field on trusted publishers | Cut from G9 and G4 |
| The `skill verify --trust` option | Cut from G5. Specs call the verifier directly |
| Renaming the `vector384` parameters | Cut from G13. The documents are corrected instead |

### Size corrections

| Step | Design | Now |
| :--- | :--- | :--- |
| G1 | S | M, with the stub removal (part C) added |
| G2 | S | Dropped; its M goes with C-A4 |
| G3 | S | M |
| G6 | M | L |
| G7 | M | L |
| G8 | S | S, because the pack query is separate |
| G9 | M | L, optional |
| G11 | M | L, optional |
| G13 | S | S here; the M of document work is in A15 |
| Overall | Stage 1 in three to four agent-weeks | Six to eight agent-weeks for stage 1, before waiting on A6, B13, C and D |

## Decisions for the owner

Each question maps to one of the twelve decisions in DESIGN.md section 10. Approving the design accepts the recommendations. Decisions 1, 2, 4 and 8 to 12 ask nothing of this workstream.

| # | Question | Options | Recommendation | DESIGN.md decision |
| :-- | :--- | :--- | :--- | :--- |
| 1 | May the placeholder and unimplemented knowledge code be deleted (G1 part B)? This includes the shipped skill scripts that call the Resonance contracts, which cannot be deleted without them | Delete all; delete all but the scripts and the contracts they call; delete none | Delete all. No code path calls any of it. Keep the scripts only if someone will port them soon | 5 |
| 2 | What counts as a verified outcome? | Only the owner pressing "Worked"; also automatic signals; every finished turn | Only the owner's press. A person has looked at the answer before it can be shared | 7 |
| 3 | The fast path. The per-turn stub call is removed in G1 whichever option is chosen | (a) Build the narrow fast path last, only if time remains (G9, size L), and merge its weights on update (G12). (b) Never build it; G9 and G12 are dropped. (c) The reviewer's alternative: no fast answers; use the shipped weight and a local veto to rank pack notes in recall | (a), as DESIGN.md recommends: drop the stub now, build the fast path only if time remains. Expect it to fire rarely. The proof of the loop does not need it | 7 |
| 4 | What does pairing imply for knowledge? | (a) Nothing is shared until each side switches on "share knowledge with this device". (b) Pairing lets the peer read the shelf and trusts its publisher key; installs still ask. (c) Packs from paired peers install by themselves | Follow the three kinds of peer in decision 3. An own device holds `knowledge.read` and its publisher key is trusted. A shared box is a shelf that a person's machine may read; it gets nothing from that person's brain and its keys are never a trusted publisher. Another person gets nothing until switched on, and their key is offered at the first install. Never (c): an installed rule is text the model will follow | 3 |
| 5 | May the frozen framework be touched for G14? | No; yes, as its own pull request | Yes, last, as its own pull request. It is one framework file, two files outside it and a test, as decision 6 states | 6 |
| 6 | The benchmark numbers with no harness in the repository | Mark them unverified with a banner; remove; bring the harness in | Mark them unverified now; bring the harness in if it exists somewhere | 6 |

Settled since the first draft, and no longer questions:

- **Who may put bundles on the cluster's shelf.** DESIGN.md 6.6: publishing to a shelf is a person-only action. On a box with no screen the person is whoever runs the command as the kernel's operating-system user and so holds the presence token (G11).
- **Whether the publisher is a device.** DESIGN.md 6.2: the publisher key belongs to the brain, that is to the person. Step E2 creates it; it goes into a backup and a restore with the brain (G5).

## Calls the designer made

- The single bundle format is `.intochatskill`. The other format is deleted, not bridged.
- Bundles are text only. No code crosses between installs through this path.
- A reusable answer travels as a tied pair of notes inside the existing signed fields, so the bundle's shape does not change. Only the digest's encoding changes (`skill-v2`).
- The line between private and installed knowledge is the existing Pack memory scope, with a scope key derived from signer key and skill id.
- The pack draft is a pure copy. It holds no memory id and no transcript reference. The workstream design also kept a local pointer to the source memory; the editor removed it so the layer rule has no exception.
- Chat does not call `IBrain.LearnAsync`. With no product synapses it would change nothing.
- Pack text reaches the prompt only as ranked hits, with its own budget of 4, in its own labelled block. The owner's own standing rules stay always-on as today.
- If the fast path is built (G9), it matches exact normalised text only, at least 12 characters, as the first message of an owner-trusted thread. No embeddings, no fuzzy match. A reusable answer expires after 90 days by default, and its model label is `recipe/<source>`.
- There is no Venn gate, so the old `system1/venn` label goes with the stub in G1.
- Certificate numbers in an exported bundle are zero. Shipped in-tree skills become unsigned instead of being signed with a key that is thrown away.
- The CLI no longer pretends to export a brain's expertise from files on disk.
- The publisher key is its own Ed25519 seed. It belongs to the brain, is kept as its own record in step E2's key store and is named on the device card (DESIGN.md 6.2). It is not the device's P-256 key and not the Iroh node key. The bundle signature format needs Ed25519, and a transport key should not sign content.
- Export and import screens live in the Marketplace package. The "Use installed knowledge" switch lives on its "Installed" tab and is stored in the registry, so this workstream adds nothing to the Settings package.
- "Worked" and export carry the existing person-only attribute, although they are not on the list in DESIGN.md 6.6. "Worked" is the definition of verified, and export is what the anti-goal about prompt text leaving the machine protects. Import consent and publishing to a shelf are on that list and call step E4b's presence check in the handler. Once E4b has changed the attribute so that it requires the presence token, "Worked" and export refuse a caller without it too, through the attribute. All four controls carry C-S1's mark, which is never the check.
- A shared box is a shelf, never a publisher. Pairing with one adds no trusted key.
- Peers read a shelf through a small read-only contract over the tunnel. `IMarketplace` is not used for it.
- A shelf holds files and checks them. It does not apply them and it keeps no trust list.
- No vector crosses installs, so no alignment between vector spaces is designed.
- Trust for a file is trust on first use with the fingerprint shown. The trust list is per brain, and revoking is local to each install.
- A knowledge bundle is capped at 1 MiB and 200 items.
- G13 is a hand-over to A15, not an edit.
- The dead mesh skill routes are deleted in G1, not in G11, so that the deletion does not depend on an optional step.
- The knowledge package's description strings are rewritten in G1 part A and only read again in G13. G1's own search would otherwise find the deleted type's name in them, and step D4 does not edit this package.

## Risks

- **A pack is a prompt-injection path.** An installed rule is text the model will follow. Controls: signature, a trust list the owner controls, a consent screen that shows every item, text-only bundles, a separate labelled block, a switch, nothing in shared rooms. This lowers the risk. It does not remove it.
- **The scanner is a pattern check.** It finds email addresses, home paths, key patterns and transcript markers. It will not find a name, a phone number or a client's detail in free text. It will also refuse ordinary answers that contain `User: ` or an example email. The owner's read-through is the real control, and the export tab must say so.
- **"Worked" and export rest on the attribute, and the attribute rests on E4b.** They are not on the person-only list of DESIGN.md 6.6 and call no check in the handler. Until E4b has landed, an agent on the loopback address is given a person's identity (`os/IntoChat.OS/Custody/Identity/Edge/EdgeProofs.cs:59-73`; the filter at `software/microsoft/orleans/Filters/SiloAccessCallFilter.cs:109` admits it) and could mark a reply or start an export. G3 and G6 therefore depend on E4b and are not reported done before it has landed. E4b also audits the attribute's current uses; the code shows it in eight places in four contract files (see "What is true today"). If that audit leaves any of them with today's meaning under a second form, G3 and G6 use the form that requires the presence token. The exported file is saved only through a dialog a person confirms, and a bundle reaches a peer only through the shelf, which is person-only.
- **If G9 is built, the fast path will fire rarely,** and a stored answer can go stale. The label, "Ask the model instead", the local veto, the expiry and a publisher's withdrawal are the remedies.
- **Durability.** Before A6 lands, grain state on a desktop is in memory. Verified answers, the draft, installed packs and the trust list would vanish at restart, while the publisher key record in the key store survives. Stage 1 must not be shown as finished before A6.
- **Recall after a restart.** Without C-A5's stable fallback embedding and A8's index rebuild, notes are found after a restart only by exact text. G8's restart check cannot hold until both land.
- **Losing the publisher key** means a new identity that every peer must trust again. The key is inside the backup archive (DESIGN.md 6.12), so a restore keeps it; with no backup it is lost with the home. There is no key rotation and no shared revocation list in this iteration.
- **A restore is a move, not a copy.** Two live installs from one archive would hold the same brain id and sign with the same publisher key; no trust list could tell them apart. DESIGN.md 6.12 does not support that, and this workstream adds no guard against it. Restore is an offline command run with the kernel stopped (step A12); there is no restore inside the app in this iteration and no step here adds one.
- **A restore over a home that holds data can change the publisher under kept pairings.** In that case the machine keeps its device identity and its pairings, and the publisher key record comes from the archive (DESIGN.md 6.12). If the archive belongs to another brain, peers that learned the earlier publisher key from the device card at pairing hold a key this machine no longer signs with. Trust lists on other installs are by key, so a bundle signed after the restore is offered there as that of an unknown publisher; nothing is trusted by mistake. The optional G11 reads an own device's publisher key from the peer record and would show the same. This file does not settle when the device card is issued again; that belongs to step E2, whose key store is proven for both restore cases.
- **E2 must carry the publisher key.** G5 reads the key through E2's interface and creates nothing. If E2 lands without the publisher key record in the key store, or without its public half on the device card, G5 and G11 cannot start. E2 is in M1, so a gap shows long before M4.
- **The tail of M2.** G2a is the last of five steps that edit the memory file, after C-A4, C-A5, D9 and A8, and G3 follows it. G1 part C waits for C wave 2, and G1 part B and G4a wait for D11. G3 also waits for E4b and, if B1's Chat fixture shows that the bubble does not draw the actions slot, for B7. All of these are in M1 or M2, so these steps stay in M2; if one of the others slips, G2a and G3 slip with it. They are not moved here.
- **The knowledge package's untrue strings outlive M1.** Its description strings and its settings section name a Venn-Abers gate and the portable graph format. Step D4 (M1) does not edit this package; G1 removes them in M2, where DESIGN.md section 8 places it. Part B cannot be earlier, because it waits for owner decision 5 and D11. The pre-release at the end of M1 therefore still carries those strings. Part A's rewrite of the two description strings depends on nothing, but it is not moved here.
- **Which screens are listed is decided with the app product briefs (DESIGN.md section 15).** G3 lives in the chat screen, G6 adds to the Memory screen, and G6, G7 and G11 live in the Marketplace screen. A person can reach the loop only if the Memory and Marketplace screens are listed when these steps land. The state of each screen at each milestone follows the briefs once the owner approves them; it is not planned in this file.
- **Stage 2 is optional and depends on workstream E** delivering pairing, the tunnel, the scope check and the person-only check. If that slips or G11 is cut, the file path still closes the loop.
- **Shared files.** This workstream edits files in other lanes, in the order DESIGN.md 6.9 sets: the context provider and the pipeline (C, after C wave 2, reviewed by C's lane), the chat screen (C), the Memory screen (D9 first), the Marketplace screen (D11 first, then this workstream from G6), `software/intochat/memory/Internal/BrainMemory.cs` (C-A4, C-A5, D9, A8, then G2a). Merge conflicts are still likely.
- **The digest change.** Unsigned catalog entries stored by earlier builds carry a `skill-v1` digest. G5 digests them again on load. A signed `skill-v1` bundle would be refused; none with a lasting key exists.
- **A box that hosts several brains.** The shelf route serves the shelf of the kernel's own device brain. It must not be mistaken for per-person privacy on a shared box.
- **The engine reference.** Referencing the engine project from the knowledge package must not break the Native AOT publish. The kernel already references it (`os/IntoChat.Kernel/IntoChat.Kernel.csproj:73`). G12 runs the gate.
- **Nothing here waits for the cloud repository.** No type this workstream deletes is in `sdk/IntoChat.Sdk.Cloud` or `sdk/IntoChat.Sdk.Connectors`: a search of both folders for `KnowledgePackManifest`, `PortableKnowledgeGraph`, `IDecisionGate`, `GiTurnReceipt` and `SoftwareSkillPackage` finds nothing. The types deleted in G1 are in `sdk/IntoChat.Sdk.AI` and `sdk/IntoChat.Sdk.Sandbox`.

**Where a cross-workstream decision differs from the code as read.** The decision is applied in each case.

- **The publish route trusts an address today.** With no caller identity attached, `software/intochat/marketplace/Runtime/Workspace/Marketplace/MarketplaceSkillEndpoints.cs:68-72` admits a loopback address, and `:74-82` checks the presence token only where a presence proof is registered. DESIGN.md 6.6 says a loopback connection is an agent. G11 replaces that check with E4b's. If G11 is cut, the route stays unmapped and this code stays dead; it is then named in the pull request that cuts G11.
- **The person-only attribute does not mean "in person" today.** `software/microsoft/orleans/Filters/SiloAccessCallFilter.cs:109` admits any caller that is a person and not an app, and `os/IntoChat.OS/Custody/Identity/Edge/EdgeProofs.cs:59-73` makes a loopback process a person. G7 and G11 therefore call E4b's check in the handler and do not rely on the attribute. E4b changes the attribute so that it requires the presence token; G3 and G6 rely on that change and depend on E4b.
- **The chat screen is not an owner surface today.** The Memory and Marketplace screens are declared owner surfaces (`software/intochat/memory/Internal/BrainMemoryScreen.cs:72`; `software/intochat/marketplace/Internal/MarketplaceScreen.cs:121`). The chat screen is not (`software/intochat/chat/Internal/ChatScreen.cs:121-123`). A press on "Worked" passes through the chat screen on its way to the conversation, and a call that has passed a screen which is not an owner surface reaches the next neuron as a delegated call (`sdk/IntoChat.Sdk.Identity/Access/Agency.cs:36-41`). With the attribute as E4b leaves it, the person's own press would then be refused. Step C-A1 declares the chat screen an owner surface in C wave 2; G3 depends on it and has a "done when" line for the person's press.
- **Removing the stub call reaches beyond the pipeline file.** The decision names `software/intochat/assistant/Internal/TurnPipeline.cs`. The gate is handed in from four more files in workstream C's lane (`software/intochat/assistant/Internal/Assistant.cs:41-46`, `:77-81`; `software/intochat/assistant/Internal/Agents/AgentAsk.cs:65`; `software/intochat/assistant/Internal/Work/AgentTurnCoordinator.cs:116-122`; `software/intochat/assistant/Internal/StreamingAssistantChatClient.cs:91`), and two of them carry a "not hosted" error for it. G1 part C edits all five and C's lane reviews all five.
- **"Shelf content" in a backup has nothing to hold today.** DESIGN.md 6.12 puts shelf content and installed packs in the archive. Bundle bytes sit in a static in-memory dictionary (`software/intochat/marketplace/Runtime/Workspace/Marketplace/MarketplaceBlobStore.cs:10`) until G11 moves them to the content store. Installed packs are memory entries and registry rows, which are grain state, so they are in the archive without G11. If G11 is cut, the catalog's own bundle bytes stay in memory and are in no backup.
- **The key store does not exist yet.** Brain key records are kept in an in-memory dictionary today (`os/IntoChat.OS/Custody/Identity/Keys/BrainKeySigner.cs:30`), and no code holds a publisher key. G5 depends on E2 for all of it.

## Needs from other workstreams

Each need names the step on the other side.

| From | Need |
| :--- | :--- |
| **A** | **A6** (saved state by default) before G6 starts and for every restart check. **A8** lands before G2a and rebuilds the graph and the vector index after a restart for every ledger entry, entries under a Pack scope included. **A12** writes the archive DESIGN.md 6.12 defines: the state database (which holds the knowledge registry, pack memory, verified entries, the shelf index and, if G9 is built, the gate's table), the content store (shelf bundles), the brain key record and the publisher key record; never the device signing key, the Iroh seed or the peer store. This workstream asks nothing more of A12: no step here keeps knowledge content as plain files under the home outside the state database and the content store, so none adds an entry to A12's allow-list, and no step here starts a restore. **A15** takes the list in G13 and makes the edits. **A7**'s home resolution gives the cluster's kernel a home for the shelf's content store. **A10** puts the native mesh library in the kernel tarball the cluster runs (needed by G11's cluster proof, through E and F18) |
| **B** | **B13**: a pick-file and save-file control that C# screens can use, with its behaviour on Linux. **B1** (M1): its Chat fixture shows whether the Flutter message bubble draws the actions slot on assistant replies. If it does not, **B7** (M2) adds it, and G3 waits for B7. The model label is needed only by the optional G9, whose own "done when" has a person read it; B is asked for nothing there |
| **C** | **C-A4** owns the episode path. It takes over what the review asked of the dropped G2: the memory write can never fail or delay a reply; the stored body is capped (`MaxTurnSummaryLength` exists and is not read); recalled episodes have a minimum score and a small limit in the prompt; a call writes one episode at its end and none when other people are on it; a retention cap; and the owner is told that every owner prompt changes when it lands. C-A4 also keeps the transcript reference reachable when a reply settles (G3 stores it on the message). **C-A5** (with C-A5a): the stable fallback embedding and the vector index keyed per brain, which G2a reuses for Pack scopes. **C-A3** (C-A3a to C-A3d): the screen tool refuses a control that carries the person-only mark (DESIGN.md 6.6). **C-S1** defines that mark; this workstream puts it on its own controls in G3, G6, G7 and G11. **C-A1** declares the chat screen an owner surface, which a person's press on "Worked" needs once E4b has changed the attribute. **C wave 2** lands before this workstream's edits in `software/intochat/assistant/Internal/TurnPipeline.cs` and its callers (G1 part C), `software/intochat/chat/Internal/ChatScreen.cs` (G3) and the later edits in `software/intochat/assistant/Internal/Context/MemoryContextProvider.cs` (G8); C's lane reviews them. G1 part A's edit in the context provider is agreed with C and does not wait. If **C-A8** is built, it enters through G7's pipeline |
| **D** | **D9** binds the Memory screen and removes its invented items before G6 adds the filter and the action; it also adds the delete on the in-memory graph that G2a's `ForgetScopeAsync` uses, and its own read of recent records, which G2a makes explicit. **D11** cleans the Marketplace screen and lands before G1 part B, before the `MeshSkillEndpoints` deletion in G1 part A, and before G4a; it stops rendering "Install by Link" and leaves the handler for G7 to delete. From G6 on this workstream owns `software/intochat/marketplace/Internal/MarketplaceScreen.cs` (DESIGN.md 6.9). D deletes nothing in the knowledge packs; G1 does. **D4** does not edit the knowledge package: its description strings and settings fields are this workstream's (G1, read again in G13). If D4's list of claims names them and **D4a** runs that list through B11's scanner before G1 has landed, they sit in D4a's baseline until G1 removes them |
| **E** | **E2** (M1): the publisher key (an Ed25519 seed) as its own record in the key store, the key store interface reachable from the marketplace package, and the publisher public key named on the signed device card. **E4b** (M2): the one person-only check, called in the handler by G7 (import consent and trust) and G11 (publishing to a shelf); its change to the existing person-only attribute, so that the attribute requires the presence token, which G3 ("Worked") and G6 (export) rely on; and, for G11's cluster proof, the name of the setting that makes a kernel with no screen write its presence file. **E5**: lists G4a under its "Depends on"; does not edit `software/intochat/marketplace/Runtime/Workspace/Marketplace/MeshSkillEndpoints.cs`, which G1 deletes. For the optional G11: **E2a** (the peer record, with the kind of peer and the peer's publisher key), **E3a** (the two-kernel harness), **E4** (the tunnel client seam that returns an HTTP handler for a device id, the scope metadata on a route, default deny, the count of requests per device per minute with the limit taken from the scope, and a reply of at least 1 MiB), **E7** (pairing puts the device card's publisher key in the peer record), **E7a** (switching `knowledge.read` on for a Mac on a box with no screen, with commands run as the box's service user), **E8** (the `knowledge.read` scope constant, its registration, its toggle on the peer's row, and its default for each kind of peer). **E4a**'s route walk covers the shelf routes and the publish route. E reviews the publish route in G11 |
| **F** | For the optional G11 only: **F18**, the unit that runs the one kernel on the cluster's head box. It gives the shelf a durable home, names the service user that the publish command runs as, and sets the setting that makes the kernel write a presence file only that user can read. Nothing else: a stored answer never reaches the cluster, so per-device use on the cluster does not count it |
| **H** | Nothing. The shelf and the backup are separate scopes on the same pairing, and H reuses A12's archive format unchanged |


## Changes in the reconciliation pass

Made on 2027-01-02, after two checks of the nine files. "R" is a ruling that settled a difference; the rulings are now written into DESIGN.md sections 6, 8, 9 and 10. "C" is an item of the consistency check. "B" is a question of the builder check.

| Change | Behind it |
| :--- | :--- |
| Header: milestones restated. M2 holds G1, G2a, G3, G4, G4a. M4 holds G5 to G8, G10 and G13. G9, G11, G12 and G14 are optional in M4 | R16; C 2.1, C 2.7 |
| Header: one sentence on the two commits the design was read at | R12; C 7.15 |
| Steps: the count by size is stated once, with a table of size and milestone per step | R12; C 6 |
| G1: part C added. The per-turn stub gate call, its option, its threshold, the stub and the unset receipt fields are removed now, after C wave 2, reviewed by C's lane | R15; B 7 |
| G1: the `MeshSkillEndpoints` deletion moved here from G11 | R3; C 3.9 |
| G1: part B and the `MeshSkillEndpoints` deletion wait for D11 | R9; C 3.10 |
| G2a: it is the last editor of the memory file (C-A4, C-A5, D9, A8, G2a). The per-brain vector key is C-A5's and is reused, not built. "Forget scope" uses the graph delete D9 adds. A8 is a dependency | R9; C 3.16 |
| G3 and G6: "Worked" and export keep the existing person-only attribute and are stated as not on the list in DESIGN.md 6.6 | R1; B 1 |
| G4: one line that the registry and pending bytes are inside A12's archive; depends on G1 part A only | R6; C 3.7 |
| G4a: the reason restated for an envelope route that only an own device reaches; D11 added as a dependency; E5 lists G4a | R2, R3, R9; C 3.10, C 3.11; B 3 |
| G5: the publisher key is the brain's key, created and sealed by E2 in M1. The fallback that created a key here is removed. The key goes into a backup; the device key does not. A "done when" line ties the signer key to the device card | R5, R6; C 1.1, C 4.3; B 2, B 4 |
| G6: D11 added as a dependency with the hand-over of the Marketplace screen; the line about a kernel on another machine dropped | R9; C 3.10, C 3.14 |
| G7: the consent, trust and install handlers call step E4b's check, with a "done when" line for a loopback caller without the presence token; E4b added as a dependency; this step deletes the "Install by Link" handler that D11 leaves | R1, R9; B 1 |
| G8: A8 added as a dependency; the edit in C's lane is made after C wave 2 | R9 |
| G9: optional and last. Its "removal" variant moved to G1. It adds a new gate and a new threshold option and no longer extends the stub. It adds its own lines to G10's scenario | R15 |
| G10: no longer depends on G9 | R15 |
| G11: optional. The publish path on the cluster is a command that presents the presence token, checked by E4b; no route is trusted by address. Trust from pairing is stated per kind of peer, and a shared box is never a trusted publisher. The cluster is one kernel on the head box. Shelf reads go through E4's seam. The dependencies name E2, E2a, E3a, E4, E4b, E7, E7a, E8, F18 and A10; E5 is no longer one | R1, R2, R3, R7, R9; C 1.12, C 3.9, C 3.15; B 1, B 3, B 5 |
| G12: optional, built only with G9 | R15, R16 |
| G13: placed in M4; it no longer waits for G9 or G12, and carries the wording for each optional step that was cut | R15, R16; C 2.7 |
| G14: optional in M4 under decision 6; the remark that DESIGN.md calls it five lines removed | R16; C 7.6; B 7 |
| Approach and scope lists: identity, "owner present", the three kinds of peer, the stub and the fast path, one kernel on the cluster, no calls between two people's brains, no client on another machine | R1, R2, R5, R7, R9, R15 |
| "What is true today": three rows added for the person-only attribute, the publish route's caller check and the stub's wiring | R1, R15; B 1 |
| Review tables: problems 1, 3, 7, 9, 11, 12 and 18, missing steps 3, 10 and 11, the oversized list and the size table brought in line with the steps | C 4.3, C 3.7, C 3.10 |
| Decisions for the owner: mapped to decisions 1 to 12; two settled questions removed (who may publish to the cluster's shelf; whether the publisher is a device); the fast-path recommendation follows decision 7 | R1, R5, R14, R15; B 7 |
| Needs: each need names the step on the other side; the backup need follows DESIGN.md 6.12 | R1, R5, R6, R7, R9; C 3.7; B 2 |
| Risks: added the weaker guard on "Worked" and export, the restore as a move, the tail of M2, the cloud repository line, and five places where a decision differs from the code, each with its path and line | R1, R6, R13, R15, R16; B 6 |
| Wording: bare file names replaced by repository-relative paths; "Spark" replaced by the cluster or its one kernel; lines that stated something as proven reworded | R7, R12; C 5.5 |
| Line endings set to CRLF, the repository's rule for `.md` (`AGENTS.md`, section 2, item 6). The file had LF endings | R12 |

### Second pass

Made on 2027-01-02, after a recheck of the nine files. "R" is a ruling of the second set (R17 to R48); those rulings are now written into DESIGN.md sections 6.2, 6.3, 6.5, 6.6, 6.12, 8, 9, 10 and 15. "K" is an item of the recheck. The rulings of the first pass still hold, and the list above is unchanged.

| Change | Behind it |
| :--- | :--- |
| Header and G14: DESIGN.md section 9 names G14 on the cut list and section 8 does not name it; both places now say so | K 2.3; R16 as amended |
| Milestones and the count checked again: M2 holds G1, G2a, G3, G4, G4a; M4 holds G5 to G13, with G9, G11, G12 and G14 optional. 15 steps (5 S, 6 M, 4 L). No step added, dropped, resized or moved | R16 as amended; K 6 |
| Approach ("Owner present"), G3, G6, G7, G11, Calls and Risks: the three mechanisms are told apart. E4b's check in the handler is the person-only check (G7, G11). E4b changes the person-only attribute so that it requires the presence token, and "Worked" (G3) and export (G6) rely on that. C-S1's mark is put on all four controls and is never the check | R18; K 1.4, K 7.1 |
| G3 and G6: E4b added to "Depends on", each with a "done when" line for a loopback caller that does not hold the presence token. C-S1 named beside C-A3 in G3, G6, G7 and G11 | R18; K 7.1 |
| G3: depends on C-A1 declaring the chat screen an owner surface. The difference from the code is under Risks with path and line, and one row on the attribute and the owner surfaces was added to "What is true today" | R18 |
| G3, Needs (B) and "What is true today": the actions slot is settled by B1's Chat fixture, and by B7 if the bubble does not draw it. The request for a confirmation is dropped, for the model label too | R36; K 3.17 |
| "Key file" replaced by "key store", with the publisher key as its own record: Approach, scope list, G5, review table, Calls, Risks, Needs | R19; K 1.5 |
| G5 and Risks: restore stated for both cases and as an offline command. Into an empty home the machine is a new device; over a home that holds data it keeps its device identity and pairings and takes the archive's publisher key. One risk added for a publisher that changes under kept pairings | R17; K 1.1, K 1.2, K 7.2 |
| G1, G13, scope list, Calls, Needs (D), Risks and "What is true today": the strings and settings fields of the knowledge package are this workstream's. G1 part A rewrites the two description strings. G1 part B deletes the settings fields with their options, validator and contributor. G13 reads the strings again. One risk states that they outlive M1 | R24, R22; K 3.2 |
| G11 and Needs (E): the tunnel seam is keyed by device id | R30; K 3.8, K 7.3 |
| G11 and Needs (E): E4 counts shelf reads per device per minute, with the limit taken from the scope | R29 |
| G11 and Needs (E, F): the publish command and E7a's commands run as the service user of F18's unit, which sets the home and the presence-file setting that E4b names | R33; K 7.5 |
| G12 Files: the stub file that G1 part C deletes is replaced by the gate neuron G9 adds. G1 part C Files also names the capability line | R46; K 5.5 |
| G13 Reuse: "the assessment, kept outside the repository", beside the list of claims D4 commits | R46, R22; K 5.3 |
| Steps: one sentence that the durations are sizes for planning, not promises | R46; K 5.7 |
| Goal: "really reads" replaced by what the code shows | R46 |
| Needs (A): no entry is added to A12's allow-list and no step here starts a restore | R17, R19 |
| Risks: one line that the listed state of the Memory and Marketplace screens follows the app product briefs | R48 |
| Checked and left as they were: no sentence identifies a teammate, cites the owner's records or uses a sample person name; no speed figure and no date is promised | R12, R46; K 5.1, K 5.2, K 5.4 |
