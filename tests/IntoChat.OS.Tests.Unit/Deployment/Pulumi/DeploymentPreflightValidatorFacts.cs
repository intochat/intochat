namespace DigitalBrain.Deployment.Pulumi.Tests.Unit;

public sealed class DeploymentPreflightValidatorFacts
{
    private static IntegrationRegistry CreateSampleRegistry()
        => new([
            new IntegrationRequirement(
                IntegrationId: "github",
                Scope: TargetAppScope.Shared,
                RequiredSettings: ["OPT_GITHUB_APP_ID"],
                RequiredSecrets: ["KV_GITHUB_PRIVATE_KEY_PEM"],
                OptionalSecrets: ["KV_GITHUB_WEBHOOK_SECRET"]),
            new IntegrationRequirement(
                IntegrationId: "linear",
                Scope: TargetAppScope.ControlPlaneOnly,
                RequiredSettings: ["OPT_LINEAR_CLIENT_ID"],
                RequiredSecrets: ["KV_INTEGRATIONS_LINEAR_CLIENT_SECRET"],
                OptionalSecrets: []),
        ]);

    private static PreflightValidationOptions CreateMissingGitHubKeyOptions() => new()
    {
        Environment = "test",
        CoreRequiredSettings = ["AZURE_LOCATION"],
        EnabledIntegrations = ["github", "linear"],
        Registry = CreateSampleRegistry(),
        Variables = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["AZURE_LOCATION"] = "westeurope",
            ["OPT_GITHUB_APP_ID"] = "12345",
            ["OPT_LINEAR_CLIENT_ID"] = "linear-client",
            ["KV_INTEGRATIONS_LINEAR_CLIENT_SECRET"] = "linear-secret-value",
        },
    };

    [Fact]
    public void MissingGitHubPrivateKeyFailsFastWithMarkdownTableAndGhSecretSetCommand()
    {
        var result = DeploymentPreflightValidator.Validate(CreateMissingGitHubKeyOptions());

        Assert.False(result.IsValid);
        Assert.True(result.Elapsed < TimeSpan.FromMilliseconds(50), $"Preflight took {result.Elapsed.TotalMilliseconds}ms.");
        var missing = Assert.Single(result.MissingItems);
        Assert.Equal("Secret", missing.Kind);
        Assert.Equal("KV_GITHUB_PRIVATE_KEY_PEM", missing.Name);
        Assert.Equal("github-private-key-pem", missing.VaultSecretName);
        Assert.Equal("gh secret set KV_GITHUB_PRIVATE_KEY_PEM --env test", missing.Command);

        Assert.Contains("| Kind | Scope | Name | Remediation Command |", result.MarkdownReport, StringComparison.Ordinal);
        Assert.Contains("gh secret set KV_GITHUB_PRIVATE_KEY_PEM --env test", result.MarkdownReport, StringComparison.Ordinal);
    }

    [Fact]
    public void PresentInVariablesPassesValidation()
    {
        var options = new PreflightValidationOptions
        {
            Environment = "test",
            CoreRequiredSettings = ["AZURE_LOCATION"],
            EnabledIntegrations = ["github", "linear"],
            Registry = CreateSampleRegistry(),
            Variables = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["AZURE_LOCATION"] = "westeurope",
                ["OPT_GITHUB_APP_ID"] = "12345",
                ["KV_GITHUB_PRIVATE_KEY_PEM"] = "-----BEGIN RSA PRIVATE KEY-----",
                ["OPT_LINEAR_CLIENT_ID"] = "linear-client",
                ["KV_INTEGRATIONS_LINEAR_CLIENT_SECRET"] = "linear-secret-value",
            },
        };

        var result = DeploymentPreflightValidator.Validate(options);

        Assert.True(result.IsValid);
        Assert.Empty(result.MissingItems);
        Assert.True(result.Elapsed < TimeSpan.FromMilliseconds(50));
    }

    [Fact]
    public void PresentInExistingVaultSecretsPassesValidation()
    {
        var options = new PreflightValidationOptions
        {
            Environment = "prod",
            CoreRequiredSettings = ["AZURE_LOCATION"],
            EnabledIntegrations = ["github", "linear"],
            Registry = CreateSampleRegistry(),
            Variables = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["AZURE_LOCATION"] = "westeurope",
                ["OPT_GITHUB_APP_ID"] = "12345",
                ["OPT_LINEAR_CLIENT_ID"] = "linear-client",
            },
            ExistingVaultSecretNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "github-private-key-pem",
                "integrations-linear-client-secret",
            },
        };

        var result = DeploymentPreflightValidator.Validate(options);

        Assert.True(result.IsValid);
        Assert.Empty(result.MissingItems);
    }

    [Fact]
    public void MissingCoreSettingProducesGhVariableSetCommand()
    {
        var options = new PreflightValidationOptions
        {
            Environment = "staging",
            CoreRequiredSettings = ["AZURE_SUBSCRIPTION_ID"],
            GitHubRepository = "acme/platform",
            Variables = new Dictionary<string, string?>(),
        };

        var result = DeploymentPreflightValidator.Validate(options);

        Assert.False(result.IsValid);
        var missing = Assert.Single(result.MissingItems);
        Assert.Equal("Variable", missing.Kind);
        Assert.Equal("gh variable set AZURE_SUBSCRIPTION_ID --env staging --repo acme/platform", missing.Command);
    }
}
