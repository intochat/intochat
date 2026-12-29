# IntoChat `ISoftware` & SDK Authoring Standard

- **Status:** Active
- **Owner / Area:** `area:sdk`
- **Related:** [AGENTS.md](../../AGENTS.md) · [isolation-and-custody.md](isolation-and-custody.md)

---

## 1. Golden `software/<owner>/<name>/` Package Shape

Every first-party and third-party software package obeys one uniform bounded-context layout:

```text
software/<owner>/<name>/
  <Package>.Contracts/            # <IntoChatOSContractsHost>true</IntoChatOSContractsHost>, IsAotCompatible=true, 0 impl refs
  <Package>/                      # ISoftware<TOptions, TValidator>, depends ONLY on sdk/*, DigitalBrain, *.Contracts
  <Package>.Tests.Unit/           # Fast isolated unit facts (IntoChat.Testing, FakeTimeProvider)
  <Package>.Tests.Integration/    # Real Orleans TestCluster + SQLite WAL / RelateDB / MCP integration facts
```

### Non-Negotiable Package Rules
1. **Zero Ring-0 `os/` References:** No project under `software/*` may reference `os/IntoChat.OS` or `os/IntoChat.Kernel`. Consume all capabilities strictly through `sdk/IntoChat*`.
2. **Zero Peer Implementation References:** `software/a` may reference `software/b`'s `*.Contracts` only — never `software/b`'s implementation assembly.
3. **Canonical Config Grammar:** Bind strictly to `IntoChatOS:Software:<owner>:<name>` with `[OptionsValidator]` + `.ValidateOnStart()`. Never introduce `LegacyModuleKey` or legacy `Modules:*` config keys.
4. **Domain Naming:** Stateful aggregates are native Orleans `Grain`s (`Entity<TState>` / `Screen<TState>`) with **no `Grain` or `Neuron` suffix** on domain class names, and **no `.ConfigureAwait(false)`** inside grains/neurons (`DB0050`).
5. **Neuron-First UI:** Screens inherit `Screen<TState>` in `IntoChat.Sdk.UI` and compose `Ic*` controls rendered via `NeuronWindowScreen` → `IcViewHost`.

---

## 2. Idiomatic Secrets, Connectors & Resilient Typed HTTP

Application code in `software/*` **never** holds raw secret strings, never calls `new HttpClient()`, and never touches `IVault` directly:

- Declare required secrets and allowlisted SNI hosts on `SoftwareDescriptor` (`Secrets`, `AllowedEgressSniHosts`).
- Register outbound HTTP clients through `services.AddSoftwareHttpClient<TClient>(PackageId, EgressPolicy.ForHosts(...), SecretHeaderBinding.Header(...))` in `sdk/IntoChat.Sdk.Connectors`:
  - `SecretSlotAuthHandler` stamps only the opaque `SecretRef` header; Ring-0 `SlotProxyAuthBridge` unseals and injects credentials strictly at the allowlisted TLS socket edge.
  - `Polly.Core` resilience pipeline handles retries (`429`/`502`/`503`/`504`), circuit breaking, and timeouts (with streaming-safe profiles for SSE/LLM streams).
- Use `ConnectionLifecycle<TState>` in `sdk/IntoChat.Sdk.Connectors` for transport-agnostic connection state machines.

---

## 3. Verification Gates
- `dotnet build IntoChat.slnx -c Release` (`TreatWarningsAsErrors=true`)
- `dotnet test --project tests/IntoChat.Architecture.Tests.Unit/IntoChat.Architecture.Tests.Unit.csproj -c Release`
- `dotnet publish os/IntoChat.Kernel/IntoChat.Kernel.csproj -c Release -p:IntoChatOSAot=true` (whenever touching DI, Orleans codecs, or serialization)
