# Deploy

Declarative infrastructure of the IntoChat OS **test** stack (`DEPLOY_ENV=test` only; no other stack config lives here).

- [`Pulumi.yaml`](Pulumi.yaml): the Pulumi YAML program of the test stack: foundation, Key Vault secrets, the cost guardrails (policies, the €185 budget and the CostBreaker runbook), the `intochat-test-os` and `intochat-test-sandbox` Container Apps and the `intochat-test-devslot` Container Apps Job. Images and secrets are stack config.
- [`Pulumi.test.yaml`](Pulumi.test.yaml): the stack config. The committed image values are defaults; a rollout replaces them with the immutable digests of the release's `release-manifest.json` using [`use-release-manifest.sh`](use-release-manifest.sh). The secret keys (`masterKey`, `postgresAdminPassword`, `sandboxEnrollKey`) are never committed; CI sets them as secret config.
- [`policies/`](policies/): the Azure Policy definitions of the cost guardrails, as JSON:
  - [`deny-aca-session-pools.json`](policies/deny-aca-session-pools.json): denies `Microsoft.App/sessionPools` across the subscription, with no exceptions.
  - [`deny-aca-dedicated-and-runaway-scale.json`](policies/deny-aca-dedicated-and-runaway-scale.json): Consumption-only ACA profiles, `maxReplicas <= 2`, discrete Consumption CPU tiers (`notIn`), and bounded ACA Jobs (`Manual`, `parallelism <= 2`, `replicaTimeout <= 900`, `replicaRetryLimit == 0`, CPU up to 2, memory up to `4Gi`).
  - [`deny-expensive-compute-and-db-skus.json`](policies/deny-expensive-compute-and-db-skus.json): Burstable PostgreSQL only; denies AKS, VMs, VMSS and Provisioned Throughput AI deployments.
  - The SKU and scale rules exclude the protected resource groups `LeedGenerator`, `sv` and `NetworkWatcherRG`.
- [`runbooks/Stop-IntoChatCostBreaker.ps1`](runbooks/Stop-IntoChatCostBreaker.ps1): the PowerShell 7.2 kill-switch runbook. It acts only on `^intochat-` resource groups tagged `managed-by=intochat`, and never on `LeedGenerator`, `sv` or `NetworkWatcherRG`.
- [`templates/`](templates/), [`command-stop.yaml`](command-stop.yaml) and [`command-start.yaml`](command-start.yaml): the fragments `PulumiStackSynthesizer` composes for `intochat install` into any environment.

`DeclarativeTestStackFacts` proves `Pulumi.yaml` is what `PulumiStackSynthesizer` produces for the test environment, resource for resource. After an intended change to the synthesizer, its templates or a module manifest, regenerate it:

```sh
UPDATE_DEPLOY=1 dotnet test --project tests/IntoChat.OS.Architecture.Tests.Unit -- --filter-class '*DeclarativeTestStackFacts'
```

The synthesizer is removed once the cloud repository deploys from these files (`OWED.md`).

The POSIX `az` retry and revision-handover helper lives in [`../scripts/az-retry.sh`](../scripts/az-retry.sh).
