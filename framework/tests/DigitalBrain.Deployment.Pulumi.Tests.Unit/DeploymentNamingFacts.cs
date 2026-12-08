using System.Text.RegularExpressions;

namespace DigitalBrain.Deployment.Pulumi.Tests.Unit;

public sealed partial class DeploymentNamingFacts
{
    private const string SubscriptionA = "11111111-2222-3333-4444-555555555555";
    private const string SubscriptionB = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";

    [Fact]
    public void DifferentSubscriptionsProduceDistinctValidGlobalAzureNames()
    {
        foreach (var (prefix, environment) in new[]
        {
            ("acme", "test"),
            ("synapse", "prod"),
            ("acme-enterprise-platform-v2", "production-westeurope"),
            ("123numeric-start", "staging-long-environment-name"),
        })
        {
            var namingA = new DeploymentNaming(prefix, environment, "westeurope", SubscriptionA);
            var namingB = new DeploymentNaming(prefix, environment, "westeurope", SubscriptionB);

            Assert.NotEqual(namingA.SubscriptionScopeHash, namingB.SubscriptionScopeHash);
            Assert.NotEqual(namingA.KeyVaultName, namingB.KeyVaultName);
            Assert.NotEqual(namingA.StorageAccountName, namingB.StorageAccountName);
            Assert.NotEqual(namingA.ContainerRegistryName, namingB.ContainerRegistryName);

            AssertValidKeyVaultName(namingA.KeyVaultName);
            AssertValidKeyVaultName(namingB.KeyVaultName);
            AssertValidStorageAccountName(namingA.StorageAccountName);
            AssertValidStorageAccountName(namingB.StorageAccountName);
            AssertValidContainerRegistryName(namingA.ContainerRegistryName);
            AssertValidContainerRegistryName(namingB.ContainerRegistryName);
        }
    }

    [Fact]
    public void NamingIsDeterministicAcrossGuidFormatting()
    {
        var canonical = new DeploymentNaming("contoso", "prod", "eastus", SubscriptionA);
        var upperBraced = new DeploymentNaming("contoso", "prod", "eastus", $"{{{SubscriptionA.ToUpperInvariant()}}}");

        Assert.Equal(canonical.SubscriptionId, upperBraced.SubscriptionId);
        Assert.Equal(canonical.SubscriptionScopeHash, upperBraced.SubscriptionScopeHash);
        Assert.Equal(canonical.KeyVaultName, upperBraced.KeyVaultName);
        Assert.Equal(canonical.StorageAccountName, upperBraced.StorageAccountName);
        Assert.Equal(canonical.ContainerRegistryName, upperBraced.ContainerRegistryName);
        Assert.Equal("contoso-prod-rg", canonical.ResourceGroupName);
        Assert.Equal("contoso-prod-aca-env", canonical.ContainerAppsEnvironmentName);
        Assert.Equal("contoso-prod-logs", canonical.LogAnalyticsName);
        Assert.Equal("contoso-prod-os-id", canonical.ManagedIdentityName("os"));
        Assert.Equal("contoso-prod-devbox", canonical.ContainerAppName("devbox"));
    }

    [Fact]
    public void ContainerAppAndPolicyNamesAreClampedToAzureLimits()
    {
        var naming = new DeploymentNaming("very-long-organization-prefix", "production-cluster", "westeurope", SubscriptionA);

        var devbox = naming.ContainerAppName("devbox");
        var policy = naming.PolicyName("deny-dedicated-container-app-environments-and-oversized-skus-forever");

        Assert.InRange(devbox.Length, 1, 32);
        Assert.EndsWith("-devbox", devbox, StringComparison.Ordinal);
        Assert.InRange(policy.Length, 1, 64);
        Assert.False(policy.EndsWith('-'));
    }

    [Fact]
    public void InvalidInputsThrowArgumentException()
    {
        foreach (var (prefix, environment, location, subscriptionId) in new[]
        {
            ("", "prod", "westeurope", SubscriptionA),
            ("Acme", "prod", "westeurope", SubscriptionA),
            ("acme_app", "prod", "westeurope", SubscriptionA),
            ("acme", "PROD", "westeurope", SubscriptionA),
            ("acme", "prod", "", SubscriptionA),
            ("acme", "prod", "westeurope", "not-a-guid"),
        })
        {
            Assert.Throws<ArgumentException>(() => new DeploymentNaming(prefix, environment, location, subscriptionId));
        }
    }

    private static void AssertValidKeyVaultName(string name)
    {
        Assert.InRange(name.Length, 3, 24);
        Assert.True(char.IsAsciiLetter(name[0]), $"KeyVaultName '{name}' must start with an ASCII letter.");
        Assert.Matches(KeyVaultRegex(), name);
    }

    private static void AssertValidStorageAccountName(string name)
    {
        Assert.InRange(name.Length, 3, 24);
        Assert.Matches(StorageAccountRegex(), name);
    }

    private static void AssertValidContainerRegistryName(string name)
    {
        Assert.InRange(name.Length, 5, 50);
        Assert.Matches(ContainerRegistryRegex(), name);
    }

    [GeneratedRegex("^[a-zA-Z][a-zA-Z0-9-]{2,23}$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyVaultRegex();

    [GeneratedRegex("^[a-z0-9]{3,24}$", RegexOptions.CultureInvariant)]
    private static partial Regex StorageAccountRegex();

    [GeneratedRegex("^[a-zA-Z0-9]{5,50}$", RegexOptions.CultureInvariant)]
    private static partial Regex ContainerRegistryRegex();
}
