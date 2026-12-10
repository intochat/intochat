using System.Globalization;
using DigitalBrain.Deployment.Pulumi;
using Pulumi;
using Pulumi.AzureNative.App;
using Pulumi.AzureNative.Authorization;
using Pulumi.AzureNative.ContainerRegistry;
using Pulumi.AzureNative.KeyVault;
using Pulumi.AzureNative.ManagedIdentity;
using Pulumi.AzureNative.OperationalInsights;
using Pulumi.AzureNative.Resources;

namespace IntoChat.OS.Deployment;

/// <summary>
/// Declarative configuration for provisioning the self-hostable IntoChat OS Azure stack.
/// All values are parameterized at deployment time with zero hardcoded personal or environment identifiers.
/// </summary>
public sealed record IntoChatOsStackOptions
{
    /// <summary>Normalized deployment prefix (<c>[a-z0-9-]</c>).</summary>
    public string Prefix { get; init; } = "intochat";

    /// <summary>Target environment / Pulumi stack name (e.g. <c>test</c>, <c>staging</c>, <c>prod</c>).</summary>
    public required string Environment { get; init; }

    /// <summary>Azure region name (e.g. <c>polandcentral</c>, <c>westeurope</c>).</summary>
    public required string Location { get; init; }

    /// <summary>Azure subscription GUID.</summary>
    public required string SubscriptionId { get; init; }

    /// <summary>Container image for <c>{stem}-os</c>. Defaults to <c>{registry}/os:latest</c> when omitted.</summary>
    public string? OsImage { get; init; }

    /// <summary>Container image for <c>{stem}-sandbox</c>. Defaults to <c>{registry}/sandbox:latest</c> when omitted.</summary>
    public string? SandboxImage { get; init; }

    /// <summary>Container image for <c>{stem}-devbox</c>. Defaults to <c>{registry}/devbox:latest</c> when omitted.</summary>
    public string? DevBoxImage { get; init; }

    /// <summary>Optional external container registry login server (e.g. <c>myregistry.azurecr.io</c>).</summary>
    public string? RegistryServer { get; init; }

    /// <summary>When <see langword="true"/> and <see cref="RegistryServer"/> is unset, provisions an ACR in the RG.</summary>
    public bool ProvisionContainerRegistry { get; init; } = true;

    /// <summary>When <see langword="true"/>, deploys the internal scale-to-zero <c>{stem}-sandbox</c> Container App.</summary>
    public bool IncludeSandbox { get; init; } = true;

    /// <summary>When <see langword="true"/>, deploys the scale-to-zero <c>{stem}-devbox</c> Container App mounting <c>/workspaces</c>.</summary>
    public bool IncludeDevBox { get; init; } = true;

    /// <summary>Azure Files quota (in GiB) for the persistent <c>workspaces</c> share.</summary>
    public int WorkspacesShareQuotaGb { get; init; } = 100;

    /// <summary>vCPU cores allocated to <c>{stem}-os</c>.</summary>
    public double OsCpu { get; init; } = 0.5;

    /// <summary>Memory allocated to <c>{stem}-os</c>.</summary>
    public string OsMemory { get; init; } = "1Gi";

    /// <summary>Enabled integration IDs resolved through <see cref="IntoChatOsIntegrations"/>.</summary>
    public IReadOnlyList<string> EnabledIntegrations { get; init; } = [];

    /// <summary>Secret values keyed by Key Vault secret name (or <c>KV_*</c> env name) to write into Key Vault.</summary>
    public IReadOnlyDictionary<string, string?> Secrets { get; init; } = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Optional set of secret names already stored in the target Key Vault.</summary>
    public IReadOnlySet<string>? ExistingVaultSecretNames { get; init; }

    /// <summary>Additional non-secret environment variables injected into <c>{stem}-os</c>.</summary>
    public IReadOnlyDictionary<string, string>? ExtraOsEnvironmentVariables { get; init; }

    /// <summary>
    /// Deployment-wide monthly compute cap in micro-credits (1,000,000 = $1.00) derived from
    /// <c>COST_MONTHLY_BUDGET</c> dollars. Null when the budget is absent or zero, so the module default applies.
    /// </summary>
    public long? ComputeMonthlyBudgetMicros { get; init; }

    /// <summary>Optional RG-scoped budget and Consumption ACA cost guardrails.</summary>
    public CostGuardrailsOptions? CostGuardrails { get; init; }

    /// <summary>Optional Azure resource tags merged with deployment metadata tags.</summary>
    public IReadOnlyDictionary<string, string>? Tags { get; init; }

    /// <summary>
    /// Builds <see cref="IntoChatOsStackOptions"/> from environment or configuration variables without any hardcoded
    /// subscription IDs, domains, emails, or personal resource groups.
    /// </summary>
    public static IntoChatOsStackOptions FromVariables(
        string environment,
        IReadOnlyDictionary<string, string?> variables,
        IReadOnlySet<string>? existingVaultSecretNames = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(environment);
        ArgumentNullException.ThrowIfNull(variables);

        var location = GetVariable(variables, "AZURE_LOCATION")
            ?? throw new InvalidOperationException("AZURE_LOCATION must be configured for IntoChat OS deployment.");
        var subscriptionId = GetVariable(variables, "AZURE_SUBSCRIPTION_ID")
            ?? throw new InvalidOperationException("AZURE_SUBSCRIPTION_ID must be configured for IntoChat OS deployment.");

        var prefix = GetVariable(variables, "DEPLOYMENT_PREFIX")
            ?? GetVariable(variables, "INTOCHAT_PREFIX")
            ?? "intochat";

        var registryServer = ResolveRegistryServer(variables);
        var enabledIntegrations = ParseDelimitedList(GetVariable(variables, "ENABLED_INTEGRATIONS"));
        var secrets = ExtractSecrets(variables);
        var extraOsEnv = ExtractIntegrationSettingEnvVars(variables);
        var costGuardrails = ResolveCostGuardrails(variables);

        var includeSandbox = !string.Equals(GetVariable(variables, "INTOCHAT_INCLUDE_SANDBOX"), "false", StringComparison.OrdinalIgnoreCase);
        var includeDevBox = !string.Equals(GetVariable(variables, "INTOCHAT_INCLUDE_DEVBOX"), "false", StringComparison.OrdinalIgnoreCase);

        return new IntoChatOsStackOptions
        {
            Prefix = prefix,
            Environment = environment.Trim(),
            Location = location,
            SubscriptionId = subscriptionId,
            OsImage = GetVariable(variables, "OS_IMAGE"),
            SandboxImage = GetVariable(variables, "SANDBOX_IMAGE"),
            DevBoxImage = GetVariable(variables, "DEVBOX_IMAGE") ?? GetVariable(variables, "DEVSLOT_IMAGE"),
            RegistryServer = registryServer,
            ProvisionContainerRegistry = string.IsNullOrWhiteSpace(registryServer),
            IncludeSandbox = includeSandbox,
            IncludeDevBox = includeDevBox,
            EnabledIntegrations = enabledIntegrations,
            Secrets = secrets,
            ExistingVaultSecretNames = existingVaultSecretNames,
            ExtraOsEnvironmentVariables = extraOsEnv,
            ComputeMonthlyBudgetMicros = ResolveComputeBudgetMicros(variables),
            CostGuardrails = costGuardrails,
        };
    }

    private static string? GetVariable(IReadOnlyDictionary<string, string?> variables, string key)
        => variables.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : null;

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
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        return
        [
            .. raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase),
        ];
    }

    private static Dictionary<string, string?> ExtractSecrets(IReadOnlyDictionary<string, string?> variables)
    {
        var secrets = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in variables)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            if (key.StartsWith("KV_", StringComparison.OrdinalIgnoreCase) && key.Length > 3)
            {
                secrets[DeploymentPreflightValidator.ToVaultSecretName(key)] = value;
            }
        }

        if (GetVariable(variables, "INTOCHATOS_MASTER_KEY") is { } masterKey
            && !secrets.ContainsKey(IntoChatOsIntegrations.MasterKeySecretName))
        {
            secrets[IntoChatOsIntegrations.MasterKeySecretName] = masterKey;
        }

        if (GetVariable(variables, IntoChatOsIntegrations.SandboxEnrollKeyEnvVarName) is { } sandboxKey
            && !secrets.ContainsKey(IntoChatOsIntegrations.SandboxEnrollKeySecretName))
        {
            secrets[IntoChatOsIntegrations.SandboxEnrollKeySecretName] = sandboxKey;
        }

        if (GetVariable(variables, IntoChatOsIntegrations.DevBoxAgentTokenEnvVarName) is { } devBoxToken
            && !secrets.ContainsKey(IntoChatOsIntegrations.DevBoxAgentTokenSecretName))
        {
            secrets[IntoChatOsIntegrations.DevBoxAgentTokenSecretName] = devBoxToken;
        }

        return secrets;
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

        var emails = ParseDelimitedList(GetVariable(variables, "COST_ALERT_EMAILS"));
        var budget = 100.0;
        if (GetVariable(variables, "COST_MONTHLY_BUDGET") is { } rawBudget
            && double.TryParse(rawBudget, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedBudget)
            && parsedBudget > 0)
        {
            budget = parsedBudget;
        }

        return new CostGuardrailsOptions
        {
            MonthlyBudgetAmount = budget,
            AlertEmails = emails,
            EnforceConsumptionGuardrails = true,
            MaxContainerCpu = 2.0,
            MaxContainerMemoryGi = 4.0,
            MaxReplicasLimit = 3,
        };
    }
}

/// <summary>
/// Provisioned Azure resources for an IntoChat OS Pulumi deployment.
/// </summary>
public sealed record IntoChatOsStackResources(
    DeploymentNaming Naming,
    ResourceGroup ResourceGroup,
    UserAssignedIdentity OsIdentity,
    UserAssignedIdentity? SandboxIdentity,
    UserAssignedIdentity? DevBoxIdentity,
    Workspace LogAnalytics,
    StorageAccountDeployment Storage,
    Registry? ContainerRegistry,
    Vault KeyVault,
    ManagedEnvironment ContainerAppsEnvironment,
    ManagedEnvironmentsStorage WorkspacesStorage,
    ContainerApp OsApp,
    ContainerApp? SandboxApp,
    ContainerApp? DevBoxApp,
    CostGuardrailsResult? CostGuardrails);

/// <summary>
/// Self-hostable C# Pulumi Azure Native stack for IntoChat OS (<c>{stem}-os</c>,
/// <c>{stem}-sandbox</c>, and scale-to-zero <c>{stem}-devbox</c> with <c>/workspaces</c>).
/// </summary>
public static class IntoChatOsStack
{
    /// <summary>Container filesystem mount path for the persistent <c>workspaces</c> Azure Files share.</summary>
    public const string WorkspacesMountPath = "/workspaces";

    /// <summary>
    /// Creates an inline Pulumi program callback suitable for <see cref="PulumiAspireExtensions"/>.
    /// </summary>
    public static Func<IDictionary<string, object?>> CreateProgram(Func<IntoChatOsStackOptions> optionsFactory)
    {
        ArgumentNullException.ThrowIfNull(optionsFactory);
        return () =>
        {
            var (_, outputs) = Deploy(optionsFactory());
            return outputs;
        };
    }

    /// <summary>
    /// Declares all IntoChat OS Azure resources and returns both the strongly typed resource handles and stack outputs.
    /// </summary>
    public static (IntoChatOsStackResources Resources, Dictionary<string, object?> Outputs) Deploy(IntoChatOsStackOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Environment);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Location);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.SubscriptionId);

        var naming = new DeploymentNaming(options.Prefix, options.Environment, options.Location, options.SubscriptionId);
        var tags = BuildTags(naming, options.Tags);

        var resourceGroup = ResourceGroupFactory.Create(naming, tags);
        var osIdentity = ManagedIdentityFactory.Create(naming, "os", resourceGroup.Name, tags);
        var sandboxIdentity = options.IncludeSandbox
            ? ManagedIdentityFactory.Create(naming, "sandbox", resourceGroup.Name, tags)
            : null;
        var devboxIdentity = options.IncludeDevBox
            ? ManagedIdentityFactory.Create(naming, "devbox", resourceGroup.Name, tags)
            : null;

        var logAnalytics = LogAnalyticsFactory.Create(naming, resourceGroup.Name, tags: tags);
        var logSharedKey = LogAnalyticsFactory.GetPrimarySharedKey(resourceGroup.Name, logAnalytics.Name);

        var storage = StorageAccountFactory.Create(
            naming,
            resourceGroup.Name,
            fileShareName: StorageAccountFactory.DefaultWorkspacesShareName,
            fileShareQuotaGb: options.WorkspacesShareQuotaGb,
            tags: tags);

        var registry = options.ProvisionContainerRegistry && string.IsNullOrWhiteSpace(options.RegistryServer)
            ? ContainerRegistryFactory.Create(naming, resourceGroup.Name, adminUserEnabled: false, tags: tags)
            : null;

        Input<string>? registryServer = null;
        if (!string.IsNullOrWhiteSpace(options.RegistryServer))
        {
            registryServer = options.RegistryServer.Trim();
        }
        else if (registry is not null)
        {
            registryServer = registry.LoginServer!;
        }

        var keyVault = KeyVaultFactory.Create(naming, resourceGroup.Name, tags: tags);
        var vaultUri = keyVault.Properties.Apply(
            properties => !string.IsNullOrWhiteSpace(properties.VaultUri)
                ? properties.VaultUri
                : $"https://{naming.KeyVaultName}.vault.azure.net/");

        var normalizedSecrets = NormalizeSecrets(options.Secrets);
        var writtenSecrets = KeyVaultSecretManager.CreateOrUpdateSecrets(
            resourceGroup.Name,
            keyVault.Name,
            normalizedSecrets,
            new CustomResourceOptions { DependsOn = { keyVault } });

        var sandboxSecrets = options.IncludeSandbox
            ? BuildSandboxSecretReferences(vaultUri, normalizedSecrets, writtenSecrets, options.ExistingVaultSecretNames)
            : [];
        var devboxSecrets = options.IncludeDevBox
            ? BuildDevBoxSecretReferences(vaultUri, normalizedSecrets, writtenSecrets, options.ExistingVaultSecretNames)
            : [];

        var roleAssignments = new List<RoleAssignment>
        {
            RoleAssignmentFactory.AssignKeyVaultSecretsUser(
                "role-os-kv-secrets",
                $"{naming.Stem}-os-kv",
                keyVault.Id,
                osIdentity.PrincipalId,
                naming.SubscriptionId),
        };
        roleAssignments.AddRange(RoleAssignmentFactory.AssignStandardStorageDataRoles(
            "role-os-storage",
            $"{naming.Stem}-os-storage",
            storage.Account.Id,
            osIdentity.PrincipalId,
            naming.SubscriptionId));

        if (registry is not null)
        {
            roleAssignments.Add(RoleAssignmentFactory.AssignAcrPull(
                "role-os-acr-pull",
                $"{naming.Stem}-os-acr",
                registry.Id,
                osIdentity.PrincipalId,
                naming.SubscriptionId));
        }

        var sandboxRoleAssignments = new List<RoleAssignment>();
        if (sandboxIdentity is not null)
        {
            if (sandboxSecrets.Count > 0)
            {
                sandboxRoleAssignments.Add(RoleAssignmentFactory.AssignKeyVaultSecretsUser(
                    "role-sandbox-kv-secrets",
                    $"{naming.Stem}-sandbox-kv",
                    keyVault.Id,
                    sandboxIdentity.PrincipalId,
                    naming.SubscriptionId));
            }

            if (registry is not null)
            {
                sandboxRoleAssignments.Add(RoleAssignmentFactory.AssignAcrPull(
                    "role-sandbox-acr-pull",
                    $"{naming.Stem}-sandbox-acr",
                    registry.Id,
                    sandboxIdentity.PrincipalId,
                    naming.SubscriptionId));
            }
        }

        var devboxRoleAssignments = new List<RoleAssignment>();
        if (devboxIdentity is not null)
        {
            if (devboxSecrets.Count > 0)
            {
                devboxRoleAssignments.Add(RoleAssignmentFactory.AssignKeyVaultSecretsUser(
                    "role-devbox-kv-secrets",
                    $"{naming.Stem}-devbox-kv",
                    keyVault.Id,
                    devboxIdentity.PrincipalId,
                    naming.SubscriptionId));
            }

            if (registry is not null)
            {
                devboxRoleAssignments.Add(RoleAssignmentFactory.AssignAcrPull(
                    "role-devbox-acr-pull",
                    $"{naming.Stem}-devbox-acr",
                    registry.Id,
                    devboxIdentity.PrincipalId,
                    naming.SubscriptionId));
            }
        }

        var acaEnv = ContainerAppsEnvironmentFactory.Create(
            naming,
            resourceGroup.Name,
            logAnalytics.CustomerId,
            logSharedKey,
            tags: tags);

        var workspacesStorage = ContainerAppsEnvironmentFactory.AttachAzureFilesStorage(
            "aca-storage-workspaces",
            resourceGroup.Name,
            acaEnv.Name,
            StorageAccountFactory.DefaultWorkspacesShareName,
            storage.Account.Name,
            storage.PrimaryKey,
            StorageAccountFactory.DefaultWorkspacesShareName);

        var secretReferences = BuildOsSecretReferences(options, vaultUri, normalizedSecrets, writtenSecrets);
        var osEnv = BuildOsEnvironmentVariables(naming, osIdentity, storage, vaultUri, options);

        var osOptions = new CustomResourceOptions { DependsOn = { workspacesStorage } };
        foreach (var role in roleAssignments)
        {
            osOptions.DependsOn.Add(role);
        }

        var osImage = ResolveImage(options.OsImage, registryServer, "os:latest");
        var osApp = ContainerAppFactory.Create(
            resourceGroup.Name,
            naming.Location,
            acaEnv.Id,
            osIdentity.Id,
            new ContainerAppDefinition
            {
                LogicalName = "container-app-os",
                AppName = naming.ContainerAppName("os"),
                Role = "os",
                Image = osImage,
                Cpu = options.OsCpu,
                Memory = options.OsMemory,
                MinReplicas = 1,
                MaxReplicas = 1,
                IngressEnabled = true,
                ExternalIngress = true,
                RegistryServer = registryServer,
                EnvironmentVariables = osEnv,
                SecretReferences = secretReferences,
                VolumeMounts =
                [
                    new ContainerVolumeMount(
                        "workspaces-volume",
                        StorageAccountFactory.DefaultWorkspacesShareName,
                        WorkspacesMountPath),
                ],
                Tags = tags,
            },
            osOptions);

        ContainerApp? sandboxApp = null;
        if (options.IncludeSandbox && sandboxIdentity is not null)
        {
            var sandboxImage = ResolveImage(options.SandboxImage, registryServer, "sandbox:latest");
            var sandboxOptions = new CustomResourceOptions();
            foreach (var role in sandboxRoleAssignments)
            {
                sandboxOptions.DependsOn.Add(role);
            }

            sandboxApp = ContainerAppFactory.Create(
                resourceGroup.Name,
                naming.Location,
                acaEnv.Id,
                sandboxIdentity.Id,
                new ContainerAppDefinition
                {
                    LogicalName = "container-app-sandbox",
                    AppName = naming.ContainerAppName("sandbox"),
                    Role = "sandbox",
                    Image = sandboxImage,
                    Cpu = 0.25,
                    Memory = "0.5Gi",
                    MinReplicas = 0,
                    MaxReplicas = 1,
                    IngressEnabled = true,
                    ExternalIngress = false,
                    RegistryServer = registryServer,
                    EnvironmentVariables = new Dictionary<string, Input<string>>(StringComparer.Ordinal)
                    {
                        ["ASPNETCORE_ENVIRONMENT"] = "Production",
                        ["HOME"] = "/tmp",
                        ["SANDBOX_KERNEL_URL"] = $"http://{naming.ContainerAppName("os")}",
                    },
                    SecretReferences = sandboxSecrets,
                    Tags = tags,
                },
                sandboxOptions);
        }

        ContainerApp? devboxApp = null;
        if (options.IncludeDevBox && devboxIdentity is not null)
        {
            var devboxImage = ResolveImage(options.DevBoxImage, registryServer, "devbox:latest");
            var devboxDefinition = ContainerAppFactory.CreateDevBoxDefinition(
                naming,
                devboxImage,
                storageName: StorageAccountFactory.DefaultWorkspacesShareName,
                mountPath: WorkspacesMountPath,
                registryServer: registryServer,
                secretReferences: devboxSecrets,
                environmentVariables: new Dictionary<string, Input<string>>(StringComparer.Ordinal)
                {
                    ["HOME"] = "/home/agent",
                    ["INTOCHAT_DEVBOX_WORKSPACES_ROOT"] = WorkspacesMountPath,
                    ["IntoChatOS__Home"] = $"{WorkspacesMountPath}/intochat-home",
                },
                tags: tags);

            var devboxOptions = new CustomResourceOptions { DependsOn = { workspacesStorage } };
            foreach (var role in devboxRoleAssignments)
            {
                devboxOptions.DependsOn.Add(role);
            }

            devboxApp = ContainerAppFactory.Create(
                resourceGroup.Name,
                naming.Location,
                acaEnv.Id,
                devboxIdentity.Id,
                devboxDefinition,
                devboxOptions);
        }

        var costGuardrails = options.CostGuardrails is not null
            ? CostGuardrailsFactory.CreateGuardrails(naming, resourceGroup.Id, options.CostGuardrails)
            : null;

        var resources = new IntoChatOsStackResources(
            naming,
            resourceGroup,
            osIdentity,
            sandboxIdentity,
            devboxIdentity,
            logAnalytics,
            storage,
            registry,
            keyVault,
            acaEnv,
            workspacesStorage,
            osApp,
            sandboxApp,
            devboxApp,
            costGuardrails);

        var outputs = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["resourceGroupName"] = resourceGroup.Name,
            ["keyVaultName"] = keyVault.Name,
            ["keyVaultUri"] = vaultUri,
            ["storageAccountName"] = storage.Account.Name,
            ["workspacesShareName"] = StorageAccountFactory.DefaultWorkspacesShareName,
            ["containerAppsEnvironmentName"] = acaEnv.Name,
            ["osAppName"] = osApp.Name,
            ["osUrl"] = ContainerAppFactory.GetFqdn(osApp).Apply(static fqdn => string.IsNullOrEmpty(fqdn) ? string.Empty : $"https://{fqdn}"),
            ["sandboxAppName"] = sandboxApp?.Name ?? Output.Create(string.Empty),
            ["devboxAppName"] = devboxApp?.Name ?? Output.Create(string.Empty),
            ["registryLoginServer"] = registryServer ?? Output.Create(string.Empty),
        };

        return (resources, outputs);
    }

    private static Dictionary<string, string> BuildTags(DeploymentNaming naming, IReadOnlyDictionary<string, string>? userTags)
    {
        var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["managed-by"] = "pulumi",
            ["env"] = naming.Environment,
            ["prefix"] = naming.Prefix,
        };

        if (userTags is not null)
        {
            foreach (var (key, value) in userTags)
            {
                if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(value))
                {
                    tags[key.Trim()] = value.Trim();
                }
            }
        }

        return tags;
    }

    private static Dictionary<string, string?> NormalizeSecrets(IReadOnlyDictionary<string, string?> secrets)
    {
        var normalized = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in secrets)
        {
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            normalized[DeploymentPreflightValidator.ToVaultSecretName(key)] = value;
        }

        return normalized;
    }

    private static Input<string> ResolveImage(string? explicitImage, Input<string>? registryServer, string defaultRepositoryTag)
    {
        if (!string.IsNullOrWhiteSpace(explicitImage))
        {
            return explicitImage.Trim();
        }

        if (registryServer is not null)
        {
            return registryServer.Apply(server => $"{server.TrimEnd('/')}/{defaultRepositoryTag}");
        }

        throw new InvalidOperationException(
            $"Container image for '{defaultRepositoryTag}' requires either an explicit image reference or a container registry server.");
    }

    private static Dictionary<string, Input<string>> BuildOsEnvironmentVariables(
        DeploymentNaming naming,
        UserAssignedIdentity osIdentity,
        StorageAccountDeployment storage,
        Output<string> vaultUri,
        IntoChatOsStackOptions options)
    {
        var env = new Dictionary<string, Input<string>>(StringComparer.Ordinal)
        {
            ["ASPNETCORE_ENVIRONMENT"] = "Production",
            ["IntoChatOS__Topology"] = "cloud",
            ["IntoChatOS__Auth__Posture"] = "Secured",
            ["IntoChatOS__ForwardedHeaders__ForwardLimit"] = "2",
            ["AZURE_CLIENT_ID"] = osIdentity.ClientId,
            ["IntoChatOS__Cloud__Storage"] = storage.Account.PrimaryEndpoints.Apply(static endpoints => endpoints.Blob),
            ["IntoChatOS__Cloud__KeyVault"] = vaultUri,
            ["Orleans__ClusterId"] = naming.Stem,
            ["Orleans__ServiceId"] = naming.Stem,
            ["IntoChatOS__Home"] = $"{WorkspacesMountPath}/brain",
        };

        if (options.IncludeSandbox)
        {
            env["IntoChatOS__Modules__sandbox__Options__Url"] = $"http://{naming.ContainerAppName("sandbox")}";
        }

        if (options.IncludeDevBox)
        {
            env["INTOCHAT_DEVBOX_AGENT_URL"] = $"http://{naming.ContainerAppName("devbox")}";
            env["INTOCHAT_DEVBOX_WORKSPACES_ROOT"] = WorkspacesMountPath;
        }

        if (options.ComputeMonthlyBudgetMicros is { } computeBudgetMicros)
        {
            env["IntoChatOS__Modules__flutter__Options__Compute__MonthlyBudgetMicros"] =
                computeBudgetMicros.ToString(CultureInfo.InvariantCulture);
        }

        if (options.ExtraOsEnvironmentVariables is not null)
        {
            foreach (var (key, value) in options.ExtraOsEnvironmentVariables)
            {
                if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(value))
                {
                    env[key] = value;
                }
            }
        }

        return env;
    }

    private static List<ContainerSecretReference> BuildOsSecretReferences(
        IntoChatOsStackOptions options,
        Output<string> vaultUri,
        IReadOnlyDictionary<string, string?> normalizedSecrets,
        IReadOnlyDictionary<string, global::Pulumi.AzureNative.KeyVault.Secret> writtenSecrets)
    {
        var refs = new List<ContainerSecretReference>();
        var registry = IntoChatOsIntegrations.CreateRegistry();

        if (HasVaultSecret(IntoChatOsIntegrations.MasterKeySecretName, normalizedSecrets, writtenSecrets, options.ExistingVaultSecretNames))
        {
            refs.Add(new ContainerSecretReference(
                SecretName: IntoChatOsIntegrations.MasterKeySecretName,
                EnvVarName: IntoChatOsIntegrations.MasterKeyEnvVarName,
                VaultSecretUri: KeyVaultSecretManager.BuildSecretUri(vaultUri, IntoChatOsIntegrations.MasterKeySecretName),
                Scope: TargetAppScope.AppOnly));
        }

        if (options.IncludeSandbox
            && HasVaultSecret(IntoChatOsIntegrations.SandboxEnrollKeySecretName, normalizedSecrets, writtenSecrets, options.ExistingVaultSecretNames))
        {
            refs.Add(new ContainerSecretReference(
                SecretName: IntoChatOsIntegrations.SandboxEnrollKeySecretName,
                EnvVarName: IntoChatOsIntegrations.OsSandboxEnrollKeyEnvVarName,
                VaultSecretUri: KeyVaultSecretManager.BuildSecretUri(vaultUri, IntoChatOsIntegrations.SandboxEnrollKeySecretName),
                Scope: TargetAppScope.AppOnly));
        }

        if (options.IncludeDevBox
            && HasVaultSecret(IntoChatOsIntegrations.DevBoxAgentTokenSecretName, normalizedSecrets, writtenSecrets, options.ExistingVaultSecretNames))
        {
            refs.Add(new ContainerSecretReference(
                SecretName: IntoChatOsIntegrations.DevBoxAgentTokenSecretName,
                EnvVarName: IntoChatOsIntegrations.OsDevBoxAgentTokenEnvVarName,
                VaultSecretUri: KeyVaultSecretManager.BuildSecretUri(vaultUri, IntoChatOsIntegrations.DevBoxAgentTokenSecretName),
                Scope: TargetAppScope.AppOnly));
        }

        var integrationRefs = IntoChatOsIntegrations.BuildIntegrationSecretReferences(
            registry,
            options.EnabledIntegrations,
            vaultUri,
            normalizedSecrets,
            options.ExistingVaultSecretNames);

        refs.AddRange(integrationRefs);
        return refs;
    }

    private static List<ContainerSecretReference> BuildSandboxSecretReferences(
        Output<string> vaultUri,
        IReadOnlyDictionary<string, string?> normalizedSecrets,
        IReadOnlyDictionary<string, global::Pulumi.AzureNative.KeyVault.Secret> writtenSecrets,
        IReadOnlySet<string>? existingVaultSecrets)
    {
        var refs = new List<ContainerSecretReference>();
        if (HasVaultSecret(IntoChatOsIntegrations.SandboxEnrollKeySecretName, normalizedSecrets, writtenSecrets, existingVaultSecrets))
        {
            refs.Add(new ContainerSecretReference(
                SecretName: IntoChatOsIntegrations.SandboxEnrollKeySecretName,
                EnvVarName: IntoChatOsIntegrations.SandboxEnrollKeyEnvVarName,
                VaultSecretUri: KeyVaultSecretManager.BuildSecretUri(vaultUri, IntoChatOsIntegrations.SandboxEnrollKeySecretName),
                Scope: TargetAppScope.SandboxOnly));
        }

        return refs;
    }

    private static List<ContainerSecretReference> BuildDevBoxSecretReferences(
        Output<string> vaultUri,
        IReadOnlyDictionary<string, string?> normalizedSecrets,
        IReadOnlyDictionary<string, global::Pulumi.AzureNative.KeyVault.Secret> writtenSecrets,
        IReadOnlySet<string>? existingVaultSecrets)
    {
        var refs = new List<ContainerSecretReference>();
        if (HasVaultSecret(IntoChatOsIntegrations.DevBoxAgentTokenSecretName, normalizedSecrets, writtenSecrets, existingVaultSecrets))
        {
            refs.Add(new ContainerSecretReference(
                SecretName: IntoChatOsIntegrations.DevBoxAgentTokenSecretName,
                EnvVarName: IntoChatOsIntegrations.DevBoxAgentTokenEnvVarName,
                VaultSecretUri: KeyVaultSecretManager.BuildSecretUri(vaultUri, IntoChatOsIntegrations.DevBoxAgentTokenSecretName),
                Scope: TargetAppScope.DevBoxOnly));
        }

        return refs;
    }

    private static bool HasVaultSecret(
        string secretName,
        IReadOnlyDictionary<string, string?> normalizedSecrets,
        IReadOnlyDictionary<string, global::Pulumi.AzureNative.KeyVault.Secret> writtenSecrets,
        IReadOnlySet<string>? existingVaultSecrets)
        => writtenSecrets.ContainsKey(secretName)
            || normalizedSecrets.ContainsKey(secretName)
            || (existingVaultSecrets?.Contains(secretName) ?? false);
}
