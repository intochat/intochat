# Deployment & Pulumi Infrastructure-as-Code

IntoChat OS supports **universal, zero-config-file deployment** to any Azure environment (`--env <name>`, such as `test`, `dev`, or `stage`) using either **Pulumi Infrastructure-as-Code** (`aspire do pulumi`) or direct **Azure Resource Manager (ARM)** provisioning (`install --env <name>`).

No static `deploy/<env>.json` files are required: `InstallConfig.Universal(env, ...)` derives every Azure resource name deterministically from `(prefix, env)` and synthesizes Key Vault secrets and Container App environment variables directly from the composed `OsModule` manifests and `IntegrationSchema` definitions.

---

## 1. Universal Resource Naming (`--env <name>`)

For any environment `<env>` (default `test`) and prefix `<prefix>` (default `intochat`), the stack provisions:

| Resource | Derived Name (`--env test`) | Purpose |
| :--- | :--- | :--- |
| **Resource Group** | `intochat-test` | Holds all foundation and container resources for the environment. |
| **Managed Identity** | `intochat-test-id` | User-assigned identity granted Key Vault, Storage Blob/Table, and ACR pull roles. |
| **Storage Account** | `intochattestst` | Orleans clustering tables, reminders, `grainstate-v1` blob container, `brainlease-v1`, and `brainlog` Azure Files share. |
| **Key Vault** | `intochat-test-kv` | Holds `master-key`, `db-connection`, and every module/integration secret (`{module}-{secret}`). |
| **Container Registry** | `acrintochattest` | Holds the `os` image (and `cloud` image when deploying multi-tenant Cloud). |
| **PostgreSQL Flexible Server** | `intochat-test-pg` | Burstable `Standard_B1ms` (32 GB) relational store wired to `db-connection`. |
| **Log Analytics Workspace** | `intochat-test-log` | Container Apps console and OpenTelemetry log sink. |
| **Container Apps Environment** | `intochat-test-env` | Shared network, mounted `brainlog` file share, and Orleans cluster boundary (`Orleans__ClusterId=intochat-test`). |
| **OS Container App** | `intochat-test-os` | Runs `acrintochattest.azurecr.io/os:latest`: Native AOT Kernel (`/app/silo`), Flutter Web UI + 15 ArtCraft studios (`/app/wwwroot`), and DevKit Roslyn Sandbox (`/app/unithost`). |

> **Note on Multi-Tenant Cloud**: When synthesized from the external Cloud host repository, the same foundation additionally provisions a second Container App (`intochat-<env>-cloud`) in the same `intochat-<env>-env`, storage account and Key Vault, but as its own Orleans cluster with its own storage namespace (`InstallPlan`): cluster and service id `intochat-<env>-cloud`, grain-state container `grainstate-cloud-<format>`, lease container `brainlease-cloud-<format>`, and Home on its own `brainlog-cloud` share at `/data/brain-cloud/<format>`. Neither app publishes an Orleans gateway port: each publishes its HTTP ingress only. The OS app keeps every name it had. The cloud reaches the OS app only over the OS app's HTTP edge, as a trusted issuer (`IntoChatOS:Auth:TrustedIssuers`, with `Services` and `Guests` for device enrollment and guest try).

---

## 2. How Sandboxes Run Locally vs. in Azure Cloud

There are **zero Azure Container Apps Session Pools (`Microsoft.App/sessionPools`)** in the deployment plan (eliminating the dedicated E16 node cost of ~€67/day). Instead, `HttpSandboxRuntimeBridge` supports three execution modes for `IntoChat.OS.Sandbox`:

1. **Local Development with Aspire (`local` topology)**:
   - `SandboxModuleHosting` runs `IntoChat.OS.Sandbox` inside a hardened local Docker container (`--read-only`, `--cap-drop=ALL`, `--security-opt=no-new-privileges:true`, `--memory=512m`, `--cpus=1.0`, `--tmpfs /tmp:rw,noexec,nosuid,size=64m`).
   - `SandboxKernelProjection` sets `IntoChatOS__Modules__sandbox__Options__Url` on the Kernel to point to the `sandbox` container's HTTP endpoint (`/apps/deploy`, `/apps/dispatch`, `/apps/unload`) authenticated with `X-Sandbox-Enroll-Key`.
2. **Cloud & Desktop Default (`--unit-host` Child Process)**:
   - Inside the unified `os` container image (`src/IntoChat.OS.Kernel/Dockerfile`) and the Windows desktop bundle (`os/` + `unithost/`), `IntoChat.OS.Sandbox` is pre-published at `/app/unithost` (`unithost/IntoChat.OS.Sandbox`).
   - When `SandboxOptions.Url` is unset, `HttpSandboxRuntimeBridge` spawns `/app/unithost/IntoChat.OS.Sandbox --unit-host` as an environment-scrubbed (`ChildEnvironmentPolicy`), job-object-governed child process communicating over NDJSON stdin/stdout pipes with zero network sockets and zero extra container cost.
3. **Optional Separate Sandbox Container App in Azure**:
   - Because `IntoChat.OS.Sandbox` has its own `src/IntoChat.OS.Sandbox/Dockerfile` and HTTP API, a deployment can also run `intochat-<env>-sandbox` as an internal-ingress Container App in `intochat-<env>-env` and set `IntoChatOS__Modules__sandbox__Options__Url=http://intochat-<env>-sandbox` if physical container-level isolation is desired in the cloud.

### Azure Policy Cost Guardrails & ACA Consumption Job Devslots

`PulumiStackSynthesizer` (`src/IntoChat.OS.Kernel/Install/PulumiStackSynthesizer.CostGuardrails.cs`) synthesizes subscription/environment cost guardrails and an automated cost-breaker:

- **Policy Rule A (`deny-aca-session-pools`)**: Permanently denies `Microsoft.App/sessionPools` across the subscription with zero exceptions.
- **Policy Rule B (`deny-aca-dedicated-and-runaway-scale`)**: Denies non-`Consumption` ACA workload profiles, `Microsoft.App/containerApps` exceeding `maxReplicas=2` or `cpu=1.0`, and `Microsoft.App/jobs` violating `Consumption` / `Manual` trigger / `parallelism <= 2` / `replicaTimeout <= 900` / `replicaRetryLimit == 0` / `cpu <= 2.0` / `memory <= 4Gi`.
- **Policy Rule C (`deny-expensive-compute-and-db-skus`)**: Blocks high-cost compute and database SKUs.
- **Cost-Breaker Runbook (`Stop-IntoChatCostBreaker`)**: Azure Automation runbook + webhook wired to stop runaway non-protected resources automatically.
- **Optional Cloud Devslot (`DevSlotJobConfig` / `AcaJobCandidateSandbox`)**: Disabled by default (`InstallConfig.DevSlotJob`); when enabled, provisions a Policy Rule B–compliant `Microsoft.App/jobs` Consumption Job for headless Plane 2 candidate verification (Paired PC Plane 2 relay remains Tier 1 at `$0` Azure compute).
- **Per-app inputs (`InstallConfig.Apps`, `AppDeltaConfig`)**: keyed by `os` or `cloud`. `env` entries win over every variable the plan and the modules derive for that app (a name that a Key Vault secret binds is refused), and their values are literal: `PulumiStackSynthesizer` doubles each `$`, so nothing in them becomes a Pulumi interpolation. `customDomains` (`CustomDomainConfig`: host name, managed environment certificate ARM id, `SniEnabled`) become `IngressSpec.CustomDomains`; an app with domains has them written to `configuration.ingress.customDomains` and stops ignoring that path, an app without keeps `ignoreChanges` so live bindings are left alone. A domain change does not restart a single-silo app; an env change does. ARM provisioning ignores the field and keeps the live bindings.

---

## 3. Commands (`aspire do pulumi` & CLI)

From `src/IntoChat.OS.AppHost` (or the repository root via `dotnet run --project src/IntoChat.OS.AppHost/IntoChat.OS.AppHost.csproj --`):

```powershell
# 1. Synthesize artifacts/pulumi/<env>/Pulumi.yaml + Pulumi.<env>.yaml + import.<env>.json (no Azure call)
dotnet run --project src/IntoChat.OS.AppHost/IntoChat.OS.AppHost.csproj -- pulumi --env test --synth-only

# 2. Preview infrastructure changes via Aspire 17.1 pipeline step
aspire do pulumi-preview

# 3. Refresh Pulumi state against live Azure resources
aspire do pulumi-refresh

# 4. Deploy / update stack on Azure
aspire do pulumi

# 5. Tear down environment
aspire do pulumi-destroy
```

To deploy to a brand-new environment/resource group (for example `intochat-test2` in `polandcentral`):

```powershell
dotnet run --project src/IntoChat.OS.AppHost/IntoChat.OS.AppHost.csproj -- pulumi --env test2
```


## The declarative test stack (`deploy/`)

The `test` environment also has a declarative Pulumi YAML program: `deploy/Pulumi.yaml`, with the stack config `deploy/Pulumi.test.yaml`. Images and secrets are stack config: `deploy/use-release-manifest.sh`, run by hand, writes the immutable image digests of a release's `release-manifest.json` into `deploy/Pulumi.test.yaml`. The secret keys are never committed and nothing sets them yet. No workflow deploys this program: the shared test stack (`LeftTwixWand/intochat-os/test`) is deployed only by the cloud repository's release workflow, and a `pulumi up` of this program against it would delete the cloud app and its ingress. The cost guardrails sit in it as in the synthesized stack: the three Azure Policy Deny rules from `deploy/policies/`, the €185 budget with the `Stop-IntoChatCostBreaker` runbook from `deploy/runbooks/`, the 0.2 GB/day Log Analytics cap, and the `intochat-test-devslot` Consumption Job. `DeclarativeTestStackFacts` proves the program renders to exactly what `PulumiStackSynthesizer` produces for `test`; regenerate it with `UPDATE_DEPLOY=1` after an intended change (see `deploy/README.md`). No other environment has a stack config in `deploy/`.
