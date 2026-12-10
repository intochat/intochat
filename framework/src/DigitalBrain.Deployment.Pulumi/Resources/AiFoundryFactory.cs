using Pulumi;
using Pulumi.AzureNative.CognitiveServices;
using Pulumi.AzureNative.CognitiveServices.Inputs;
using CognitiveAccount = Pulumi.AzureNative.CognitiveServices.Account;
using CognitiveDeployment = Pulumi.AzureNative.CognitiveServices.Deployment;

namespace DigitalBrain.Deployment.Pulumi;

/// <summary>
/// Declarative specification for one model deployment inside an Azure AI Foundry (<c>AIServices</c>) account.
/// </summary>
public sealed record AiFoundryModelDeploymentSpec(
    string DeploymentName,
    string ModelFormat,
    string ModelName,
    string? ModelVersion = null,
    string SkuName = "GlobalStandard",
    int SkuCapacity = 50);

/// <summary>
/// Declarative configuration for platform-managed Azure AI Foundry provisioning or external binding.
/// </summary>
public sealed record AiFoundryOptions
{
    /// <summary>
    /// When <see langword="true"/> and <see cref="ExistingEndpoint"/> is empty, Pulumi provisions an RBAC-only
    /// (<c>DisableLocalAuth = true</c>) Azure AI Foundry <c>AIServices</c> account + model deployments.
    /// </summary>
    public bool ProvisionManagedAccount { get; init; }

    /// <summary>
    /// Optional Azure region override for the AI Foundry resource (defaults to <c>swedencentral</c>, where
    /// <c>gpt-realtime</c>, <c>gpt-4o-transcribe</c>, <c>text-embedding-3-small</c>, and <c>DeepSeek</c> have GlobalStandard quota).
    /// </summary>
    public string Location { get; init; } = "swedencentral";

    /// <summary>
    /// Optional existing Azure AI Foundry / Azure OpenAI endpoint URL (for example <c>https://my-ai.services.ai.azure.com</c>).
    /// When supplied alongside <see cref="ExistingResourceId"/>, Pulumi binds Entra RBAC + OS env vars without creating a new account.
    /// </summary>
    public string? ExistingEndpoint { get; init; }

    /// <summary>
    /// Optional ARM Resource ID of an existing Azure AI Foundry / Cognitive Services account for deterministic Entra RBAC assignment.
    /// </summary>
    public string? ExistingResourceId { get; init; }

    /// <summary>Default model ID bound to <c>Roles:Cloud:Chat</c>.</summary>
    public string ChatModel { get; init; } = "foundry/DeepSeek-V4.1-Flash";

    /// <summary>Default model ID bound to <c>Roles:Cloud:Fast</c> (Day-0 guest &amp; fast turns).</summary>
    public string FastModel { get; init; } = "foundry/gpt-5.4-mini";

    /// <summary>Default model ID bound to <c>Roles:Cloud:Think</c>.</summary>
    public string ThinkModel { get; init; } = "foundry/o4-mini";

    /// <summary>Default model ID bound to <c>Roles:Cloud:Hear</c>.</summary>
    public string HearModel { get; init; } = "foundry/gpt-4o-mini-transcribe";

    /// <summary>Default model ID bound to <c>Roles:Cloud:Speak</c>.</summary>
    public string SpeakModel { get; init; } = "foundry/gpt-4o-mini-tts";

    /// <summary>Default model ID bound to <c>Roles:Cloud:Talk</c> (LiveKit Realtime Voice).</summary>
    public string TalkModel { get; init; } = "foundry/gpt-realtime";

    /// <summary>Default model ID bound to <c>Roles:Cloud:Embed</c> (1536-dim semantic embeddings).</summary>
    public string EmbedModel { get; init; } = "foundry/text-embedding-3-small";

    /// <summary>Default model ID bound to <c>Roles:Cloud:Image</c>.</summary>
    public string ImageModel { get; init; } = "foundry/gpt-image-1";

    /// <summary>
    /// Model deployments provisioned inside the managed Azure AI Foundry account when <see cref="ProvisionManagedAccount"/> is true.
    /// </summary>
    public IReadOnlyList<AiFoundryModelDeploymentSpec> Deployments { get; init; } = DefaultDeployments;

    public static IReadOnlyList<AiFoundryModelDeploymentSpec> DefaultDeployments { get; } =
    [
        new("DeepSeek-V4.1-Flash", "DeepSeek", "DeepSeek-V4.1-Flash", ModelVersion: "2026-09-10", SkuName: "GlobalStandard", SkuCapacity: 30),
        new("gpt-5.4-mini", "OpenAI", "gpt-5.4-mini", ModelVersion: "2026-03-17", SkuName: "DataZoneStandard", SkuCapacity: 50),
        new("o4-mini", "OpenAI", "o4-mini", ModelVersion: "2025-04-16", SkuName: "GlobalStandard", SkuCapacity: 30),
        new("gpt-4o-mini-transcribe", "OpenAI", "gpt-4o-mini-transcribe", ModelVersion: "2025-12-15", SkuName: "GlobalStandard", SkuCapacity: 50),
        new("gpt-4o-transcribe", "OpenAI", "gpt-4o-transcribe", ModelVersion: "2025-03-20", SkuName: "GlobalStandard", SkuCapacity: 50),
        new("gpt-4o-mini-tts", "OpenAI", "gpt-4o-mini-tts", ModelVersion: "2025-03-20", SkuName: "GlobalStandard", SkuCapacity: 50),
        new("gpt-realtime", "OpenAI", "gpt-realtime", ModelVersion: "2025-08-28", SkuName: "GlobalStandard", SkuCapacity: 20),
        new("text-embedding-3-small", "OpenAI", "text-embedding-3-small", ModelVersion: "1", SkuName: "GlobalStandard", SkuCapacity: 120),
        new("gpt-image-1", "OpenAI", "gpt-image-1", ModelVersion: "2025-04-15", SkuName: "GlobalStandard", SkuCapacity: 10),
    ];
}

/// <summary>
/// Provisioned or bound Azure AI Foundry resources and resolved inference endpoint.
/// </summary>
public sealed record AiFoundryDeploymentResult(
    CognitiveAccount? Account,
    IReadOnlyList<CognitiveDeployment> Deployments,
    Output<string> Endpoint,
    Input<string>? ResourceId);

/// <summary>
/// Typed Pulumi factory for RBAC-authenticated Azure AI Foundry (<c>Microsoft.CognitiveServices/accounts</c> kind <c>AIServices</c>)
/// accounts and serialized model deployments.
/// </summary>
public static class AiFoundryFactory
{
    public static AiFoundryDeploymentResult? CreateOrBind(
        DeploymentNaming naming,
        Input<string> resourceGroupName,
        AiFoundryOptions? aiOptions,
        IReadOnlyDictionary<string, string>? tags = null,
        CustomResourceOptions? options = null,
        string logicalName = "ai-foundry")
    {
        ArgumentNullException.ThrowIfNull(naming);
        ArgumentNullException.ThrowIfNull(resourceGroupName);

        if (aiOptions is null)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(aiOptions.ExistingEndpoint))
        {
            var existingEndpoint = aiOptions.ExistingEndpoint.Trim().TrimEnd('/');
            var existingResourceId = string.IsNullOrWhiteSpace(aiOptions.ExistingResourceId)
                ? null
                : (Input<string>)aiOptions.ExistingResourceId.Trim();
            return new AiFoundryDeploymentResult(
                Account: null,
                Deployments: [],
                Endpoint: Output.Create(existingEndpoint),
                ResourceId: existingResourceId);
        }

        if (!aiOptions.ProvisionManagedAccount)
        {
            return null;
        }

        var region = string.IsNullOrWhiteSpace(aiOptions.Location) ? "swedencentral" : aiOptions.Location.Trim();
        var accountName = naming.AiFoundryAccountName;
        var account = new CognitiveAccount(
            logicalName,
            new AccountArgs
            {
                AccountName = accountName,
                ResourceGroupName = resourceGroupName,
                Location = region,
                Kind = "AIServices",
                Sku = new SkuArgs
                {
                    Name = "S0",
                },
                Properties = new AccountPropertiesArgs
                {
                    CustomSubDomainName = accountName,
                    PublicNetworkAccess = "Enabled",
                    DisableLocalAuth = true,
                },
                Tags = ResourceTagHelper.ToInputMap(tags),
            },
            options);

        // Azure Cognitive Services rejects concurrent PUTs on child deployments under the same account;
        // chain DependsOn sequentially so Pulumi provisions deployments deterministically one-by-one.
        var deployments = new List<CognitiveDeployment>(aiOptions.Deployments.Count);
        Resource previous = account;
        foreach (var spec in aiOptions.Deployments)
        {
            var depOptions = new CustomResourceOptions
            {
                Parent = account,
                DependsOn = { previous },
            };

            var modelArgs = new DeploymentModelArgs
            {
                Format = spec.ModelFormat,
                Name = spec.ModelName,
            };
            if (!string.IsNullOrWhiteSpace(spec.ModelVersion))
            {
                modelArgs.Version = spec.ModelVersion;
            }

            var deployment = new CognitiveDeployment(
                $"{logicalName}-dep-{spec.DeploymentName.ToLowerInvariant().Replace('.', '-')}",
                new DeploymentArgs
                {
                    AccountName = account.Name,
                    ResourceGroupName = resourceGroupName,
                    DeploymentName = spec.DeploymentName,
                    Sku = new SkuArgs
                    {
                        Name = spec.SkuName,
                        Capacity = spec.SkuCapacity,
                    },
                    Properties = new DeploymentPropertiesArgs
                    {
                        Model = modelArgs,
                        VersionUpgradeOption = DeploymentModelVersionUpgradeOption.OnceNewDefaultVersionAvailable,
                    },
                },
                depOptions);

            deployments.Add(deployment);
            previous = deployment;
        }

        var endpoint = Output.Format($"https://{accountName}.cognitiveservices.azure.com");
        return new AiFoundryDeploymentResult(account, deployments, endpoint, account.Id);
    }
}
