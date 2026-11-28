# Declarative Pulumi Infrastructure-as-Code Assets

This directory holds the standalone, lintable declarative IaC assets embedded by `IntoChat.OS.Kernel` (`PulumiAssets` / `PulumiStackSynthesizer`):

- [`Pulumi.yaml`](Pulumi.yaml): Canonical Pulumi YAML stack skeleton (`name: intochat-os`, `runtime: yaml`, Azure `fn::invoke` variables, resource insertion anchor, and stack outputs).
- [`Pulumi.stack.yaml`](Pulumi.stack.yaml): Per-environment Pulumi stack config template (`Pulumi.<env>.yaml`).
- [`policies/`](policies/): Standalone Azure Policy Definition JSON files (Layer 1 subscription cost guardrails):
  - [`deny-aca-session-pools.json`](policies/deny-aca-session-pools.json): Subscription-wide hard deny on `Microsoft.App/sessionPools` (zero exceptions).
  - [`deny-aca-dedicated-and-runaway-scale.json`](policies/deny-aca-dedicated-and-runaway-scale.json): Consumption-only ACA profiles, bounded ContainerApp scale/vCPU (`notIn` discrete tiers `[0.25, 0.5, 0.75, 1]`), and bounded ACA Job ceilings (`Manual`, `parallelism <= 2`, `replicaTimeout <= 900`, `replicaRetryLimit == 0`, discrete vCPU `[0.25..2]`, memory `<= 4Gi`), excluding protected resource groups (`LeedGenerator`, `sv`, `NetworkWatcherRG`).
  - [`deny-expensive-compute-and-db-skus.json`](policies/deny-expensive-compute-and-db-skus.json): Enforces Burstable PostgreSQL and blocks AKS, VMs, VMSS, and Provisioned Throughput AI deployments, excluding protected resource groups.
- [`runbooks/Stop-IntoChatCostBreaker.ps1`](runbooks/Stop-IntoChatCostBreaker.ps1): Standalone PowerShell 7.2 Azure Automation Runbook (Layer 2 hard cost-cap kill-switch) strictly scoped to `^intochat-` resource groups tagged `managed-by=intochat`, excluding `LeedGenerator`, `sv`, and `NetworkWatcherRG`.
- [`templates/`](templates/): Declarative valid YAML resource templates (`foundation.yaml`, `container-app.yaml`, `devslot-job.yaml`, `policy.yaml`, `budget-kill-switch.yaml`).
- [`command-stop.yaml`](command-stop.yaml) & [`command-start.yaml`](command-start.yaml): Declarative `command:local:Command` stop-before-update / start-after-update handover templates for single-silo Container Apps.

The reusable POSIX `/bin/sh` retry and revision-handover helper lives in [`../scripts/az-retry.sh`](../scripts/az-retry.sh) and is embedded directly into `IntoChat.OS.Kernel` as well as written into synthesized workspaces (`WriteWorkspaceAsync`).

## Direct Shell Usage

```sh
# Source helper functions into a POSIX shell
. scripts/az-retry.sh
az_retry az containerapp show -n intochat-test-os -g intochat-test --query name -o tsv

# Or invoke directly
sh scripts/az-retry.sh stop-revision intochat-test-os intochat-test 24
sh scripts/az-retry.sh start-revision intochat-test-os intochat-test
```
