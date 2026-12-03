using DigitalBrain.Deployment.Pulumi;
using Pulumi;

namespace IntoChat.OS.Deployment;

/// <summary>
/// Declarative integration requirements and Key Vault secret bindings for IntoChat OS deployments.
/// </summary>
public static class IntoChatOsIntegrations
{
    /// <summary>Key Vault secret name for the brain master key.</summary>
    public const string MasterKeySecretName = "master-key";

    /// <summary>Key Vault secret name for Sandbox worker enrollment.</summary>
    public const string SandboxEnrollKeySecretName = "sandbox-enroll-key";

    /// <summary>Key Vault secret name for DevBox agent authentication.</summary>
    public const string DevBoxAgentTokenSecretName = "devbox-agent-token";

    /// <summary>Container environment variable carrying the brain master key.</summary>
    public const string MasterKeyEnvVarName = "IntoChatOS__MasterKey";

    /// <summary>Container environment variable carrying the OS-side Sandbox enrollment key.</summary>
    public const string OsSandboxEnrollKeyEnvVarName = "IntoChatOS__Modules__sandbox__Options__EnrollKey";

    /// <summary>Container environment variable carrying the Sandbox-side enrollment key.</summary>
    public const string SandboxEnrollKeyEnvVarName = "SANDBOX_ENROLL_KEY";

    /// <summary>Container environment variable carrying the OS-side DevBox agent authentication token.</summary>
    public const string OsDevBoxAgentTokenEnvVarName = "INTOCHAT_DEVBOX_AGENT_TOKEN";

    /// <summary>Container environment variable carrying the DevBox-side agent authentication token.</summary>
    public const string DevBoxAgentTokenEnvVarName = "DEVBOX_AGENT_TOKEN";

    /// <summary>Core non-secret deployment variables required by every IntoChat OS Azure stack.</summary>
    public static IReadOnlyList<string> CoreRequiredSettings { get; } =
    [
        "AZURE_SUBSCRIPTION_ID",
        "AZURE_LOCATION",
    ];

    /// <summary>Core secret names required when provisioning IntoChat OS.</summary>
    public static IReadOnlyList<string> CoreRequiredSecrets { get; } =
    [
        MasterKeySecretName,
    ];

    /// <summary>All supported IntoChat OS integration requirements.</summary>
    public static IReadOnlyList<IntegrationRequirement> All { get; } =
    [
        new IntegrationRequirement(
            IntegrationId: "github",
            Scope: TargetAppScope.AppOnly,
            RequiredSettings: ["IntoChatOS:Integrations:github:AppId"],
            RequiredSecrets: ["github-private-key-pem"],
            OptionalSecrets: ["github-client-secret", "github-webhook-secret"]),
        new IntegrationRequirement(
            IntegrationId: "linear",
            Scope: TargetAppScope.AppOnly,
            RequiredSettings: ["IntoChatOS:Integrations:linear:ClientId"],
            RequiredSecrets: ["linear-client-secret"],
            OptionalSecrets: ["linear-api-key"]),
        new IntegrationRequirement(
            IntegrationId: "openai",
            Scope: TargetAppScope.Shared,
            RequiredSettings: [],
            RequiredSecrets: ["openai-api-key"],
            OptionalSecrets: []),
        new IntegrationRequirement(
            IntegrationId: "anthropic",
            Scope: TargetAppScope.Shared,
            RequiredSettings: [],
            RequiredSecrets: ["anthropic-api-key"],
            OptionalSecrets: []),
        new IntegrationRequirement(
            IntegrationId: "google",
            Scope: TargetAppScope.Shared,
            RequiredSettings: [],
            RequiredSecrets: ["google-api-key"],
            OptionalSecrets: []),
        new IntegrationRequirement(
            IntegrationId: "openrouter",
            Scope: TargetAppScope.Shared,
            RequiredSettings: [],
            RequiredSecrets: ["openrouter-api-key"],
            OptionalSecrets: []),
        new IntegrationRequirement(
            IntegrationId: "xai",
            Scope: TargetAppScope.Shared,
            RequiredSettings: [],
            RequiredSecrets: ["xai-api-key"],
            OptionalSecrets: []),
        new IntegrationRequirement(
            IntegrationId: "azure-foundry",
            Scope: TargetAppScope.Shared,
            RequiredSettings: ["IntoChatOS:Integrations:azure-foundry:Endpoint"],
            RequiredSecrets: ["azure-foundry-api-key"],
            OptionalSecrets: []),
        new IntegrationRequirement(
            IntegrationId: "slack",
            Scope: TargetAppScope.AppOnly,
            RequiredSettings: [],
            RequiredSecrets: ["slack-bot-token", "slack-signing-secret"],
            OptionalSecrets: ["slack-app-token"]),
        new IntegrationRequirement(
            IntegrationId: "telegram",
            Scope: TargetAppScope.AppOnly,
            RequiredSettings: [],
            RequiredSecrets: ["telegram-bot-token"],
            OptionalSecrets: ["telegram-webhook-secret"]),
        new IntegrationRequirement(
            IntegrationId: "gmail",
            Scope: TargetAppScope.AppOnly,
            RequiredSettings:
            [
                "IntoChatOS:Integrations:google-pubsub:Audience",
                "IntoChatOS:Integrations:google-pubsub:ServiceAccountEmail",
                "IntoChatOS:Integrations:google-pubsub:TopicName",
            ],
            RequiredSecrets: ["google-oauth-client-id", "google-oauth-client-secret"],
            OptionalSecrets: []),
        new IntegrationRequirement(
            IntegrationId: "google-oauth",
            Scope: TargetAppScope.Shared,
            RequiredSettings: [],
            RequiredSecrets: ["google-oauth-client-id", "google-oauth-client-secret"],
            OptionalSecrets: []),
        new IntegrationRequirement(
            IntegrationId: "qdrant",
            Scope: TargetAppScope.Shared,
            RequiredSettings: ["ConnectionStrings:qdrant"],
            RequiredSecrets: [],
            OptionalSecrets: ["qdrant-api-key"]),
        new IntegrationRequirement(
            IntegrationId: "postgres",
            Scope: TargetAppScope.Shared,
            RequiredSettings: [],
            RequiredSecrets: ["postgres-connection-string"],
            OptionalSecrets: ["postgres-admin-connection"]),
        new IntegrationRequirement(
            IntegrationId: "salesforce",
            Scope: TargetAppScope.AppOnly,
            RequiredSettings: [],
            RequiredSecrets: ["salesforce-consumer-key", "salesforce-consumer-secret"],
            OptionalSecrets: []),
        new IntegrationRequirement(
            IntegrationId: "brave",
            Scope: TargetAppScope.Shared,
            RequiredSettings: [],
            RequiredSecrets: ["brave-api-key"],
            OptionalSecrets: []),
        new IntegrationRequirement(
            IntegrationId: "tavily",
            Scope: TargetAppScope.Shared,
            RequiredSettings: [],
            RequiredSecrets: ["tavily-api-key"],
            OptionalSecrets: []),
    ];

    /// <summary>Creates an <see cref="IntegrationRegistry"/> containing all IntoChat OS integrations.</summary>
    public static IntegrationRegistry CreateRegistry() => new(All);

    /// <summary>Builds <see cref="PreflightValidationOptions"/> for an IntoChat OS deployment.</summary>
    public static PreflightValidationOptions BuildPreflightOptions(
        string environment,
        IEnumerable<string> enabledIntegrations,
        IReadOnlyDictionary<string, string?> variables,
        bool includeSandbox = true,
        IReadOnlySet<string>? existingVaultSecretNames = null,
        string? gitHubRepository = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(environment);
        ArgumentNullException.ThrowIfNull(enabledIntegrations);
        ArgumentNullException.ThrowIfNull(variables);

        var coreSecrets = includeSandbox
            ? new[] { MasterKeySecretName, SandboxEnrollKeySecretName }
            : [MasterKeySecretName];

        return new PreflightValidationOptions
        {
            Environment = environment,
            CoreRequiredSettings = CoreRequiredSettings,
            CoreRequiredSecrets = coreSecrets,
            EnabledIntegrations = [.. enabledIntegrations],
            Registry = CreateRegistry(),
            Variables = variables,
            ExistingVaultSecretNames = existingVaultSecretNames,
            GitHubRepository = gitHubRepository,
            FailOnUnknownIntegration = true,
        };
    }

    /// <summary>Resolves the container environment variable name for a Key Vault integration secret.</summary>
    public static string ResolveSecretEnvVarName(string secretName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secretName);
        var vaultName = DeploymentPreflightValidator.ToVaultSecretName(secretName);
        return vaultName switch
        {
            "github-private-key-pem" => "IntoChatOS__Integrations__github__PrivateKeyPem",
            "github-client-secret" => "IntoChatOS__Integrations__github__ClientSecret",
            "github-webhook-secret" => "IntoChatOS__Integrations__github__WebhookSecret",
            "linear-client-secret" => "IntoChatOS__Integrations__linear__ClientSecret",
            "linear-api-key" => "IntoChatOS__Integrations__linear__ApiKey",
            "openai-api-key" => "IntoChatOS__Integrations__openai__ApiKey",
            "anthropic-api-key" => "IntoChatOS__Integrations__anthropic__ApiKey",
            "google-api-key" => "IntoChatOS__Integrations__google__ApiKey",
            "openrouter-api-key" => "IntoChatOS__Integrations__openrouter__ApiKey",
            "xai-api-key" => "IntoChatOS__Integrations__xai__ApiKey",
            "azure-foundry-api-key" => "IntoChatOS__Integrations__azure-foundry__ApiKey",
            "slack-bot-token" => "IntoChatOS__Integrations__slack__BotToken",
            "slack-signing-secret" => "IntoChatOS__Integrations__slack__SigningSecret",
            "slack-app-token" => "IntoChatOS__Integrations__slack__AppToken",
            "telegram-bot-token" => "IntoChatOS__Integrations__telegram__BotToken",
            "telegram-webhook-secret" => "IntoChatOS__Integrations__telegram__WebhookSecret",
            "google-oauth-client-id" => "IntoChatOS__Integrations__google-oauth__ClientId",
            "google-oauth-client-secret" => "IntoChatOS__Integrations__google-oauth__ClientSecret",
            "qdrant-api-key" => "IntoChatOS__Integrations__qdrant__ApiKey",
            "postgres-connection-string" => "IntoChatOS__Integrations__postgres__ConnectionString",
            "postgres-admin-connection" => "IntoChatOS__Integrations__postgres__AdminConnection",
            "salesforce-consumer-key" => "IntoChatOS__Integrations__salesforce__ConsumerKey",
            "salesforce-consumer-secret" => "IntoChatOS__Integrations__salesforce__ConsumerSecret",
            "brave-api-key" => "IntoChatOS__Integrations__brave__ApiKey",
            "tavily-api-key" => "IntoChatOS__Integrations__tavily__ApiKey",
            _ => $"IntoChatOS__Secrets__{vaultName.Replace('-', '_')}",
        };
    }

    /// <summary>
    /// Builds scoped <see cref="ContainerSecretReference"/> bindings for enabled integrations whose
    /// secrets are supplied or already present in Key Vault.
    /// </summary>
    public static IReadOnlyList<ContainerSecretReference> BuildIntegrationSecretReferences(
        IntegrationRegistry registry,
        IEnumerable<string> enabledIntegrations,
        Input<string> vaultUri,
        IReadOnlyDictionary<string, string?> suppliedSecrets,
        IReadOnlySet<string>? existingVaultSecretNames = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(enabledIntegrations);
        ArgumentNullException.ThrowIfNull(vaultUri);
        ArgumentNullException.ThrowIfNull(suppliedSecrets);

        var requirements = registry.ResolveEnabled(enabledIntegrations, ignoreUnknown: false);
        var refs = new List<ContainerSecretReference>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var requirement in requirements)
        {
            foreach (var requiredSecret in requirement.RequiredSecrets)
            {
                AddSecretRef(requiredSecret, requirement.Scope, vaultUri, refs, seen);
            }

            foreach (var optionalSecret in requirement.OptionalSecrets)
            {
                var vaultName = DeploymentPreflightValidator.ToVaultSecretName(optionalSecret);
                var ghName = DeploymentPreflightValidator.ToGitHubSecretName(optionalSecret);
                var isSupplied = HasSecretValue(suppliedSecrets, optionalSecret)
                    || HasSecretValue(suppliedSecrets, vaultName)
                    || HasSecretValue(suppliedSecrets, ghName);
                var isInVault = existingVaultSecretNames is not null
                    && (existingVaultSecretNames.Contains(vaultName) || existingVaultSecretNames.Contains(ghName));

                if (isSupplied || isInVault)
                {
                    AddSecretRef(optionalSecret, requirement.Scope, vaultUri, refs, seen);
                }
            }
        }

        return refs;
    }

    private static void AddSecretRef(
        string secretName,
        TargetAppScope scope,
        Input<string> vaultUri,
        List<ContainerSecretReference> refs,
        HashSet<string> seen)
    {
        var vaultSecretName = DeploymentPreflightValidator.ToVaultSecretName(secretName);
        if (!seen.Add(vaultSecretName))
        {
            return;
        }

        refs.Add(new ContainerSecretReference(
            SecretName: vaultSecretName,
            EnvVarName: ResolveSecretEnvVarName(vaultSecretName),
            VaultSecretUri: KeyVaultSecretManager.BuildSecretUri(vaultUri, vaultSecretName),
            Scope: scope));
    }

    private static bool HasSecretValue(IReadOnlyDictionary<string, string?> secrets, string key)
        => secrets.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value);
}
