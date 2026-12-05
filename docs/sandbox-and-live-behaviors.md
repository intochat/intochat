# Sandbox and live behaviors

Code made at run time is C# source held in a brain, not in this repository. The kernel compiles it, checks it and runs it. Behavior scripts use top-level C# statements subscribing to signals via `Brain.On<TSignal>()` and executing inside the sandboxed runtime behind an allow-list.

## Compiling

`AppPackageCompiler` compiles and validates C# behavior scripts using Roslyn and the DigitalBrain/OS analyzers:

- Unsafe code is off. The compiled assembly has a size cap.
- Disallowed types (file, process, socket, `HttpClient`, reflection/assembly loading) are rejected before emission.
- Capability inspection extracts exact `ScopedContracts` (`Brain.Get<T>`), subscribed signal aliases (`Brain.On<T>`), `[PersonOnly]` calls, and the SHA-256 digest.

The Roslyn module in `src/Modules/Roslyn` is a different thing. It is a workspace over a solution on disk, used to read and edit a repository. It does not compile behavior scripts.

## Behavior host: mount and run

`IBehaviorHost` (`BehaviorHostNeuron`) is the neuron contract that inspects, mounts, unmounts, and lists live C# behavior scripts. When mounting a script:

1. Verify the caller's SHA-256 digest matches the source.
2. Compile and run API safety checks.
3. Dispatch the compiled assembly to the out-of-process sandbox worker via `IBehaviorSandboxExecutor` / `ISandboxRuntimeBridge` and register durable `IHeldSynapses` cursors.

## The sandbox worker

`AppNeuron` in the Catalog module holds an installed app. When the app's files contain C# behavior scripts or a package manifest, `AppPackageCompiler` compiles them and reads the compiled metadata.

The kernel then deploys the assembly through `ISandboxRuntimeBridge`, implemented by `HttpSandboxRuntimeBridge`. Where it runs depends on `SandboxOptions`:

- When `Url` is set, the kernel posts to a sandbox worker at that address, for example a container built from `src/IntoChat.OS.Sandbox/Dockerfile`. The worker serves `/apps/deploy`, `/apps/dispatch` and `/apps/unload`. When an enroll key is configured, each request must carry it.
- Otherwise the kernel starts `IntoChat.OS.Sandbox` as a child process with `--unit-host`. The two talk in JSON lines over standard input and output. The child opens no socket. `ChildEnvironmentPolicy` scrubs its environment so the kernel's secrets do not reach it. On Windows the child is attached to a job object.

Both sides use one wire: the records and the two source-generated JSON contexts in `src/IntoChat.OS.Contracts/Sandbox/Wire/SandboxWire.cs` (`SandboxWireJsonContext` for HTTP, `UnitHostFrameJsonContext` for the JSON lines, which leave out null fields). The worker does not compile; the kernel compiles and checks the assembly before it deploys it.

Inside the worker, `AppSandboxHost` loads each app into its own collectible `AppLoadContext`. That context refuses to load process, networking, kernel and Orleans runtime assemblies. From the OS it admits `IntoChat.OS`, `IntoChat.OS.UI`, `IntoChat.OS.Contracts` (the sandbox wire, and the forwarders to the context assemblies), and each module's `Contracts` assembly (except identity's), never a module implementation. The `notifications@1` slot interface is in `IntoChat.OS.Modules.Workspace.Contracts` for that reason.

## What a sandboxed behavior can do

The kernel dispatches signals and commands to the worker, and publishes each new view to the shell.

The app reaches the brain only through `IntoChatClient`, which calls back to the kernel's sandbox edge, mapped by `SandboxEdgeEndpoints`:

| Endpoint | Purpose |
| --- | --- |
| `/edge/sandbox/invoke` | Call a capability: notifications, a folder slot, AI, a table, or another declared slot. |
| `/edge/sandbox/signals` | Publish a signal into the brain. |
| `/edge/sandbox/logs` | Write a log line. |

Every call carries an app token. `AppTokenService` issues the token at deploy time and binds it to one brain and one app key. The edge rejects a call whose token is invalid or does not match the brain and app it claims. A valid call runs as that app, so the brain's access rules apply to it. The app never holds credentials; see [modules](modules.md).
