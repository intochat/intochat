using System.Globalization;
using DigitalBrain.Deployment.Pulumi;

namespace IntoChat.OS.Deployment;

public sealed record IntoChatOsStackOptions
{
    public string Prefix { get; init; } = "intochat";
    public required string Environment { get; init; }
    public required string Location { get; init; }
    public required string SubscriptionId { get; init; }
    public string? OsImage { get; init; }
    public string? SandboxImage { get; init; }
    public string? DevBoxImage { get; init; }
    public string? RegistryServer { get; init; }
    public bool ProvisionContainerRegistry { get; init; } = true;
    public bool IncludeSandbox { get; init; } = true;
    public bool IncludeDevBox { get; init; } = true;
    public int WorkspacesShareQuotaGb { get; init; } = 100;
    public double OsCpu { get; init; } = 0.5;
    public string OsMemory { get; init; } = "1Gi";
    public IReadOnlyList<string> EnabledIntegrations { get; init; } = [];
    public IReadOnlyDictionary<string, string?> Secrets { get; init; } = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
    public IReadOnlySet<string>? ExistingVaultSecretNames { get; init; }
    public IReadOnlyDictionary<string, string>? ExtraOsEnvironmentVariables { get; init; }
    public long? ComputeMonthlyBudgetMicros { get; init; }
    public CostGuardrailsOptions? CostGuardrails { get; init; }
    public IReadOnlyDictionary<string, string>? Tags { get; init; }

    public static IntoChatOsStackOptions FromVariables(string environment, IReadOnlyDictionary<string, string?> variables, IReadOnlySet<string>? existingVaultSecretNames = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(environment);
        ArgumentNullException.ThrowIfNull(variables);

        var location = RequireVariable(variables, "AZURE_LOCATION");
        var subscriptionId = RequireVariable(variables, "AZURE_SUBSCRIPTION_ID");
        var registryServer = ResolveRegistryServer(variables);
        return new IntoChatOsStackOptions
        {
            Prefix = GetVariable(variables, "DEPLOYMENT_PREFIX") ?? GetVariable(variables, "INTOCHAT_PREFIX") ?? "intochat",
            Environment = environment.Trim(),
            Location = location,
            SubscriptionId = subscriptionId,
            OsImage = GetVariable(variables, "OS_IMAGE"),
            SandboxImage = GetVariable(variables, "SANDBOX_IMAGE"),
            DevBoxImage = GetVariable(variables, "DEVBOX_IMAGE") ?? GetVariable(variables, "DEVSLOT_IMAGE"),
            RegistryServer = registryServer,
            ProvisionContainerRegistry = string.IsNullOrWhiteSpace(registryServer),
            IncludeSandbox = !string.Equals(GetVariable(variables, "INTOCHAT_INCLUDE_SANDBOX"), "false", StringComparison.OrdinalIgnoreCase),
            IncludeDevBox = !string.Equals(GetVariable(variables, "INTOCHAT_INCLUDE_DEVBOX"), "false", StringComparison.OrdinalIgnoreCase),
            EnabledIntegrations = ParseDelimitedList(GetVariable(variables, "ENABLED_INTEGRATIONS")),
            Secrets = ExtractSecrets(variables),
            ExistingVaultSecretNames = existingVaultSecretNames,
            ExtraOsEnvironmentVariables = ExtractIntegrationSettingEnvVars(variables),
            ComputeMonthlyBudgetMicros = ResolveComputeBudgetMicros(variables),
            CostGuardrails = ResolveCostGuardrails(variables),
        };
    }

    private static string RequireVariable(IReadOnlyDictionary<string, string?> variables, string key)
        => GetVariable(variables, key) ?? throw new InvalidOperationException($"{key} must be configured for IntoChat OS deployment.");

    private static string? GetVariable(IReadOnlyDictionary<string, string?> variables, string key)
        => variables.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

    private static string? ResolveRegistryServer(IReadOnlyDictionary<string, string?> variables)
    {
        var server = GetVariable(variables, "AZURE_CONTAINER_REGISTRY") ?? GetVariable(variables, "ACR_LOGIN_SERVER");
        if (!string.IsNullOrWhiteSpace(server))
        {
            return server;
        }

        var acrName = GetVariable(variables, "AZURE_ACR_NAME");
        return string.IsNullOrWhiteSpace(acrName) ? null : $"{acrName}.azurecr.io";
    }

    private static string[] ParseDelimitedList(string? raw)
        => string.IsNullOrWhiteSpace(raw)
            ? []
            : [.. raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase)];

    private static Dictionary<string, string?> ExtractSecrets(IReadOnlyDictionary<string, string?> variables)
    {
        var secrets = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in variables)
        {
            if (!string.IsNullOrWhiteSpace(value) && key.StartsWith("KV_", StringComparison.OrdinalIgnoreCase) && key.Length > 3)
            {
                secrets[DeploymentPreflightValidator.ToVaultSecretName(key)] = value;
            }
        }

        CopySecretIfPresent(variables, secrets, "INTOCHATOS_MASTER_KEY", IntoChatOsIntegrations.MasterKeySecretName);
        CopySecretIfPresent(variables, secrets, IntoChatOsIntegrations.SandboxEnrollKeyEnvVarName, IntoChatOsIntegrations.SandboxEnrollKeySecretName);
        CopySecretIfPresent(variables, secrets, IntoChatOsIntegrations.DevBoxAgentTokenEnvVarName, IntoChatOsIntegrations.DevBoxAgentTokenSecretName);
        return secrets;
    }

    private static void CopySecretIfPresent(
        IReadOnlyDictionary<string, string?> variables,
        Dictionary<string, string?> secrets,
        string sourceKey,
        string secretName)
    {
        if (GetVariable(variables, sourceKey) is { } value && !secrets.ContainsKey(secretName))
        {
            secrets[secretName] = value;
        }
    }

    private static Dictionary<string, string> ExtractIntegrationSettingEnvVars(IReadOnlyDictionary<string, string?> variables)
    {
        var extra = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in variables)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            if (key.StartsWith("INTOCHATOS__INTEGRATIONS__", StringComparison.OrdinalIgnoreCase)
                || key.StartsWith("CONNECTIONSTRINGS__", StringComparison.OrdinalIgnoreCase))
            {
                extra[key] = value;
            }
            else if (key.StartsWith("IntoChatOS:Integrations:", StringComparison.OrdinalIgnoreCase)
                || key.StartsWith("ConnectionStrings:", StringComparison.OrdinalIgnoreCase))
            {
                extra[key.Replace(":", "__", StringComparison.Ordinal)] = value;
            }
        }

        return extra;
    }

    private static long? ResolveComputeBudgetMicros(IReadOnlyDictionary<string, string?> variables)
    {
        if (GetVariable(variables, "COST_MONTHLY_BUDGET") is not { } raw
            || !double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var dollars)
            || dollars <= 0)
        {
            return null;
        }

        return (long)Math.Round(dollars * 1_000_000d, MidpointRounding.AwayFromZero);
    }

    private static CostGuardrailsOptions? ResolveCostGuardrails(IReadOnlyDictionary<string, string?> variables)
    {
        if (string.Equals(GetVariable(variables, "COST_GUARDRAILS_ENABLED"), "false", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var budget = GetVariable(variables, "COST_MONTHLY_BUDGET") is { } rawBudget
            && double.TryParse(rawBudget, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            && parsed > 0
                ? parsed
                : 100.0;
        return new CostGuardrailsOptions
        {
            MonthlyBudgetAmount = budget,
            AlertEmails = ParseDelimitedList(GetVariable(variables, "COST_ALERT_EMAILS")),
            EnforceConsumptionGuardrails = true,
            MaxContainerCpu = 2.0,
            MaxContainerMemoryGi = 4.0,
            MaxReplicasLimit = 3,
        };
    }
}
