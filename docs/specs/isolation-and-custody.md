# Isolation Tiers, Ring-0 Custody & Stage-0 Bootstrap

- **Status:** Active
- **Owner / Area:** `area:os`
- **Related:** [VISION.md](../../VISION.md) · [software-sdk-standard.md](software-sdk-standard.md) · [docs/v2/sovereign-os.md](../v2/sovereign-os.md)

---

## 1. Core Mechanism Glossary

| Term | Technical Definition |
| :--- | :--- |
| **`DigitalBrain` & CSR Membrane** | Frozen 11-file, 307-LOC signal runtime in `framework/src/DigitalBrain`. `DigitalBrain.Engine` compiles active `WeightedSynapse` routes into a Compressed Sparse Row (CSR) table for `O(out-degree)` reflection-free conduction. |
| **`WeightedSynapse` & `PersonalDelta`** | Directed route `(Source, Target, SignalType)` with effective weight `BaseWeight + PersonalDelta`. `BaseWeight` ships with a package; `PersonalDelta` preserves local reinforcements and `-1.0f` inhibitions across updates via `KnowledgeMerger`. |
| **FastCDC `Cid`** | Content-addressed identifier over FastCDC content-defined chunks stored in `~/.intochat/cas/`. Large files, audio, and `.pe` assemblies are stored once and referenced everywhere by `Cid`. |
| **`DeltaEnvelope` & `PersonalAeadV2`** | Append-only, `Cid`-chained mutation record encrypted on-device with user-held AEAD keys before leaving the machine over P2P Mesh (`:7443`) or Cloud sync (`/mesh/v1`). |
| **`SlotProxyAuthBridge`** | Ring-0 local HTTP/TLS forward proxy managed by `os/IntoChat.OS` (`hanzhad/pin-vault`). Sandboxed processes and containers never see raw API keys or Git tokens; Ring-0 injects credentials strictly for allowlisted TLS SNI hostnames. |

---

## 2. `SoftwareIsolation` Confinement Matrix

| Isolation Tier | Process & Filesystem Rights | Network & Secret Rights | Primary Use Cases |
| :--- | :--- | :--- | :--- |
| **`SandboxScript`** *(Default)* | Isolated script worker (`os/IntoChat.Sandbox`); zero direct `System.IO` or process-spawn rights; interacts only via `IBrain` signals and granted `[NeuronAlias]` contracts | No raw sockets; outbound HTTP only via declared connector contracts | `intochat/calculator`, `intochat/tasks`, `intochat/memory`, UI apps, community skills |
| **`OsNativeSandbox`** *(Zero-Docker Default)* | Confined child process via OS primitives (Windows `AppContainer` + `JobObject`, macOS Seatbelt `sandbox-exec`, Linux namespaces + `Landlock`), scoped strictly to the active worktree | Loopback to `SlotProxyAuthBridge` only; zero access to `~/.ssh`, `~/.aws`, or `~/.intochat/custody` | `zaneris/passenger`, build/test tools on laptops without Docker |
| **`DevContainer`** *(Full Rootfs Isolation)* | Rootless OCI container / microVM slot managed by `hanzhad/devcontainers` with pinned Linux rootfs and worktree bind-mount | Egress strictly via `SlotProxyAuthBridge` with per-secret TLS SNI allowlisting | Autonomous multi-branch coding, CI verification (`hanzhad/ci-runners`), untrusted binaries |
| **`HostReadOnly`** | Read-only filesystem access to an explicitly selected folder; write/exec tools rejected at dispatcher | Loopback MCP transport only | Fallback code inspection when `DevContainer` & `OsNativeSandbox` are unavailable |
| **`HostTrusted`** | Direct host execution — permitted **only** for IntoChat root-signed Stage-0 infrastructure or explicit `[PersonOnly]` owner elevation | Managed by Ring-0 custody (`os/IntoChat.OS`) | `hanzhad/pin-vault`, embedded local storage engines, `relatedb/relate` |

---

## 3. Stage-0 Bootstrap & Process-Lifetime Invariants

1. **Atomic Lockfile Boot:** Stage-0 reads a signed, atomic local lockfile (`~/.intochat/state/software.lock`, updated via temp-file + `fsync` + atomic rename), boots `hanzhad/pin-vault` and local storage, runs versioned migrations, starts the single-node Orleans micro-silo, and only then mounts higher-level `ISoftware` packages.
2. **OS-Native Parent-Death Binding:** Every spawned child process is bound to a Windows Job Object (`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`), Linux `PR_SET_PDEATHSIG(SIGKILL)`, or macOS parent-pipe EOF watchdog so crashes never leave orphan daemons holding database locks.
3. **Ring-0 Secret Law:** Plaintext secrets never enter `DigitalBrain` `Signal`s, environment variables of untrusted processes, or `/tmp` files (`DB0052`).

---

## 4. Out-of-Process Sandbox & `.pe` Live Behaviors (`os/IntoChat.Sandbox`)

- Runtime C# skill/app scripts are compiled and executed out-of-process by `os/IntoChat.Sandbox` (`POST /compiler/compile`, `/apps/{deploy,dispatch,unload}`, `/rules/evaluate`, `/skills/verify`).
- Before accepting any compiled `.pe` assembly, `os/IntoChat.Kernel` verifies it via pure BCL `System.Reflection.Metadata` (`PeMetadataSafetyVerifier`): `SHA-256` source hash match, `1 MiB` size cap, zero P/Invoke (`PinvokeImpl`) or overlapping explicit layouts, and allowlisted `*.Contracts` references only.
- Scripts interact exclusively via `Brain.On<TSignal>()` and `Brain.Get<TContract>()` behind `AccessGate` and run in OS-confined workers (`bwrap --unshare-net` + `seccomp` on Linux; Job Object + scrubbed environment on Windows).

---

## 5. Native AOT Architecture (`PublishAot=true`)

- `os/IntoChat.OS` and `os/IntoChat.Kernel` compile as **`.NET 11` Native AOT** (`-p:IntoChatOSAot=true`) with **zero** `Microsoft.CodeAnalysis.*`, `Microsoft.Build.*`, or collectible `AssemblyLoadContext` references inside Kernel.
- All wire DTOs, persisted state records, `Signal`s, and MCP payloads use source-generated `JsonSerializerContext`s and `[OptionsValidator]` with zero `IL2xxx`/`IL3xxx` reflection suppressions (verified by `OrleansAotRegistrationCompletenessFacts`).
