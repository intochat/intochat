using Pulumi;
using Pulumi.AzureNative.CognitiveServices;
using Pulumi.AzureNative.CognitiveServices.Inputs;
using CognitiveAccount = Pulumi.AzureNative.CognitiveServices.Account;
using CognitiveDeployment = Pulumi.AzureNative.CognitiveServices.Deployment;

namespace DigitalBrain.Deployment.Pulumi;

public sealed record AiFoundryModelDeploymentSpec(
    string DeploymentName,
    string ModelFormat,
    string ModelName,
    string? ModelVersion = null,
    string SkuName = "GlobalStandard",
    int SkuCapacity = 50);

public sealed record AiFoundryOptions
{
    public bool ProvisionManagedAccount { get; init; }
    public string Location { get; init; } = "swedencentral";
    public string? ExistingEndpoint { get; init; }
    public string? ExistingResourceId { get; init; }
    public IReadOnlyList<AiFoundryModelDeploymentSpec> Deployments { get; init; } = [];
}

public sealed record AiFoundryDeploymentResult(
    CognitiveAccount? Account,
    IReadOnlyList<CognitiveDeployment> Deployments,
    Output<string> Endpoint,
    Input<string>? ResourceId);

public static class AiFoundryFactory
{
    public static AiFoundryDeploymentResult? CreateOrBind(DeploymentNaming naming, Input<string> resourceGroupName, AiFoundryOptions? aiOptions, IReadOnlyDictionary<string, string>? tags = null, CustomResourceOptions? options = null, string logicalName = "ai-foundry")
    {
        ArgumentNullException.ThrowIfNull(naming);
        ArgumentNullException.ThrowIfNull(resourceGroupName);
        if (aiOptions is null) { return null; }
        if (!string.IsNullOrWhiteSpace(aiOptions.ExistingEndpoint)) { return BindExisting(aiOptions); }
        if (!aiOptions.ProvisionManagedAccount) { return null; }

        var accountName = naming.AiFoundryAccountName;
        var account = CreateAccount(logicalName, accountName, resourceGroupName, aiOptions.Location, tags, options);
        var deployments = CreateDeployments(logicalName, resourceGroupName, account, aiOptions.Deployments);
        var endpoint = Output.Format($"https://{accountName}.cognitiveservices.azure.com");
        return new AiFoundryDeploymentResult(account, deployments, endpoint, account.Id);
    }

    private static AiFoundryDeploymentResult BindExisting(AiFoundryOptions aiOptions)
    {
        var existingEndpoint = aiOptions.ExistingEndpoint!.Trim().TrimEnd('/');
        var existingResourceId = string.IsNullOrWhiteSpace(aiOptions.ExistingResourceId) ? null : (Input<string>)aiOptions.ExistingResourceId.Trim();
        return new AiFoundryDeploymentResult(null, [], Output.Create(existingEndpoint), existingResourceId);
    }

    private static CognitiveAccount CreateAccount(string logicalName, string accountName, Input<string> resourceGroupName, string location, IReadOnlyDictionary<string, string>? tags, CustomResourceOptions? options)
    {
        var region = string.IsNullOrWhiteSpace(location) ? "swedencentral" : location.Trim();
        return new CognitiveAccount(logicalName, new AccountArgs
        {
            AccountName = accountName,
            ResourceGroupName = resourceGroupName,
            Location = region,
            Kind = "AIServices",
            Sku = new SkuArgs { Name = "S0" },
            Properties = new AccountPropertiesArgs { CustomSubDomainName = accountName, PublicNetworkAccess = "Enabled", DisableLocalAuth = true },
            Tags = ResourceTagHelper.ToInputMap(tags),
        }, options);
    }

    private static List<CognitiveDeployment> CreateDeployments(string logicalName, Input<string> resourceGroupName, CognitiveAccount account, IReadOnlyList<AiFoundryModelDeploymentSpec> specs)
    {
        var deployments = new List<CognitiveDeployment>(specs.Count);
        global::Pulumi.Resource previous = account;
        foreach (var spec in specs)
        {
            var depOptions = new CustomResourceOptions { Parent = account, DependsOn = { previous } };
            var modelArgs = new DeploymentModelArgs { Format = spec.ModelFormat, Name = spec.ModelName };
            if (!string.IsNullOrWhiteSpace(spec.ModelVersion)) { modelArgs.Version = spec.ModelVersion; }
            var deployment = new CognitiveDeployment($"{logicalName}-dep-{spec.DeploymentName.ToLowerInvariant().Replace('.', '-')}", new DeploymentArgs
            {
                AccountName = account.Name,
                ResourceGroupName = resourceGroupName,
                DeploymentName = spec.DeploymentName,
                Sku = new SkuArgs { Name = spec.SkuName, Capacity = spec.SkuCapacity },
                Properties = new DeploymentPropertiesArgs { Model = modelArgs, VersionUpgradeOption = DeploymentModelVersionUpgradeOption.OnceNewDefaultVersionAvailable },
            }, depOptions);
            deployments.Add(deployment);
            previous = deployment;
        }
        return deployments;
    }
}
