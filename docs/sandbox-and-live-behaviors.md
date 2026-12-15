# Sandbox and live behaviors

Code made at run time is C# source held in a brain, not in this repository. The jailed out-of-process `IntoChat.OS.Sandbox` worker compiles it (`POST /compiler/compile`), the Kernel re-verifies the returned PE metadata via pure BCL `System.Reflection.Metadata.PEReader` (`PeMetadataSafetyVerifier` — zero Roslyn in the Native AOT Kernel), and the worker executes it behind an assembly allow-list. Behavior scripts use top-level C# statements subscribing to signals via `Brain.On<TSignal>()` and executing inside the sandboxed runtime.

## Compiling and Zero-Trust PE Verification

`AppPackageCompiler` and `SandboxScriptCompiler` run inside `IntoChat.OS.Sandbox` using Roslyn and the DigitalBrain/OS analyzers, while `IntoChat.OS.Modules.Workspace` delegates through `IBehaviorScriptCompiler` (`SandboxBridgeBehaviorScriptCompiler`) over `IRoslynSandboxBridge`:

- Unsafe code is off. The compiled assembly has a strict `1 MiB` (`PeMetadataSafetyVerifier.MaxAssemblyBytes`) size cap.
- Disallowed types (file, process, socket, `HttpClient`, reflection/assembly loading) are rejected by `BehaviorScriptSemanticInspector` before emission.
- Capability inspection extracts exact `ScopedContracts` (`Brain.Get<T>`), subscribed signal aliases (`Brain.On<T>`), `[PersonOnly]` calls, and the SHA-256 digest.
- Before the Kernel accepts, stores, or deploys any compiled assembly bytes returned by `IntoChat.OS.Sandbox`, `PeMetadataSafetyVerifier` re-verifies the `SHA-256` source hash, `1 MiB` PE size cap, absence of `PinvokeImpl` native imports or explicit overlapping field layouts, and every referenced assembly against `SandboxAdmittedReferences` (`IntoChat.OS.Host.Surface`).

The Roslyn workspace module (`src/Modules/Roslyn`) is an AOT-compatible Kernel proxy module (`RoslynNeuron` and `CodeGraphNeuron`) that forwards solution/code-graph/worktree operations over `IRoslynSandboxBridge` (`POST /roslyn/{operation}`) to `SandboxRoslynHost` inside `IntoChat.OS.Sandbox`, keeping `Microsoft.CodeAnalysis` and `Microsoft.Build` completely out of `IntoChat.OS.Kernel`.

## Behavior host: mount and run

`IBehaviorHost` (`BehaviorHostNeuron`) is the neuron contract that inspects, mounts, unmounts, and lists live C# behavior scripts. When mounting a script:

1. Verify the caller's SHA-256 digest matches the source.
2. Compile out-of-process via `IBehaviorScriptCompiler` and verify the PE metadata via `PeMetadataSafetyVerifier`.
3. Dispatch the verified assembly to the out-of-process sandbox worker via `IBehaviorSandboxExecutor` / `ISandboxRuntimeBridge` and register durable `IHeldSynapses` cursors.

## The sandbox worker

`AppNeuron` in the Workspace module holds an installed app. When the app's files contain C# behavior scripts or a package manifest, `IBehaviorScriptCompiler` compiles them in `IntoChat.OS.Sandbox` and verifies the returned PE metadata.

The kernel then deploys the assembly through `ISandboxRuntimeBridge`, implemented by `HttpSandboxRuntimeBridge`. Where it runs depends on `SandboxOptions`:

- When `Url` is set, the kernel posts to a sandbox worker at that address, for example a container built from `src/IntoChat.OS.Sandbox/Dockerfile`. The worker serves `/apps/deploy`, `/apps/dispatch`, `/apps/unload`, `/compiler/compile`, and `/roslyn/{operation}`. When an enroll key is configured, each request must carry `X-Sandbox-Enroll-Key` (validated in constant time).
- Otherwise `LocalConfinedSandboxHost` starts `IntoChat.OS.Sandbox` as a confined child process (`bwrap --unshare-net` + Unix Domain Sockets + cgroup v2 on Linux; dynamic loopback + Job Object on Windows) with a scrubbed environment (`ChildEnvironmentPolicy`) so the kernel's secrets never reach it.

Both sides use typed source-generated JSON contexts (`SandboxWireJsonContext` in `src/IntoChat.OS.Contracts/Sandbox/Wire/SandboxWire.cs` and `RoslynWireJsonContext` in `src/Modules/Roslyn/Contracts/Wire/RoslynWire.cs`).

Inside the worker, `AppSandboxHost` loads each user app into its own collectible `AppLoadContext`. That context refuses to load process, networking, Roslyn/MSBuild, kernel, and Orleans runtime assemblies. From the OS it admits `IntoChat.OS`, `IntoChat.OS.UI`, `IntoChat.OS.Contracts`, and each module's or component's `Contracts` assembly (except identity's), never a module implementation. The `notifications@1` slot interface is in `IntoChat.OS.Modules.Workspace.Contracts` for that reason.

## What a sandboxed behavior can do

The kernel dispatches signals and commands to the worker, and publishes each new view to the shell.

The app reaches the brain only through `IntoChatClient`, which calls back to the kernel's sandbox edge, mapped by `SandboxEdgeEndpoints` (and exposed on Linux via the route-isolated `/edge/sandbox/*` Unix Domain Socket `SandboxEdgeUnixSocketHost`):

| Endpoint | Purpose |
| --- | --- |
| `/edge/sandbox/invoke` | Call a capability: notifications, a folder slot, AI, a table, or another declared slot. |
| `/edge/sandbox/signals` | Publish a signal into the brain. |
| `/edge/sandbox/logs` | Write a log line. |

Every call carries an app token. `AppTokenService` issues the token at deploy time and binds it to one brain and one app key. The edge rejects a call whose token is invalid or does not match the brain and app it claims. A valid call runs as that app, so the brain's access rules apply to it. The app never holds credentials; see [modules](modules.md).
