using System.Collections.Frozen;
using DigitalBrain.Deployment.Pulumi;
using Pulumi;

namespace IntoChat.OS.Deployment;

public static class IntoChatOsIntegrations
{
    public const string MasterKeySecretName = "master-key";
    public const string SandboxEnrollKeySecretName = "sandbox-enroll-key";
    public const string DevBoxAgentTokenSecretName = "devbox-agent-token";
    public const string MasterKeyEnvVarName = "IntoChatOS__MasterKey";
    public const string OsSandboxEnrollKeyEnvVarName = "IntoChatOS__Modules__sandbox__Options__EnrollKey";
    public const string SandboxEnrollKeyEnvVarName = "SANDBOX_ENROLL_KEY";
    public const string OsDevBoxAgentTokenEnvVarName = "INTOCHAT_DEVBOX_AGENT_TOKEN";
    public const string DevBoxAgentTokenEnvVarName = "DEVBOX_AGENT_TOKEN";

    private static readonly FrozenDictionary<string, string> SecretEnvVarMap = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["github-private-key-pem"] = "IntoChatOS__Integrations__github__PrivateKeyPem",
        ["github-client-secret"] = "IntoChatOS__Integrations__github__ClientSecret",
        ["github-webhook-secret"] = "IntoChatOS__Integrations__github__WebhookSecret",
        ["linear-client-secret"] = "IntoChatOS__Integrations__linear__ClientSecret",
        ["linear-api-key"] = "IntoChatOS__Integrations__linear__ApiKey",
        ["openai-api-key"] = "IntoChatOS__Integrations__openai__ApiKey",
        ["anthropic-api-key"] = "IntoChatOS__Integrations__anthropic__ApiKey",
        ["google-api-key"] = "IntoChatOS__Integrations__google__ApiKey",
        ["openrouter-api-key"] = "IntoChatOS__Integrations__openrouter__ApiKey",
        ["xai-api-key"] = "IntoChatOS__Integrations__xai__ApiKey",
        ["azure-foundry-api-key"] = "IntoChatOS__Integrations__azure-foundry__ApiKey",
        ["slack-bot-token"] = "IntoChatOS__Integrations__slack__BotToken",
        ["slack-signing-secret"] = "IntoChatOS__Integrations__slack__SigningSecret",
        ["slack-app-token"] = "IntoChatOS__Integrations__slack__AppToken",
        ["telegram-bot-token"] = "IntoChatOS__Integrations__telegram__BotToken",
        ["telegram-webhook-secret"] = "IntoChatOS__Integrations__telegram__WebhookSecret",
        ["google-oauth-client-id"] = "IntoChatOS__Integrations__google-oauth__ClientId",
        ["google-oauth-client-secret"] = "IntoChatOS__Integrations__google-oauth__ClientSecret",
        ["qdrant-api-key"] = "IntoChatOS__Integrations__qdrant__ApiKey",
        ["postgres-connection-string"] = "IntoChatOS__Integrations__postgres__ConnectionString",
        ["postgres-admin-connection"] = "IntoChatOS__Integrations__postgres__AdminConnection",
        ["salesforce-consumer-key"] = "IntoChatOS__Integrations__salesforce__ConsumerKey",
        ["salesforce-consumer-secret"] = "IntoChatOS__Integrations__salesforce__ConsumerSecret",
        ["brave-api-key"] = "IntoChatOS__Integrations__brave__ApiKey",
        ["tavily-api-key"] = "IntoChatOS__Integrations__tavily__ApiKey",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public static IReadOnlyList<string> CoreRequiredSettings { get; } =
    [
        "AZURE_SUBSCRIPTION_ID",
        "AZURE_LOCATION",
    ];

    public static IReadOnlyList<string> CoreRequiredSecrets { get; } =
    [
        MasterKeySecretName,
    ];

    public static IReadOnlyList<IntegrationRequirement> All { get; } =
    [
        new("github", TargetAppScope.AppOnly, ["IntoChatOS:Integrations:github:AppId"], ["github-private-key-pem"], ["github-client-secret", "github-webhook-secret"]),
        new("linear", TargetAppScope.AppOnly, ["IntoChatOS:Integrations:linear:ClientId"], ["linear-client-secret"], ["linear-api-key"]),
        new("openai", TargetAppScope.Shared, [], ["openai-api-key"], []),
        new("anthropic", TargetAppScope.Shared, [], ["anthropic-api-key"], []),
        new("google", TargetAppScope.Shared, [], ["google-api-key"], []),
        new("openrouter", TargetAppScope.Shared, [], ["openrouter-api-key"], []),
        new("xai", TargetAppScope.Shared, [], ["xai-api-key"], []),
        new("azure-foundry", TargetAppScope.Shared, ["IntoChatOS:Integrations:azure-foundry:Endpoint"], ["azure-foundry-api-key"], []),
        new("slack", TargetAppScope.AppOnly, [], ["slack-bot-token", "slack-signing-secret"], ["slack-app-token"]),
        new("telegram", TargetAppScope.AppOnly, [], ["telegram-bot-token"], ["telegram-webhook-secret"]),
        new("gmail", TargetAppScope.AppOnly, ["IntoChatOS:Integrations:google-pubsub:Audience", "IntoChatOS:Integrations:google-pubsub:ServiceAccountEmail", "IntoChatOS:Integrations:google-pubsub:TopicName"], ["google-oauth-client-id", "google-oauth-client-secret"], []),
        new("google-oauth", TargetAppScope.Shared, [], ["google-oauth-client-id", "google-oauth-client-secret"], []),
        new("qdrant", TargetAppScope.Shared, ["ConnectionStrings:qdrant"], [], ["qdrant-api-key"]),
        new("postgres", TargetAppScope.Shared, [], ["postgres-connection-string"], ["postgres-admin-connection"]),
        new("salesforce", TargetAppScope.AppOnly, [], ["salesforce-consumer-key", "salesforce-consumer-secret"], []),
        new("brave", TargetAppScope.Shared, [], ["brave-api-key"], []),
        new("tavily", TargetAppScope.Shared, [], ["tavily-api-key"], []),
    ];

    public static IntegrationRegistry CreateRegistry() => new(All);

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

        return new PreflightValidationOptions
        {
            Environment = environment,
            CoreRequiredSettings = CoreRequiredSettings,
            CoreRequiredSecrets = includeSandbox ? [MasterKeySecretName, SandboxEnrollKeySecretName] : [MasterKeySecretName],
            EnabledIntegrations = [.. enabledIntegrations],
            Registry = CreateRegistry(),
            Variables = variables,
            ExistingVaultSecretNames = existingVaultSecretNames,
            GitHubRepository = gitHubRepository,
            FailOnUnknownIntegration = true,
        };
    }

    public static string ResolveSecretEnvVarName(string secretName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secretName);
        var vaultName = DeploymentPreflightValidator.ToVaultSecretName(secretName);
        return SecretEnvVarMap.TryGetValue(vaultName, out var envName)
            ? envName
            : $"IntoChatOS__Secrets__{vaultName.Replace('-', '_')}";
    }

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

        var refs = new List<ContainerSecretReference>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var requirement in registry.ResolveEnabled(enabledIntegrations, ignoreUnknown: false))
        {
            AddRequirementSecrets(requirement, vaultUri, suppliedSecrets, existingVaultSecretNames, refs, seen);
        }

        return refs;
    }

    private static void AddRequirementSecrets(
        IntegrationRequirement requirement,
        Input<string> vaultUri,
        IReadOnlyDictionary<string, string?> suppliedSecrets,
        IReadOnlySet<string>? existingVaultSecretNames,
        List<ContainerSecretReference> refs,
        HashSet<string> seen)
    {
        foreach (var requiredSecret in requirement.RequiredSecrets)
        {
            AddSecretRef(requiredSecret, requirement.Scope, vaultUri, refs, seen);
        }

        foreach (var optionalSecret in requirement.OptionalSecrets)
        {
            if (IsOptionalSecretPresent(optionalSecret, suppliedSecrets, existingVaultSecretNames))
            {
                AddSecretRef(optionalSecret, requirement.Scope, vaultUri, refs, seen);
            }
        }
    }

    private static bool IsOptionalSecretPresent(
        string optionalSecret,
        IReadOnlyDictionary<string, string?> suppliedSecrets,
        IReadOnlySet<string>? existingVaultSecretNames)
    {
        var vaultName = DeploymentPreflightValidator.ToVaultSecretName(optionalSecret);
        var ghName = DeploymentPreflightValidator.ToGitHubSecretName(optionalSecret);
        return HasSecretValue(suppliedSecrets, optionalSecret)
            || HasSecretValue(suppliedSecrets, vaultName)
            || HasSecretValue(suppliedSecrets, ghName)
            || (existingVaultSecretNames is not null
                && (existingVaultSecretNames.Contains(vaultName) || existingVaultSecretNames.Contains(ghName)));
    }

    private static void AddSecretRef(
        string secretName,
        TargetAppScope scope,
        Input<string> vaultUri,
        List<ContainerSecretReference> refs,
        HashSet<string> seen)
    {
        var vaultSecretName = DeploymentPreflightValidator.ToVaultSecretName(secretName);
        if (seen.Add(vaultSecretName))
        {
            refs.Add(new ContainerSecretReference(
                vaultSecretName,
                ResolveSecretEnvVarName(vaultSecretName),
                KeyVaultSecretManager.BuildSecretUri(vaultUri, vaultSecretName),
                scope));
        }
    }

    private static bool HasSecretValue(IReadOnlyDictionary<string, string?> secrets, string key)
        => secrets.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value);
}
