using DigitalBrain.Deployment.Pulumi;
using IntoChat.OS.Deployment;

namespace IntoChat.OS.Architecture.Tests.Unit;

// Self-hostable C# Pulumi deployment invariants:
// - Legacy YAML templates (deploy/), shell wrappers (scripts/az-retry.sh), Kernel.Install, and PulumiNeuron/IPulumi stay retired.
// - DigitalBrain.Deployment.Pulumi, IntoChat.OS.Deployment, and IntoChat.OS.AppHost Pulumi pipelines contain zero hardcoded
//   personal domains, emails, subscription IDs, ACR names, or personal resource group exclusions.
// - Deterministic {prefix}+hash naming stays within Azure length/charset rules, cost guardrails stay RG-scoped,
//   TargetAppScope isolates ControlPlaneOnly secrets from OS/Sandbox/DevBox, and DevBox scales to zero with /workspaces.
public sealed class IntoChatOsDeploymentFacts
{
    private const string SampleSubscription = "11111111-2222-3333-4444-555555555555";

    [Fact]
    public void LegacyYamlDeployDirAndKernelInstallAndPulumiNeuronAreRetired()
    {
        Assert.False(Directory.Exists(Path.Combine(Repository.Root, "deploy")), "Legacy deploy/ YAML directory must remain deleted.");
        Assert.False(File.Exists(Path.Combine(Repository.Root, "scripts", "az-retry.sh")), "Legacy scripts/az-retry.sh must remain deleted.");

        var kernelInstallDir = Path.Combine(Repository.ProjectNamed("IntoChat.OS.Kernel").Directory, "Install");
        Assert.False(Directory.Exists(kernelInstallDir), "Legacy IntoChat.OS.Kernel Install directory must remain deleted.");

        var infraDir = Repository.ProjectNamed("IntoChat.OS.Modules.Infrastructure").Directory;
        Assert.False(File.Exists(Path.Combine(infraDir, "Azure", "PulumiNeuron.cs")), "PulumiNeuron.cs must remain deleted.");
        Assert.False(File.Exists(Path.Combine(infraDir, "Azure", "Contracts", "IPulumi.cs")), "IPulumi.cs must remain deleted.");
    }

    [Fact]
    public void DeploymentProjectsContainZeroHardcodedPersonalOrEnvironmentIdentifiers()
    {
        var dirs = new[]
        {
            Path.Combine(Repository.FrameworkRoot, ModuleFolderFacts.SourceFolder, "DigitalBrain.Deployment.Pulumi"),
            Path.Combine(Repository.ProjectNamed("IntoChat.OS.AppHost").Directory, "Deployment"),
            Path.Combine(Repository.ProjectNamed("IntoChat.OS.AppHost").Directory, "Hosting", "Pipelines"),
        };

        string[] forbiddenLiterals =
        [
            "2a985480-6bb9-44ff-959d-edd5efe2cdb2",
            "vlad@",
            "intochat.io",
            "acrintochattest",
            "acrintochatprod",
            "LeedGenerator",
        ];

        var offenders = new List<string>();
        foreach (var dir in dirs)
        {
            Assert.True(Directory.Exists(dir), $"Expected deployment directory at {dir}");
            foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                var content = File.ReadAllText(file);
                foreach (var forbidden in forbiddenLiterals)
                {
                    if (content.Contains(forbidden, StringComparison.OrdinalIgnoreCase))
                    {
                        offenders.Add($"{Repository.Relative(file)} -> {forbidden}");
                    }
                }
            }
        }

        Assert.True(offenders.Count == 0, "Deployment source contains hardcoded personal/environment literals:\n" + string.Join('\n', offenders));
    }

    [Fact]
    public void PrefixAndHashNamingSatisfiesAzureLimitsAcrossEnvironments()
    {
        var testNaming = new DeploymentNaming("selfhost-enterprise-organization", "staging", "polandcentral", SampleSubscription);
        var prodNaming = new DeploymentNaming("selfhost-enterprise-organization", "prod", "polandcentral", SampleSubscription);

        Assert.NotEqual(testNaming.SubscriptionScopeHash, prodNaming.SubscriptionScopeHash);
        Assert.True(testNaming.KeyVaultName.Length is >= 3 and <= 24);
        Assert.True(testNaming.StorageAccountName.Length is >= 3 and <= 24);
        Assert.All(testNaming.StorageAccountName, ch => Assert.True(char.IsAsciiLetterLower(ch) || char.IsAsciiDigit(ch)));
        Assert.True(testNaming.ContainerRegistryName.Length is >= 5 and <= 50);
        Assert.All(testNaming.ContainerRegistryName, ch => Assert.True(char.IsAsciiLetterLower(ch) || char.IsAsciiDigit(ch)));
        Assert.True(testNaming.ContainerAppName("devbox").Length <= 32);
        Assert.StartsWith($"/subscriptions/{SampleSubscription}/resourceGroups/{testNaming.ResourceGroupName}", testNaming.ResourceGroupScope, StringComparison.Ordinal);
    }

    [Fact]
    public void CostGuardrailsPolicyAndDevBoxScaleToZeroFollowResourceGroupScopedRules()
    {
        var naming = new DeploymentNaming("acme", "test", "westeurope", SampleSubscription);
        var devBox = ContainerAppFactory.CreateDevBoxDefinition(naming, "ghcr.io/acme/devslot:latest");

        Assert.Equal("devbox", devBox.Role);
        Assert.Equal(0, devBox.MinReplicas);
        Assert.Equal(1, devBox.MaxReplicas);
        Assert.Equal(2.0, devBox.Cpu);
        Assert.Equal("4Gi", devBox.Memory);
        var mount = Assert.Single(devBox.VolumeMounts!);
        Assert.Equal("workspaces", mount.StorageName);
        Assert.Equal(IntoChatOsStack.WorkspacesMountPath, mount.MountPath);

        var guardrailOptions = new CostGuardrailsOptions();
        Assert.True(guardrailOptions.EnforceConsumptionGuardrails);
        Assert.Equal(2.0, guardrailOptions.MaxContainerCpu);
        Assert.Equal(4.0, guardrailOptions.MaxContainerMemoryGi);
        Assert.Equal(3, guardrailOptions.MaxReplicasLimit);
        Assert.True(naming.PolicyName("deny-aca-oversized").Length <= 64);
    }

    [Fact]
    public void TargetAppScopeStrictlyIsolatesSecretsAcrossRoles()
    {
        var controlPlaneRef = new ContainerSecretReference(
            SecretName: "cloud-billing-webhook-secret",
            EnvVarName: "CLOUD_BILLING_WEBHOOK_SECRET",
            VaultSecretUri: "https://kv.vault.azure.net/secrets/cloud-billing-webhook-secret",
            Scope: TargetAppScope.ControlPlaneOnly);

        var integrationRefs = IntoChatOsIntegrations.BuildIntegrationSecretReferences(
            IntoChatOsIntegrations.CreateRegistry(),
            enabledIntegrations: ["github", "openai"],
            vaultUri: "https://kv.vault.azure.net/",
            suppliedSecrets: new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["github-private-key-pem"] = "pem",
                ["github-webhook-secret"] = "whsec",
                ["openai-api-key"] = "sk-test",
            });

        var combined = integrationRefs.Append(controlPlaneRef).ToArray();

        var osFiltered = IntegrationSecretFilter.FilterSecrets(combined, "os");
        Assert.DoesNotContain(osFiltered, s => s.Scope == TargetAppScope.ControlPlaneOnly);
        Assert.Contains(osFiltered, s => s.SecretName == "github-private-key-pem");
        Assert.Contains(osFiltered, s => s.SecretName == "github-webhook-secret");
        Assert.Contains(osFiltered, s => s.SecretName == "openai-api-key");

        foreach (var confinedRole in new[] { "sandbox", "devbox" })
        {
            var filtered = IntegrationSecretFilter.FilterSecrets(combined, confinedRole);
            Assert.Empty(filtered);
        }

        var cloudFiltered = IntegrationSecretFilter.FilterSecrets(combined, "cloud");
        Assert.Contains(cloudFiltered, s => s.SecretName == "cloud-billing-webhook-secret");
        Assert.Contains(cloudFiltered, s => s.SecretName == "openai-api-key");
        Assert.DoesNotContain(cloudFiltered, s => s.Scope == TargetAppScope.AppOnly);
    }
}
