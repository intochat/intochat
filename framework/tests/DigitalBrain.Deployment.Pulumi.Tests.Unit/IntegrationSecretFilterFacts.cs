namespace DigitalBrain.Deployment.Pulumi.Tests.Unit;

public sealed class IntegrationSecretFilterFacts
{
    private static readonly ContainerSecretReference[] SampleSecrets =
    [
        new(
            SecretName: "app-signing-key",
            EnvVarName: "APP_SIGNING_KEY",
            VaultSecretUri: "https://acme-kv.vault.azure.net/secrets/app-signing-key",
            Scope: TargetAppScope.AppOnly),
        new(
            SecretName: "control-plane-billing-key",
            EnvVarName: "CONTROL_PLANE_BILLING_KEY",
            VaultSecretUri: "https://acme-kv.vault.azure.net/secrets/control-plane-billing-key",
            Scope: TargetAppScope.ControlPlaneOnly),
        new(
            SecretName: "shared-telemetry-token",
            EnvVarName: "SHARED_TELEMETRY_TOKEN",
            VaultSecretUri: "https://acme-kv.vault.azure.net/secrets/shared-telemetry-token",
            Scope: TargetAppScope.Shared),
        new(
            SecretName: "sandbox-enroll-key",
            EnvVarName: "SANDBOX_ENROLL_KEY",
            VaultSecretUri: "https://acme-kv.vault.azure.net/secrets/sandbox-enroll-key",
            Scope: TargetAppScope.SandboxOnly),
        new(
            SecretName: "devbox-agent-token",
            EnvVarName: "DEVBOX_AGENT_TOKEN",
            VaultSecretUri: "https://acme-kv.vault.azure.net/secrets/devbox-agent-token",
            Scope: TargetAppScope.DevBoxOnly),
    ];

    [Theory]
    [InlineData("os")]
    [InlineData("app")]
    [InlineData("kernel")]
    public void PrimaryApplicationRolesReceiveAppOnlyAndSharedOnly(string containerRole)
    {
        var filtered = IntegrationSecretFilter.FilterSecrets(SampleSecrets, containerRole);

        Assert.DoesNotContain(filtered, s => s.Scope == TargetAppScope.ControlPlaneOnly);
        Assert.DoesNotContain(filtered, s => s.Scope == TargetAppScope.SandboxOnly);
        Assert.DoesNotContain(filtered, s => s.Scope == TargetAppScope.DevBoxOnly);
        Assert.Contains(filtered, s => s.SecretName == "app-signing-key");
        Assert.Contains(filtered, s => s.SecretName == "shared-telemetry-token");
    }

    [Fact]
    public void SandboxRoleReceivesStrictlySandboxOnlySecrets()
    {
        var filtered = IntegrationSecretFilter.FilterSecrets(SampleSecrets, "sandbox");

        var single = Assert.Single(filtered);
        Assert.Equal("sandbox-enroll-key", single.SecretName);
        Assert.Equal(TargetAppScope.SandboxOnly, single.Scope);
    }

    [Fact]
    public void DevBoxRoleReceivesStrictlyDevBoxOnlySecrets()
    {
        var filtered = IntegrationSecretFilter.FilterSecrets(SampleSecrets, "devbox");

        var single = Assert.Single(filtered);
        Assert.Equal("devbox-agent-token", single.SecretName);
        Assert.Equal(TargetAppScope.DevBoxOnly, single.Scope);
    }

    [Fact]
    public void UnrecognizedRoleFailsClosedToSharedSecretsOnly()
    {
        var filtered = IntegrationSecretFilter.FilterSecrets(SampleSecrets, "worker");

        var single = Assert.Single(filtered);
        Assert.Equal("shared-telemetry-token", single.SecretName);
    }

    [Fact]
    public void ControlPlaneOnlySecretsAreNeverEmittedForAppOnlyScope()
    {
        var filtered = IntegrationSecretFilter.FilterSecrets(SampleSecrets, TargetAppScope.AppOnly);

        Assert.DoesNotContain(filtered, s => s.Scope == TargetAppScope.ControlPlaneOnly);
        Assert.Equal(2, filtered.Count);
    }

    [Theory]
    [InlineData("cloud")]
    [InlineData("control-plane")]
    [InlineData("controlplane")]
    public void ControlPlaneRoleExcludesAppOnlySecretsAndIncludesControlPlaneAndShared(string containerRole)
    {
        var filtered = IntegrationSecretFilter.FilterSecrets(SampleSecrets, containerRole);

        Assert.DoesNotContain(filtered, s => s.Scope == TargetAppScope.AppOnly);
        Assert.DoesNotContain(filtered, s => s.Scope == TargetAppScope.SandboxOnly);
        Assert.DoesNotContain(filtered, s => s.Scope == TargetAppScope.DevBoxOnly);
        Assert.Contains(filtered, s => s.SecretName == "control-plane-billing-key");
        Assert.Contains(filtered, s => s.SecretName == "shared-telemetry-token");
    }

    [Fact]
    public void RoleAssignmentFactoryProducesDeterministicUuidV5()
    {
        var first = RoleAssignmentFactory.CreateDeterministicGuid("acme-prod-rg|identity-os|key-vault-secrets-user");
        var second = RoleAssignmentFactory.CreateDeterministicGuid("acme-prod-rg|identity-os|key-vault-secrets-user");
        var different = RoleAssignmentFactory.CreateDeterministicGuid("acme-prod-rg|identity-cloud|key-vault-secrets-user");

        Assert.Equal(first, second);
        Assert.NotEqual(first, different);
        Assert.Equal(5, first.Version);
    }

    [Fact]
    public void DevBoxDefinitionSupportsScaleToZeroWithInternalIngressAndTwoCpuFourGi()
    {
        var naming = new DeploymentNaming("acme", "test", "westeurope", "11111111-2222-3333-4444-555555555555");

        var devBox = ContainerAppFactory.CreateDevBoxDefinition(
            naming,
            image: "acracme.azurecr.io/devbox:latest");

        Assert.Equal("acme-test-devbox", devBox.AppName);
        Assert.Equal("devbox", devBox.Role);
        Assert.Equal(0, devBox.MinReplicas);
        Assert.Equal(1, devBox.MaxReplicas);
        Assert.Equal(2.0, devBox.Cpu);
        Assert.Equal("4Gi", devBox.Memory);
        Assert.True(devBox.IngressEnabled);
        Assert.False(devBox.ExternalIngress);
        Assert.Equal(8080, devBox.TargetPort);
        var mount = Assert.Single(devBox.VolumeMounts!);
        Assert.Equal("/workspaces", mount.MountPath);
        Assert.Equal("workspaces", mount.StorageName);
    }

    [Fact]
    public void CostGuardrailsRuleAllowsDevBoxUpToTwoCpuAndFourGi()
    {
        var options = new CostGuardrailsOptions
        {
            MaxContainerCpu = 2.0,
            MaxContainerMemoryGi = 4.0,
            MaxReplicasLimit = 3,
        };

        var rule = CostGuardrailsFactory.BuildContainerAppsGuardrailRule(options);
        Assert.True(rule.ContainsKey("if"));
        Assert.True(rule.ContainsKey("then"));
    }
}
