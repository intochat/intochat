using IntoChat.OS.Deployment.Pulumi;
using Pulumi;
using Pulumi.AzureNative.ContainerRegistry;
using Pulumi.AzureNative.KeyVault;
using Pulumi.AzureNative.Resources;

namespace IntoChat.OS.Deployment;

public static class IntoChatOsStack
{
    public const string WorkspacesMountPath = "/workspaces";

    public static Func<IDictionary<string, object?>> CreateProgram(Func<IntoChatOsStackOptions> optionsFactory)
    {
        ArgumentNullException.ThrowIfNull(optionsFactory);
        return () => Deploy(optionsFactory()).Outputs;
    }

    public static (IntoChatOsStackResources Resources, Dictionary<string, object?> Outputs) Deploy(IntoChatOsStackOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Environment);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Location);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.SubscriptionId);

        var naming = new DeploymentNaming(options.Prefix, options.Environment, options.Location, options.SubscriptionId);
        var tags = BuildTags(naming, options.Tags);
        var rg = ResourceGroupFactory.Create(naming, tags);
        var osId = ManagedIdentityFactory.Create(naming, "os", rg.Name, tags);
        var sandboxId = options.IncludeSandbox ? ManagedIdentityFactory.Create(naming, "sandbox", rg.Name, tags) : null;
        var devboxId = options.IncludeDevBox ? ManagedIdentityFactory.Create(naming, "devbox", rg.Name, tags) : null;
        var log = LogAnalyticsFactory.Create(naming, rg.Name, tags: tags);
        var storage = StorageAccountFactory.Create(naming, rg.Name, fileShareName: StorageAccountFactory.DefaultWorkspacesShareName, fileShareQuotaGb: options.WorkspacesShareQuotaGb, tags: tags);
        var registry = options.ProvisionContainerRegistry && string.IsNullOrWhiteSpace(options.RegistryServer) ? ContainerRegistryFactory.Create(naming, rg.Name, adminUserEnabled: false, tags: tags) : null;
        var registryServer = ResolveRegistryServer(options.RegistryServer, registry);
        var keyVault = KeyVaultFactory.Create(naming, rg.Name, tags: tags);
        var vaultUri = keyVault.Properties.Apply(p => !string.IsNullOrWhiteSpace(p.VaultUri) ? p.VaultUri : $"https://{naming.KeyVaultName}.vault.azure.net/");
        var normalizedSecrets = NormalizeSecrets(options.Secrets);
        var writtenSecrets = KeyVaultSecretManager.CreateOrUpdateSecrets(rg.Name, keyVault.Name, normalizedSecrets, new CustomResourceOptions { DependsOn = { keyVault } });
        return DeployContainerApps(options, naming, rg, osId, sandboxId, devboxId, log, storage, registry, registryServer, keyVault, vaultUri, normalizedSecrets, writtenSecrets, tags);
    }

    private static (IntoChatOsStackResources Resources, Dictionary<string, object?> Outputs) DeployContainerApps(IntoChatOsStackOptions options, DeploymentNaming naming, ResourceGroup rg, global::Pulumi.AzureNative.ManagedIdentity.UserAssignedIdentity osId, global::Pulumi.AzureNative.ManagedIdentity.UserAssignedIdentity? sandboxId, global::Pulumi.AzureNative.ManagedIdentity.UserAssignedIdentity? devboxId, global::Pulumi.AzureNative.OperationalInsights.Workspace log, StorageAccountDeployment storage, Registry? registry, Input<string>? registryServer, Vault keyVault, Output<string> vaultUri, Dictionary<string, string?> normalizedSecrets, IReadOnlyDictionary<string, Secret> writtenSecrets, Dictionary<string, string> tags)
    {
        var osRefs = BuildOsSecretReferences(options, vaultUri, normalizedSecrets, writtenSecrets);
        var sandboxRefs = options.IncludeSandbox ? IntoChatOsStackApps.BuildSecretReferences([new(IntoChatOsIntegrations.SandboxEnrollKeySecretName, IntoChatOsIntegrations.SandboxEnrollKeyEnvVarName, TargetAppScope.SandboxOnly)], vaultUri, normalizedSecrets, writtenSecrets, options.ExistingVaultSecretNames) : [];
        var devboxRefs = options.IncludeDevBox ? IntoChatOsStackApps.BuildSecretReferences([new(IntoChatOsIntegrations.DevBoxAgentTokenSecretName, IntoChatOsIntegrations.DevBoxAgentTokenEnvVarName, TargetAppScope.DevBoxOnly)], vaultUri, normalizedSecrets, writtenSecrets, options.ExistingVaultSecretNames) : [];
        var acaEnv = ContainerAppsEnvironmentFactory.Create(naming, rg.Name, log.CustomerId, LogAnalyticsFactory.GetPrimarySharedKey(rg.Name, log.Name), tags: tags);
        var workspaces = ContainerAppsEnvironmentFactory.AttachAzureFilesStorage("aca-storage-workspaces", rg.Name, acaEnv.Name, StorageAccountFactory.DefaultWorkspacesShareName, storage.Account.Name, storage.PrimaryKey, StorageAccountFactory.DefaultWorkspacesShareName);
        var osApp = IntoChatOsStackApps.CreateOsApp(options, naming, rg, acaEnv, workspaces, osId, storage, vaultUri, registryServer, osRefs, IntoChatOsStackApps.AssignPrimaryOsRoles(naming, keyVault, storage, registry, osId), tags);
        var sandboxApp = IntoChatOsStackApps.CreateSandboxApp(options, naming, rg, acaEnv, sandboxId, registryServer, sandboxRefs, IntoChatOsStackApps.AssignWorkerRoles(naming, "sandbox", keyVault, registry, sandboxId, sandboxRefs.Count > 0), tags);
        var devboxApp = IntoChatOsStackApps.CreateDevBoxApp(options, naming, rg, acaEnv, workspaces, devboxId, registryServer, devboxRefs, IntoChatOsStackApps.AssignWorkerRoles(naming, "devbox", keyVault, registry, devboxId, devboxRefs.Count > 0), tags);
        var guardrails = options.CostGuardrails is not null ? CostGuardrailsFactory.CreateGuardrails(naming, rg.Id, options.CostGuardrails) : null;
        var resources = new IntoChatOsStackResources(naming, rg, osId, sandboxId, devboxId, log, storage, registry, keyVault, acaEnv, workspaces, osApp, sandboxApp, devboxApp, guardrails);
        return (resources, BuildOutputs(rg, keyVault, vaultUri, storage, acaEnv, osApp, sandboxApp, devboxApp, registryServer));
    }

    private static Input<string>? ResolveRegistryServer(string? configuredServer, Registry? registry)
        => !string.IsNullOrWhiteSpace(configuredServer)
            ? (Input<string>)configuredServer.Trim()
            : registry?.LoginServer is { } loginServer
                ? (Input<string>)loginServer
                : null;

    private static List<ContainerSecretReference> BuildOsSecretReferences(
        IntoChatOsStackOptions options,
        Output<string> vaultUri,
        IReadOnlyDictionary<string, string?> normalizedSecrets,
        IReadOnlyDictionary<string, Secret> writtenSecrets)
    {
        IntegrationSecretDescriptor[] coreDescriptors =
        [
            new(IntoChatOsIntegrations.MasterKeySecretName, IntoChatOsIntegrations.MasterKeyEnvVarName, TargetAppScope.AppOnly),
            new(IntoChatOsIntegrations.SandboxEnrollKeySecretName, IntoChatOsIntegrations.OsSandboxEnrollKeyEnvVarName, TargetAppScope.AppOnly, options.IncludeSandbox),
            new(IntoChatOsIntegrations.DevBoxAgentTokenSecretName, IntoChatOsIntegrations.OsDevBoxAgentTokenEnvVarName, TargetAppScope.AppOnly, options.IncludeDevBox),
        ];
        var refs = IntoChatOsStackApps.BuildSecretReferences(coreDescriptors, vaultUri, normalizedSecrets, writtenSecrets, options.ExistingVaultSecretNames);
        refs.AddRange(IntoChatOsIntegrations.BuildIntegrationSecretReferences(IntoChatOsIntegrations.CreateRegistry(), options.EnabledIntegrations, vaultUri, normalizedSecrets, options.ExistingVaultSecretNames));
        return refs;
    }

    private static Dictionary<string, string> BuildTags(DeploymentNaming naming, IReadOnlyDictionary<string, string>? userTags)
    {
        var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["managed-by"] = "pulumi",
            ["env"] = naming.Environment,
            ["prefix"] = naming.Prefix,
        };
        foreach (var (key, value) in userTags ?? new Dictionary<string, string>())
        {
            if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(value))
            {
                tags[key.Trim()] = value.Trim();
            }
        }

        return tags;
    }

    private static Dictionary<string, string?> NormalizeSecrets(IReadOnlyDictionary<string, string?> secrets)
    {
        var normalized = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in secrets)
        {
            if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(value))
            {
                normalized[DeploymentPreflightValidator.ToVaultSecretName(key)] = value;
            }
        }

        return normalized;
    }

    private static Dictionary<string, object?> BuildOutputs(
        global::Pulumi.AzureNative.Resources.ResourceGroup rg,
        Vault keyVault,
        Output<string> vaultUri,
        StorageAccountDeployment storage,
        global::Pulumi.AzureNative.App.ManagedEnvironment acaEnv,
        global::Pulumi.AzureNative.App.ContainerApp osApp,
        global::Pulumi.AzureNative.App.ContainerApp? sandboxApp,
        global::Pulumi.AzureNative.App.ContainerApp? devboxApp,
        Input<string>? registryServer)
        => new(StringComparer.Ordinal)
        {
            ["resourceGroupName"] = rg.Name,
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
}
