# Architecture

IntoChat is built on DigitalBrain, the framework in [`framework/`](../framework/README.md). The framework defines neuron, signal, synapse, app and module; see the [framework docs](../framework/docs/README.md). This page describes the product on top of it.

The product has four parts.

| Part | What it is | Where it lives |
| --- | --- | --- |
| Kernel | The host process: it composes the modules, hosts the neurons and serves the shell. | `src/IntoChat.OS.Kernel`, `src/IntoChat.OS.Sandbox` |
| System apps | The apps compiled into the product. | `src/IntoChat.OS.Core/Features` |
| Modules | Capabilities and connectors the kernel composes. | `src/Modules` |
| Shell | What you see: the Flutter client and the desktop launcher. | `ui`, `src/IntoChat.OS.Desktop` |

`src/IntoChat.OS.Host` (`IntoChat.OS.Host`) is the OS host layer that every OS process and module stands on: service defaults, configuration names (`IntoChatOSNames`), logging, child process execution (`HostProcess` for short-lived children, which scrubs the environment through `ChildEnvironmentPolicy` and kills the tree on cancel or timeout; `IConfinedProcessRunner` for confined ones: the kernel sandbox, and the engineering coders, builds and tests through `EngineeringCommands`), cluster contracts, the Orleans client, the kernel's module and type ports (`OsModule`, `IKernel`, `CompiledTypes`) and the OS primitives (`AppRef`, `ConversationId`). It references no module and not the kernel. `src/Modules/Identity` (`IntoChat.OS.Modules.Identity`) is the identity module: accounts, sessions, grants, the vault, connections and integrations, with `GrantAccessAdmissionStage` as the one grant admission point and `SiloAccessCallFilter` as the silo's origin and caller rule. Other projects use its contracts in `src/Modules/Identity/Contracts` (`IntoChat.OS.Modules.Identity.Contracts`). The kernel's own platform pieces (`NeuronsGrpcService`, brain store custody, operator diagnostics) are in `src/IntoChat.OS.Kernel/Platform`. `src/IntoChat.OS.AppHost` (`IntoChat.OS.Aspire.Hosting`) provides .NET Aspire helpers (`AddIntoChatOSBrain` and `AddIntoChatOSContainer` in `Hosting/IntoChatOSHostingExtensions.cs`, `AddIntoChatOS` and `AddKernel` in `Hosting/Composition/OperatingSystemHosting.cs`, and the fluent deployment chain `DeploymentChain` / `AIDeployment` used by `src/IntoChat.OS.AppHost/AppHost.cs`). A component's own hosting code lives in its `Hosting` folder (`src/Components/Aspire/Hosting/AspireModuleHosting.cs`, namespace `IntoChat.Aspire.Hosting`) and is compiled only into the AppHost by a linked `Compile` item; the component's project removes `Hosting/**` from its own compile items and the AppHost includes it. `src/Modules/Workspace/Contracts/Shell` (`IntoChat.OS.Modules.Workspace.Contracts`) holds the shell wire contracts and signals separately from `src/IntoChat.OS.Core/Contexts/Workspace/Shell` (`IntoChat.OS.Modules.Workspace`).

A path that a caller controls is confined through DigitalBrain's `PathConfinement` (`framework/src/DigitalBrain/Capabilities/Storage/Confinement/PathConfinement.cs`): it joins the path onto a trusted root, compares the way the OS compares paths, and can refuse any link between the root and the result while still trusting a linked root. A relative path parsed before its root is known (`SafeRelativePath`, `RepoPath`) is normalized by `PathConfinement.TryNormalizeRelative`, which refuses rooted paths and empty, `.` and `..` segments. Modules, components and the host do not hand-roll prefix checks on a root; `PathConfinementFacts` in the architecture tests refuses them.

## AppHost resource names

`src/IntoChat.OS.AppHost/Hosting/Composition/ResourceNames.cs` (`ResourceNames`) names the root, the component nodes, their renamed children and the kernel; a few run-mode resources still carry the `Modules-` prefix, and the data-bearing and parameter names stay frozen. The new names apply to local runs only; a published deployment keeps the names it had, because renaming a deployed resource creates a second one beside it (`ResourceNames.Pick` is the single switch). Only the first brain in an AppHost takes these short names (`IntoChatOSBuilder.ShowsShortNames`); a later brain, such as the cloud's control plane beside the OS, keeps its brain-qualified names and hosts no desktop shell, so the two never collide.

| Resource | Local run | Publish |
|---|---|---|
| root | `intochat` | `Modules` |
| component node | its shown name: `ai`, `aspire`, `devices`, `github`, `mcp`, `orleans`, `sandbox`, `shell` (module id `flutter`), `web` (module id `webtools`) | `Modules-<id>` |
| local model runtime | `ai-ollama`, with Aspire's own companion `ai-ollama-openwebui` | `Modules-ollama` |
| web search | `web-searxng` | `Modules-searxng` |
| sandbox worker | `sandbox-worker` | `sandbox` |
| shell app | `shell-desktop` (`shell-web` for the web target) | `FlutterShell` |
| shell device targets | `shell-android`, `shell-linux` (run only) | not present |
| kernel | `os` (`os-a`, `os-b` for several instances) | `OperatingSystem-a` |
| gateway | `os-gateway` | `OperatingSystem-front` |
| rebuild helper | `os-rebuilder`, generated by Aspire | not present |

Data volumes, parameter resources and the frozen names `Modules-grainstate`, `Modules-clustering`, `Modules-storage`, `Modules-intochat-os-master-key` and `Modules-searxng-secret` keep their `Modules-` names in both modes. At run time the kernel recognises `os` and the legacy `OperatingSystem` role (`KernelNames` in `src/IntoChat.OS.Core/Components/Aspire/KernelNames.cs`).

## Kernel

`src/IntoChat.OS.Kernel/Program.cs` builds a standard `WebApplicationBuilder` using `AddIntoChatOSKernel`, `MapIntoChatOSKernel`, and `RunIntoChatOSKernelAsync` in `src/IntoChat.OS.Kernel/KernelHost.cs` (which also accepts `rootAssembly`, `configureServer`, `beforeAccountSession`, `configureApp`, and `cancellationToken` so external hosts can compose additional modules and hooks):

1. When `AzureInstaller.IsInstall(args)` matches, it discovers modules with `OperatingSystemModules.Discover(rootAssembly)` and runs `AzureInstaller.Run` before exiting.
2. Otherwise it applies `LocalRunDefaults.Apply`, reads `IntoChatOS:Topology` (`IntoChatOSNames.TopologyKey`), and discovers modules via `OperatingSystemModules.WithWindowsEdge(rootAssembly)` on Windows or `OperatingSystemModules.Discover(rootAssembly)` elsewhere, keeping only those where `module.LoadsUnder(topology)` is true.
3. `builder.AddIntoChatOSServer` configures the Orleans silo, the DigitalBrain runtime, `server.AddOperatingSystem(catalog)` (modules and shipped OS apps), and any `configureServer` callback (enabling the Orleans dashboard when configured); `builder.Services.AddIntoChatOSMcp()` registers MCP services.
4. `app.MapIntoChatOSServer(beforeAccountSession)` maps the static web shell, HTTP endpoints, health probes, and gRPC endpoints; `app.MapIntoChatOSMcp()` maps `/mcp` plus the brain-scoped `/brains/{brainId}/mcp` route (via `BrainRouteGroups.Brain` with `GuestSurface.Door`). A loopback-proved owner on `/mcp` and `/brains/{brainId}/mcp` is stood with the standing the membership decision proved (the same `BrainRouteGroups.Stood` stand the REST door gives), so the owner-person confirmation tools work; every other proof is the assistant acting for the session's person. The brain-scoped MCP route refuses a brain id that has not been created (404) before admission, instead of admitting and auto-creating it.

The `IntoChatOS:Topology` setting picks clustering, state stores, streams, reminders and secrets.

The HTTP contract is committed as `openapi/openapi.json`. `dotnet run eng/openapi.cs` builds the kernel with `-p:OpenApiGenerateDocuments=true`; dotnet-getdocument boots it with a no-op server, and `OpenApiContract` (in `src/IntoChat.OS.Kernel/Http/OpenApiContract.cs`) registers the document only inside that run, with a throwaway local home and the Windows edge on every machine so the output is the same everywhere. Endpoints ApiExplorer cannot describe (a `RequestDelegate` handler, health checks, MCP) are listed by path and method under the Untyped tag; gRPC keeps `src/IntoChat.OS.Kernel/Platform/neurons.proto` as its contract. A running kernel serves no OpenAPI endpoint, and the Native AOT build (`IntoChatOSAot`) leaves the OpenAPI packages out. The `openapi` CI job fails when the committed document drifts; `dotnet run eng/openapi.cs -- --update` rewrites it.

The sandbox worker in `src/IntoChat.OS.Sandbox` runs app code made at run time outside the kernel process. See [sandbox and live behaviors](sandbox-and-live-behaviors.md).

## System apps

Each system app has a folder in `src/IntoChat.OS.Core/Features`, for example `Creator`, `Settings`, `Tasks`, `Gallery` and `SoftwareEngineering`. A system app is a neuron. `CreatorApp` is an `AggregateScreen<CreatorWorkspaceState>` (and so a `Screen<TState>`): the app keeps a state record and renders it as a `View` tree. C# decides what is on screen; Flutter only draws it.

A screen mounts control neurons in its view as children, by key. The controls live in the UI module: the neurons in `src/IntoChat.OS.Core/Contexts/Workspace/UI/Controls` and one contract per control (`IToggleSwitchControl`, `IChatThreadControl` and the rest) in `src/Modules/Workspace/Contracts/UI/Controls`, which is what apps and components mount, as in `Child<IToggleSwitchControl, ToggleSwitchProps>(key, props)`. Every action a person takes is a command on `POST /brains/{id}/act`, and a child's view is read from `GET /brains/{id}/apps/{name}/children/{path}`, both through `AppUiEndpoints`. `IScreenTargetResolver` names the screen that takes the command: a compiled app's screen, an agent app's, a sandboxed app's view neuron (`ViewNeuron`, which turns a command its view sends into the app's request), or a synapse unit. A button or field sends a typed signal as its command (`ButtonBuilder.Sends`, `FieldBuilder.Sends`) and the screen's `[On]` reaction for that signal handles it; no view names a C# method, and a control with no action of its own sends `UiInert`, which every screen ignores. The client sends the pressed node's own command; a node's client-local intent (copy, open a window) is performed by the client and never reaches the server. A field's text stays in the client until the field's command carries it as `value`; a live field (`FieldBuilder.SendsOnChange`) sends its command after each pause in typing, and the screen keeps the text in its state. No neuron stores a field. A person's confirmation answer is not a UI event: it goes to `POST /brains/{id}/confirmations/{planId}` (`ConfirmationEndpoints`), the one way to answer one: only a person calling directly answers, and the screens surface and the MCP screen tools read pending confirmations but answer none. The shell's embedded browser reports its connection to `POST /brains/{id}/browsers/{connect|disconnect|unavailable}` (`WebBrowserEndpoints`). The shipped UI Gallery (`GalleryApp`) shows every control and data node, and its scenarios run on the kernel, Flutter and browser drivers.

`ShippedShellAppsModule` (id `os-apps`) carries these neurons into the kernel. When a brain is created, `OsDefaults` installs the default apps into it.

### Creator

`CreatorApp` (`src/IntoChat.OS.Core/Features/Creator`) is the behavior workbench and 3D brain inspector. It reads topology, traces, and mounted behaviors from the kernel. Its operations are signals:

- `CreatorHotMountBehavior` compiles, verifies SHA-256, and mounts a C# `Brain.On<T>()` script through `IBehaviorHost`.
- `CreatorRunScenarios` runs a behavior's `.feature` scenarios and shows the transcript.
- `CreatorApprove` and `CreatorReject` resolve a pending approval through `IConfirmationInbox`.
- `CreatorSelect`, `CreatorTrace` and `CreatorReplay` drive the inspector and step through a trace.
- `CreatorShare` publishes the selected behavior or unit to your profile.

### Engineer

`EngineerScreen` (`src/IntoChat.OS.Core/Features/SoftwareEngineering/Screens/EngineerScreen.cs`) is the system app `app.engineer`: one `AggregateScreen<EngineerState>` whose `AppShell` holds a story rail, a specialist `IChatThreadControl` and a main stage that switches on `EngineerMode`: an `IKanbanControl` board (`Flow`), an `IMarkdrawCanvas` (`Architecture`), an `IDiffControl` (`Code`), and `ILiveChartControl` with `IQueryTableControl` (`Qa`). Its commands are signals: `SetEngineerMode` (`swe.engineer.set-mode`), `SelectEngineerStory` (`swe.engineer.select-story`) and `ApproveEngineerRelease` (`swe.engineer.approve-release`).

The Software Engineering component (`src/IntoChat.OS.Core/Features/SoftwareEngineering`) ships the role workbenches beside it — `app.swe-board`, `app.swe-arch`, `app.swe-dev` and `app.swe-qa` — and the `into-chat/software-engineering` Experience Pack: three feature files (`swe-intake.feature`, `swe-delivery.feature`, `swe-qa-release.feature`) and the C# behavior scripts in `Scripts/` (`intake.cs`, `architect.cs`, `scrum-master.cs`, `developer.cs`, `qa-release.cs`), declared as `SoftwareEngineeringBehaviorScript` entries by `SoftwareEngineeringExperience`.

## Modules and components

A module adds neurons, contracts and settings to the kernel. Each lives in a folder under `src/Modules`. A component, in `src/Components/<Name>`, is the same plus the app screens of that capability. Their layers, from the bottom: the contracts assembly (`IntoChat.<Name>.Contracts`), which other projects reference; the implementation (`IntoChat.<Name>`), which the Kernel references to compose it (the AppHost project references it too, and compiles the component's `Hosting` folder; the test projects reference it as well); the host layer `src/IntoChat.OS.Host`, which a component uses and which references no component. A component's implementation project references other modules and components only through their `Contracts` projects; the solution's project references enforce that, and the `ContextBoundaryAnalyzer` (`DB0053`) keeps each bounded context's implementation inside the one `IntoChat.OS.Core` assembly within its allowed context DAG. See [modules](modules.md).

Direction: modules and system apps are being merged into components one at a time, and the two roots, `src/Modules` and `src/Components`, coexist until the last one has moved.

## Shell

`ui` is the Flutter client. `ui/lib/desktop` holds the desktop, the empty home and the window frame, `ui/lib/workspace` the app surfaces, and `ui/lib/src/core` the transport to the kernel.

`src/IntoChat.OS.Desktop` is the launcher for one machine. It starts the kernel and the Flutter shell, and keeps its files under `~/.intochat`.

## How a request flows

1. **Shell.** You act in a window. `NeuronChannel` (`ui/lib/src/core/neuron_channel.dart`) sends a call over gRPC, or gRPC-Web in a browser. The call names a brain, a contract, a key, a method and JSON arguments.
2. **Kernel edge.** `NeuronsGrpcService` receives it. `BrainCall` checks that the caller may enter that brain, then `EdgeAuthority` builds the `Caller` (an `Actor` plus brain, conversation, via and inside, and the `Standing` and `Agency` that membership decision proved) and enters it for the call. The shipped cli, acting for the owner's own session, is the one edge app whose agency is an owner surface (`edge:cli`). Only `EdgeAuthority` factories build a `Caller`; the kernel is entered only through `EdgeAuthority.EnterKernel` (in the OS, `PlatformCall.AsKernel`). Reminders, timers and activations, and the work they defer, run as `Actor.Scheduler` of the brain.
3. **Neuron surface.** `NeuronSurface` (`framework/src/DigitalBrain.Runtime.Http/Surface/NeuronSurface.cs`) finds the contract, uses `NeuronBinder` to bind named or positional JSON arguments to the target method, and calls the neuron.
4. **Neuron.** The neuron runs in the Orleans silo. It may change its state and publish signals. Who may call what is decided in one place on every runtime: the framework `AccessGate` binds the call, refuses a call with no caller, applies the cross-brain wall, `AccessPolicy`, bindings and offers, then runs `GrantAccessAdmissionStage`, which asks each `ICallFilterStage` in order and refuses the call when none decides. The silo and TestOS run that same stage, so a fact on TestOS exercises the production grant path. On the silo, `SiloAccessCallFilter` refuses any grain method without a caller (a neuron's state inspection, the kernel's and the identity module's own grains included) and holds the zero-token guard for an app reaching a plain grain directly. Before any of that, an OS silo has no external callers: a grain call the silo process did not send itself (`SiloOrigin`) is refused, whatever caller it states and whichever port it arrives on, neuron contracts included. No product host is an Orleans cluster client: the command-line host calls the edge (`Neurons.Call` over gRPC-Web, or HTTP) with the person's proof and asks to act as the app `cli` (`ActingApp`). A silo opens no Orleans gateway listener unless a gateway port is configured (`TopologyContext.NoGateway`); the local, Desktop, AppHost and Azure topologies configure none, the AppHost strips the gateway endpoint the Orleans resource reference adds, and the Azure install publishes no port beside the HTTP ingress (`InstallPlan`). Because `SiloOrigin` is an object of one process, the rule holds for a cluster of one silo: `SingleSiloGuard` makes a silo that runs `SiloAccessCallFilter` refuse to become active while another live silo is in its cluster, with an error that names the reason, so every OS host needs its own Orleans cluster id and membership.

   The cloud host is a separate Orleans cluster with its own storage namespace (`InstallPlan` gives the Cloud app its own cluster id, service id, grain-state and lease containers and `Home`). It reaches an OS install only over the install's HTTP edge, as a trusted issuer (`IntoChatOS:Auth:TrustedIssuers`): a person signs in with an external sign-in ticket, a visitor tries the install as a guest with a `GuestTicket`, and the cloud relay calls the device enrollment edge (`EnrollmentEdge`) with a `ServiceAssertion` that `IServiceAssertions` verifies and spends once. Nothing on that edge takes an identity from the request: the assertion admits one operation, and the edge acts as the module that owns it. Device chat goes the other way: the install asks the cloud relay over HTTP with the machine credential its device link holds (`IDeviceChatRoute`).
5. **Back.** The result returns as JSON in the reply. The shell also holds a `Watch` stream on the neurons it shows. A change signal tells the view to read again, and Flutter draws the new `View`.

The same `NeuronSurface` serves two other callers. The MCP tools in `src/IntoChat.OS.Kernel/Mcp/Tools` use it, and so does Ino; see [Ino and memory](ino-and-memory.md).
