# DigitalBrain.Deployment.Pulumi

Typed Azure infrastructure primitives built on `Pulumi`, `Pulumi.AzureNative`, `Pulumi.Automation`, and `Aspire.Hosting`.

## Capabilities

- **Deterministic Azure Naming (`DeploymentNaming`)**: Derives valid, subscription-scoped Azure resource names (`ResourceGroupName`, `KeyVaultName`, `StorageAccountName`, `ContainerRegistryName`, `ContainerAppsEnvironmentName`, `LogAnalyticsName`, `ManagedIdentityName`, `ContainerAppName`) using a deterministic 6-character SHA-256 base36 hash of `"{subscriptionId}:{resourceGroupName}"`.
- **Typed Azure Native Factories (`Resources/`)**: Strongly typed factories for Resource Groups, User-Assigned Managed Identities, Log Analytics Workspaces, Storage Accounts with Azure Files shares, Container Registries, Key Vaults, deterministic UUID v5 RBAC Role Assignments, Container Apps Managed Environments, Container Apps (with scale-to-zero and scope-filtered Key Vault secret refs), and RG-scoped Cost Guardrails.
- **Declarative Key Vault Secret Management (`KeyVaultSecretManager`)**: Wraps supplied secret values with `Output.CreateSecret` and `RetainOnDelete = true`.
- **Scope-Filtered Secret Injection & Preflight Validation (`Validation/`)**: Guarantees `ControlPlaneOnly` secrets never enter `AppOnly` or `sandbox` container definitions, and validates required settings and secrets in milliseconds with actionable `gh secret set` / `gh variable set` Markdown reports.
- **Aspire Pipeline Integration (`PulumiAspireExtensions`)**: Wires `validate`, `pulumi-preview`, and `pulumi-up` steps into `IDistributedApplicationBuilder` using `Pulumi.Automation.LocalWorkspace`.

## Example

```csharp
var naming = new DeploymentNaming(
    Prefix: "acme",
    Environment: "prod",
    Location: "westeurope",
    SubscriptionId: "11111111-2222-3333-4444-555555555555");
```
