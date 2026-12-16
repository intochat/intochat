# Concepts

These are the product's own concepts. Neuron, signal and synapse come from the framework; read [Neurons and Synapses](../framework/docs/neurons-and-synapses.md) for those.

## Brain

A brain is one person's or team's workspace. It holds data, apps and connections. Everything in a brain is owned by that brain, and a neuron's key starts with the brain's id.

## Where a brain runs

You choose where your brain runs:

1. **Sign in.** Your brain runs in IntoChat Cloud.
2. **Run on this computer.** In-memory to try, persistent to keep.
3. **Connect to your own server.** The same kernel runs in a container.

The shell speaks one protocol in all three. Only the brain's address differs. On phones the shell connects to a brain that runs elsewhere; the kernel does not run on phones.

In code this choice is the topology, set with `IntoChatOS:Topology` (`IntoChatOSNames.TopologyKey`). The values are `local`, `local+cloud` and `cloud` (`IntoChatOSNames`); unset means `local`. The `local` and `local+cloud` topologies run in `IntoChat.OS.Kernel` (`Program.cs` configures the host via `KernelHost` in `src/IntoChat.OS.Kernel/KernelHost.cs`, which filters discovered modules with `LoadsUnder` and applies `LocalRunDefaults`); the hosted `cloud` topology runs in IntoChat Cloud on top of `KernelHost` (container images backed by Azure Storage and Key Vault also run with `IntoChatOS__Topology=cloud`). The desktop launcher in `src/IntoChat.OS.Desktop` starts the kernel with `local` and keeps state under `~/.intochat`.

## Connection

A connection links a brain to an outside service, such as one GitHub account. Its key is `{brain}/connection/{connector}/{id}`, so one brain can hold several connections to the same service.

The connection owns its credential as sealed state. Apps never receive the credential. The contract is `IConnection`, and `ConnectionStatus` says whether a connection is connected, expired, failing or disconnected.

An expiring OAuth token is refreshed by the connection shortly before it lapses; a connector that holds something bound to the token (the GitHub and Linear connections bind their remote MCP tools to it, `RemoteMcpBinding`) re-binds it then; a connection that leaves hands those tools to another connection of the same connector still connected. On a desktop, GitHub App user tokens and Linear tokens are refreshed through IntoChat Cloud, which holds the client secrets (`IIntegrationCloudBroker`). Webhooks reach one route, `POST /hooks/{connector}/{hook}`, where the hook is an opaque id per connection. On a desktop that route runs on its own loopback listener (`HooksListener`), never the edge. A cloudflared tunnel (`CloudflaredTunnel`) gives it a public URL (`IPublicIngress`), as soon as GitHub or Linear is connected. A person can switch it off in Settings > Connections (`TunnelSwitch`, on by default), or configuration fixes it; without it, connections still catch up after each start. A connection creates its own webhook with its own secret: a GitHub repository webhook or a Linear organization webhook. For IntoChat's shared GitHub App, IntoChat Cloud receives the delivery and forwards it unchanged, with a service assertion for the brain (`WebhookGate`). After a start, a reconnect or a new URL, each connection catches up once: GitHub redelivers what failed, and Linear answers a since-query. Nothing polls.

## Capability

A capability is something a brain can do that a connection provides, for example storage or secrets. An app asks for a capability, not for a named service. `ICapabilityBroker` finds the connections of the brain that implement it. The capabilities the framework ships contracts for are listed in `Capability`.

Modules bring connections and capabilities. See [modules](modules.md).

## Workspace files

Each brain has a workspace: a confined folder on the host, offered as a storage connection (`CloudModule`). Code reaches it by path in two ways, both under the caller the kernel stamped:

- A screen declares an `IWorkspaceFiles` slot (read, write, list and find by path, `/work/...` in stored state). Only callers of the brain pass, and an app needs the shipped grant; Data Studio, Markdraw, Ino and the ArtCraft studios hold it.
- A query over a dataset (a CSV, TSV or JSON file of the workspace) goes through one door, `IData` (`ino/data`), which reads the file through the broker. Ino and Data Studio hold it by their shipped grant.
- A web page, such as an ArtCraft studio, uses the storage content route the host serves (`StorageContentEndpoints`, hosted by `StorageContentHosting`): `/brains/{brain}/workspace/item?path=` finds a file, `/brains/{brain}/storage/{storage}/items/{id}/content` reads it, and an upload ticket writes it. `{storage}` is the connection key in one encoded form (`StorageContentEndpoints.Segment`). Replacing a file waits for the person's answer. The Files screen's previews use the same route.

## Friends and groups

A friend is a link two people confirmed. One makes a single-use 24-hour `Code` through `IFriends` (stored under neuron type `friends.links`), the other redeems it, and each brain records the other's account in its one friend roster.

A person's public address is their claimed `@handle`: `GET /@vlad` and `GET /vlad` render the profile the handle's brain published (display name, bio, avatar), and someone finds people by typing the start of a handle (`IFriends.SearchHandles`) instead of guessing the spelling. A brain claims its handle in the handle directory before it saves the profile, so two profiles cannot both believe they own one name.

A folder or file of the workspace can be shared with a confirmed friend as Viewer or Editor. The file stays in its owner's brain.

- The owner's side is `IFileShares`: the list of shares, and the only file contract a person of another brain can reach. It checks `IFriends.IsFriend` and decides every request from the caller the kernel stamped and from its own list, so removing a share takes effect at once.
- The friend's side is `ISharedWithMe`: what friends shared with this person, and the route their requests take.
- Only a person can share or open a share. An app, an agent or a unit is refused.
- Removing a friend ends their access at once: the door asks the roster on every call of a visitor. The roster publishes `FriendRemoved`, and the door then drops every share it held for that person.

Limits today: both brains must run on the same kernel; a share names a path, so renaming the folder ends it; when two people save the same file, the last save wins; only the workspace's own storage can be shared.

A shared thread or group chat between people is a `ConversationNeuron` (`IConversation`) created with `ThreadTrustPosture.CrossBrainShared` in its host's brain; it admits its host and the confirmed friends the host invited (`IConversation.Invite`), and can pin live `[Shareable]` mini-apps whose `[RoomSafe]` commands run through `IConversation.Act`. The host adds and removes members after the room is created (`IChatWorkspace.AddMembers`, `IChatWorkspace.RemoveMember`); removing a person revokes their offers and tells their thread directory to drop the room. A person's unified thread directory (`IThreadDirectory`, `ThreadDirectoryNeuron`, neuron type `threads.directory`) lists both personal (`OwnerTrusted`) threads and shared (`CrossBrainShared`) rooms they host or were invited to. Friends reach shared conversations only through the `[Shareable]` / offered door, admitted only while they remain both a participant and a friend, and see only `Visibility.Everyone` entries. A room's agent answers only an explicit @mention; its definition is confined by `SharedRoomAgentPolicy`, and its turn runs through the same `AgentTurnEngineNeuron` and `AgentTurnLoop` (`InoAgentRuntime`) as any other, with the room-safe tools as its whole tool set, so the host's Stop and the agent's timeout end it.

A person's posts are kept by one post store in their brain (`IPosts`). A post carries an `Audience` (public, friends, or a fixed list of accounts), and the store shows it to a person of another brain only when that audience admits them and they are a friend at that moment; public means the same as friends for now.

A direct message is linked from the roster (`Friend.DirectThread`) when it is created, so a renamed DM is still that friend's DM.

Neurons whose contracts carry `[Offered]` (such as `ITable`) can also be shared with a confirmed friend through `IOffers` at a `Role` (`Role.Viewer` or `Role.Editor`). Access is checked on every call; revoking the offer or unfriending takes effect immediately.

## Component

A component is the one packaging unit that replaces the module and the system app, one at a time. It lives in `src/Components/<Name>` and owns everything about one capability:

- **Contracts**: the neuron interfaces, signals and records other code may use, in `Contracts/IntoChat.<Name>.Contracts.csproj`. Other modules and components are meant to reference a component only through this assembly; nothing checks that direction now that `ComponentFacts` is gone.
- **Neurons**: the implementation, in `Neurons/` inside `IntoChat.<Name>.csproj`.
- **Signals**: the facts its neurons publish, declared beside the contracts.
- **Screens**: the apps a person opens, in `Screens/`. A screen is a neuron whose name starts `app.`; C# decides what is on screen and Flutter draws it.

Aspire is the example: `src/Components/Aspire` holds the contracts (`IAspire`, `ICandidate`, `ICandidates`, `IDeployment`), the telemetry, candidate and deployment neurons, the locations candidates boot on (`LocalSlotCandidateSandbox`, `AcaJobCandidateSandbox`, each an `IWorkspaceSandbox` that `EngineerLiveVerifier` probes through), and the `app.aspire` screen (`AspireApp`). `IAspire` reads the running app's resources, logs and traces. Its one writing verb is `Restart`: a person who calls it directly restarts the resource at once; any other caller gets `"pending"` and the restart runs when a person approves it. Refusals are returned values, not exceptions. See [modules](modules.md) for the shape a component follows.

Only Aspire has moved so far. Every other module is still in `src/Modules` and every other system app in `src/IntoChat.OS.Core/Features`; the two layouts coexist.

## App

An app is a DigitalBrain app that runs in a brain. There are two kinds:

- **System apps** are compiled into the product and ship with it. Most still have a folder in `src/IntoChat.OS.Core/Features`, for example `Settings`, `Tasks`, `Creator`, `Gallery` and `SoftwareEngineering`. A moved app is a screen of its component, for example `AspireApp` in `src/IntoChat.OS.Core/Components/Aspire/Screens`; the module that owns it registers it, so it ships whenever that module is loaded. A brain that stored the shipped, unedited app before the move keeps working, because the check on a host-loaded shipped app does not resolve its stored type name and does not rewrite it; an edited copy of a moved app does not, because its stored type name no longer resolves and the app shows as failed.
- **Apps made at runtime** are synapse units. They are not source in this repository. A unit is loaded inside the kernel process behind an allow-list; an app package runs in the sandbox worker, outside the kernel. See [sandbox and live behaviors](sandbox-and-live-behaviors.md).

Apps can declare their neuron dependencies as `AppSlot` entries in `AppManifest.Slots`. `AppNeuron` binds each slot through `IInstalls` using typed `Binding` targets (`BindingTarget.Local` for a neuron in the same brain, or `BindingTarget.Offered` for a neuron offered by a friend via `IOffers`). An app's connection slots (`BindingTarget.Connection`) are recorded in the same `IInstalls` record, which is the only place they are kept: the app's view reads them from it, the runtime resolves the app's slots from it, and deleting the app removes the record.

## Script

A script is a small C# file that runs outside the brain as its client: it follows signals with `await foreach` and calls neurons and agents over the kernel's gRPC edge (`Brain` in `src/IntoChat.OS.Client`). The brain keeps a position for each stream a script follows (each `On` alias set, brain-wide or from one publisher) as a held stream (`IScriptCursor` over `IHeldSynapses`), so streams a script reads at the same time never skip each other's signals, and the journal keeps what the script has not read, so a script that stops continues where it left off; an event can come again after a crash, so a script keys its effects by the event. A script acts as the app `script.<name>` and hears and calls only what its person granted it. Examples and how to approve and run them: `examples/scripts/README.md`.

## Ino

Ino is the agent that does work for you. It lives in Chat, the messenger for friends, DMs, rooms, squads and agents: the screen id `app.ino` (`ChatWorkspaceDefaults.AppName` is `ino`), which `ScreenTargetResolver` maps to `IScreenTargetResolver.AgentAppKind` when the installed app's manifest declares an agent (`AppManifest.Agent`). The workspace is `ChatWorkspaceNeuron` at `chat.workspace/default` (`IChatWorkspace`), and `ChatAssistantDefinition` holds its persona, the contracts it may act on and the contexts it reads each turn.

Each conversation is one aggregate neuron (`ConversationNeuron`, addressed through `IConversation` at `conversations/{id}` and listed by `IThreadDirectory`). It owns one append-only log of `ConversationEntry` records (`Said`, `Called`, `Returned`, `Summarized`) together with its seated agents and active run; `AgentTurnEngineNeuron` slices post-summary turns atomically (`IConversation.BeginTurnSlice`), runs `AgentTurnLoop` (`InoAgentRuntime` on `ChatClientAgent`, `ResonanceContextProvider`, `SystemOneFastPathChatClient`, and `TurnCompactionFactory` persisting `Summarized` checkpoints via `IConversation.AppendCompactionCheckpoint`), attaches per-turn `GiTurnReceipt` telemetry (`IConversation.AttachGiReceipt`, `ICodebaseSession.AttachGiReceipt`), and `ChatWorkspaceNeuron` reads the thread from `ConversationView` without keeping a second copy of messages.

Ino acts directly on neurons and UI screens in your brain (`IScreenDirectory`, `IInstalledApps`, `IApp`, `IWork`, `neurons_call`), like any other app. It cannot approve a confirmation that is meant for a person.

## Two-Scale Digital Brain Physics (Matter, Photons & Resonance Field)

IntoChat separates coarse stateful components from sub-millisecond associative expertise across two scales:

- **Matter (`Neuron<TState>` & `Screen` UI neurons)**: Coarse Orleans grains (`10`–`500` per brain) owning durable state, capability security, and live C#-projected UI (`IScreen`, `IScreenDirectory`, `IApp`).
- **Photons (`[Signal]` records)**: Massless, immutable event quanta emitted by neurons and carried across held streams (`Brain.On<TSignal>()`), weighted by salience in the resonance field.
- **Universal Resonance Field (`IResonanceField` / `Graph B`)**: Contiguous `32`-byte `CsrKnotSlot` + `16`-byte `SynapticEdge` slab owned by `ResonanceFieldNeuron` (`ai.resonance/main`), holding `10^4`–`10^6` STE-100 Zettel-Knots (`zettel:*`), file/symbol pointers (`ref:*`, `file:*`), tool affinities (`tool:*`), and constitutional self-knowledge (`IntoChatSelfModelConstitution`).
- **Standing-Wave Motor Circuits (`ISkill`, `IDecisionGate` & `RuleExpression`)**: Verified C# behavior scripts (`ISkill`, tested via Gherkin `.feature` BDD on `TestOS`), `< 1 ms` SIMD Venn heads (`IDecisionGate` with `+1.0` / `-1.0` `RecordOutcomeWithReceiptAsync` auto-recompilation), and `32`-foil-verified System-1 reflexes (`RuleExpression`), packageable and shareable across brains inside signed `.intochatskill` `SkillBundle` packages (`ShippedSkillCatalog`, `ISkillPackager`, `ISkillMastery`) alongside `IResonanceField.ExportExperienceExpertise` / `ImportExperienceExpertise`.

See [Ino and memory](ino-and-memory.md) and [Ino generalized knowledge](ino-generalized-knowledge.md).
