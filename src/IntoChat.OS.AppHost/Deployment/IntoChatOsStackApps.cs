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

internal sealed record IntegrationSecretDescriptor(string SecretName, string EnvVarName, TargetAppScope Scope, bool Include = true);

internal static class IntoChatOsStackApps
{
    internal static List<RoleAssignment> AssignPrimaryOsRoles(
        DeploymentNaming naming,
        Vault keyVault,
        StorageAccountDeployment storage,
        Registry? registry,
        UserAssignedIdentity osIdentity)
    {
        var roles = new List<RoleAssignment>
        {
            RoleAssignmentFactory.AssignKeyVaultSecretsUser("role-os-kv-secrets", $"{naming.Stem}-os-kv", keyVault.Id, osIdentity.PrincipalId, naming.SubscriptionId),
        };
        roles.AddRange(RoleAssignmentFactory.AssignStandardStorageDataRoles("role-os-storage", $"{naming.Stem}-os-storage", storage.Account.Id, osIdentity.PrincipalId, naming.SubscriptionId));
        if (registry is not null)
        {
            roles.Add(RoleAssignmentFactory.AssignAcrPull("role-os-acr-pull", $"{naming.Stem}-os-acr", registry.Id, osIdentity.PrincipalId, naming.SubscriptionId));
        }

        return roles;
    }

    internal static List<RoleAssignment> AssignWorkerRoles(
        DeploymentNaming naming,
        string rolePrefix,
        Vault keyVault,
        Registry? registry,
        UserAssignedIdentity? identity,
        bool hasSecrets)
    {
        if (identity is null)
        {
            return [];
        }

        var roles = new List<RoleAssignment>();
        if (hasSecrets)
        {
            roles.Add(RoleAssignmentFactory.AssignKeyVaultSecretsUser($"role-{rolePrefix}-kv-secrets", $"{naming.Stem}-{rolePrefix}-kv", keyVault.Id, identity.PrincipalId, naming.SubscriptionId));
        }

        if (registry is not null)
        {
            roles.Add(RoleAssignmentFactory.AssignAcrPull($"role-{rolePrefix}-acr-pull", $"{naming.Stem}-{rolePrefix}-acr", registry.Id, identity.PrincipalId, naming.SubscriptionId));
        }

        return roles;
    }

    internal static ContainerApp CreateOsApp(IntoChatOsStackOptions options, DeploymentNaming naming, ResourceGroup resourceGroup, ManagedEnvironment acaEnv, ManagedEnvironmentsStorage workspacesStorage, UserAssignedIdentity osIdentity, StorageAccountDeployment storage, Output<string> vaultUri, Input<string>? registryServer, List<ContainerSecretReference> secretReferences, List<RoleAssignment> roleAssignments, Dictionary<string, string> tags)
    {
        var appOptions = IntoChatOsStackEnvironment.CreateAppOptions(workspacesStorage, roleAssignments);
        var definition = new ContainerAppDefinition
        {
            LogicalName = "container-app-os",
            AppName = naming.ContainerAppName("os"),
            Role = "os",
            Image = IntoChatOsStackEnvironment.ResolveImage(options.OsImage, registryServer, "os:latest"),
            Cpu = options.OsCpu,
            Memory = options.OsMemory,
            MinReplicas = 1,
            MaxReplicas = 1,
            IngressEnabled = true,
            ExternalIngress = true,
            RegistryServer = registryServer,
            EnvironmentVariables = IntoChatOsStackEnvironment.BuildOsEnvironmentVariables(naming, osIdentity, storage, vaultUri, options),
            SecretReferences = secretReferences,
            VolumeMounts = [new ContainerVolumeMount("workspaces-volume", StorageAccountFactory.DefaultWorkspacesShareName, IntoChatOsStack.WorkspacesMountPath)],
            Tags = tags,
        };
        return ContainerAppFactory.Create(resourceGroup.Name, naming.Location, acaEnv.Id, osIdentity.Id, definition, appOptions);
    }

    internal static ContainerApp? CreateSandboxApp(IntoChatOsStackOptions options, DeploymentNaming naming, ResourceGroup resourceGroup, ManagedEnvironment acaEnv, UserAssignedIdentity? sandboxIdentity, Input<string>? registryServer, List<ContainerSecretReference> sandboxSecrets, List<RoleAssignment> roleAssignments, Dictionary<string, string> tags)
    {
        if (!options.IncludeSandbox || sandboxIdentity is null) { return null; }

        var env = new Dictionary<string, Input<string>>(StringComparer.Ordinal) { ["ASPNETCORE_ENVIRONMENT"] = "Production", ["HOME"] = "/tmp", ["SANDBOX_KERNEL_URL"] = $"http://{naming.ContainerAppName("os")}" };
        var definition = new ContainerAppDefinition
        {
            LogicalName = "container-app-sandbox",
            AppName = naming.ContainerAppName("sandbox"),
            Role = "sandbox",
            Image = IntoChatOsStackEnvironment.ResolveImage(options.SandboxImage, registryServer, "sandbox:latest"),
            Cpu = 0.25,
            Memory = "0.5Gi",
            MinReplicas = 0,
            MaxReplicas = 1,
            IngressEnabled = true,
            ExternalIngress = false,
            RegistryServer = registryServer,
            EnvironmentVariables = env,
            SecretReferences = sandboxSecrets,
            Tags = tags,
        };
        return ContainerAppFactory.Create(resourceGroup.Name, naming.Location, acaEnv.Id, sandboxIdentity.Id, definition, IntoChatOsStackEnvironment.CreateAppOptions(null, roleAssignments));
    }

    internal static ContainerApp? CreateDevBoxApp(IntoChatOsStackOptions options, DeploymentNaming naming, ResourceGroup resourceGroup, ManagedEnvironment acaEnv, ManagedEnvironmentsStorage workspacesStorage, UserAssignedIdentity? devboxIdentity, Input<string>? registryServer, List<ContainerSecretReference> devboxSecrets, List<RoleAssignment> roleAssignments, Dictionary<string, string> tags)
    {
        if (!options.IncludeDevBox || devboxIdentity is null)
        {
            return null;
        }

        var env = new Dictionary<string, Input<string>>(StringComparer.Ordinal)
        {
            ["HOME"] = "/home/agent",
            ["INTOCHAT_DEVBOX_WORKSPACES_ROOT"] = IntoChatOsStack.WorkspacesMountPath,
            ["IntoChatOS__Home"] = $"{IntoChatOsStack.WorkspacesMountPath}/intochat-home",
        };
        var definition = ContainerAppFactory.CreateDevBoxDefinition(
            naming,
            IntoChatOsStackEnvironment.ResolveImage(options.DevBoxImage, registryServer, "devbox:latest"),
            StorageAccountFactory.DefaultWorkspacesShareName,
            IntoChatOsStack.WorkspacesMountPath,
            registryServer,
            devboxSecrets,
            env,
            tags);
        return ContainerAppFactory.Create(resourceGroup.Name, naming.Location, acaEnv.Id, devboxIdentity.Id, definition, IntoChatOsStackEnvironment.CreateAppOptions(workspacesStorage, roleAssignments));
    }

    internal static List<ContainerSecretReference> BuildSecretReferences(
        IEnumerable<IntegrationSecretDescriptor> descriptors,
        Output<string> vaultUri,
        IReadOnlyDictionary<string, string?> normalizedSecrets,
        IReadOnlyDictionary<string, Secret> writtenSecrets,
        IReadOnlySet<string>? existingVaultSecrets)
    {
        var refs = new List<ContainerSecretReference>();
        foreach (var d in descriptors)
        {
            if (d.Include && IntoChatOsStackEnvironment.HasVaultSecret(d.SecretName, normalizedSecrets, writtenSecrets, existingVaultSecrets))
            {
                refs.Add(new ContainerSecretReference(
                    d.SecretName,
                    d.EnvVarName,
                    KeyVaultSecretManager.BuildSecretUri(vaultUri, d.SecretName),
                    d.Scope));
            }
        }

        return refs;
    }
}
