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
4. **Sovereign Bare-Metal Appliance (`sovereign` topology)**:
   - On the bare-metal Sovereign OS image (`SovereignOsImagePackager` in `src/IntoChat.OS.Core/Contexts/Release/Distribution/SovereignOsImagePackager.cs`), `PosixSandboxCommandBuilder` (`src/IntoChat.OS.Core/Contexts/Infrastructure/Platform/Execution/PosixSandboxCommandBuilder.cs`) confines `IntoChat.OS.Sandbox` with `bubblewrap` (`--unshare-all`, `--unshare-net`, `--cap-drop ALL`, and the `SeccompBpfProgram` syscall filter), while local GPU/PAIR runtimes execute inside the default-route-free `GpuNamespaceJailManager` (`intochat-gpu-ns`) governed by `SovereignFirewallPolicy` (`src/IntoChat.OS.Host/Networking/SovereignFirewallPolicy.cs`). See [Self-Hosting IntoChat OS](self-hosting.md) for 3-mode USB flashing, `OsInstallerApp`, and `boot-vm` verification.

### Credential vaults

A brain keeps its own sealed vault; an operator may add a self-hosted external vault, which the kernel binds from configuration (`src/IntoChat.OS.Core/Contexts/Infrastructure/Secrets/Contracts/SecretsBackendHosting.cs`):

| Provider | Kernel keys | Reference scheme |
|---|---|---|
| 1Password Connect | `IntoChatOS:Secrets:OnePassword:Host`, `:Token` | `op://vault/item/field` |
| Vaultwarden (Bitwarden-compatible) | `IntoChatOS:Secrets:Vaultwarden:Host`, `:ApiToken` | `bw://item/field` |

A local run can host either container itself. Set `IntoChatOS:Secrets:Vaultwarden:LocalContainer=true` (token parameter `vaultwarden-api-token`), or `IntoChatOS:Secrets:OnePassword:LocalContainer=true` with `IntoChatOS:Secrets:OnePassword:CredentialsFile` naming the host's `1password-credentials.json` (token parameter `onepassword-connect-token`); `SecretsVaultProjection` launches the container and projects the keys above onto the OS. Both are off by default and never apply in publish mode, where the deployment provides the vault. Settings → **Vault & secrets** lists every provider and whether this brain is linked to it.

### Azure cost guardrails

`IntoChatOsStack` (`src/IntoChat.OS.AppHost/Deployment/IntoChatOsStack.cs`) reads `COST_GUARDRAILS_ENABLED`, `COST_ALERT_EMAILS` and `COST_MONTHLY_BUDGET` into a `CostGuardrailsOptions` and passes it to `CostGuardrailsFactory.CreateGuardrails` (`framework/src/DigitalBrain.Deployment.Pulumi/Resources/CostGuardrailsFactory.cs`), which creates two resource-group-scoped resources:

- **Consumption budget (`CreateBudget`)**: an Azure `Budget` when a positive `MonthlyBudgetAmount` and at least one `AlertEmails` address are configured, notifying those addresses at each `AlertThresholdsPercent` of actual spend (default `[80, 100]`).
- **Container Apps policy (`CreateContainerAppsConsumptionPolicy`)**: one custom policy, `deny-aca-oversized`, that denies `Microsoft.App/managedEnvironments` whose workload profile is not `Consumption`, and `Microsoft.App/containerApps` whose `maxReplicas`, `cpu` or `memory` exceeds `MaxReplicasLimit` (3), `MaxContainerCpu` (2.0) or `MaxContainerMemoryGi` (4.0).

Setting `COST_GUARDRAILS_ENABLED=false` skips both; `EnforceConsumptionGuardrails` (on by default) turns the policy off on its own.

The same `COST_MONTHLY_BUDGET` is the deployment-wide compute cap for every brain: the stack emits `IntoChatOS__Modules__flutter__Options__Compute__MonthlyBudgetMicros` (dollars × 1,000,000) unless the variable is absent or zero, in which case the module default of $50.00 applies. A brain that sets its own cap in Settings overrides it; setting the module option to `0` is uncapped.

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

The `test` environment also has a declarative Pulumi YAML program: `deploy/Pulumi.yaml`, with the stack config `deploy/Pulumi.test.yaml`. Images and secrets are stack config: `deploy/use-release-manifest.sh`, run by hand, writes the immutable image digests of a release's `release-manifest.json` into `deploy/Pulumi.test.yaml`. The secret keys are never committed and nothing sets them yet. No workflow deploys this program: the shared test stack (`LeftTwixWand/intochat-os/test`) is deployed only by the cloud repository's release workflow, and a `pulumi up` of this program against it would delete the cloud app and its ingress. The cost guardrails sit in it as in the synthesized stack: the three Azure Policy Deny rules from `deploy/policies/`, the €185 budget with the `Stop-IntoChatCostBreaker` runbook from `deploy/runbooks/`, the 0.2 GB/day Log Analytics cap, and the `intochat-test-devslot` Consumption Job. Regenerate it with `UPDATE_DEPLOY=1` after an intended change (see `deploy/README.md`); nothing compares the rendered program with the synthesized stack any more. No other environment has a stack config in `deploy/`.
